using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace MingMo.Core
{
    public static partial class WorldSave
    {
        // DAY3 is exclusive to daily-world-v5. The canonical DTO stream crosses
        // block boundaries without discarding old batches or pending receipts.
        // Each dot-delimited base64 frame contains [ordinal LE32, plain size
        // LE32, Brotli stream, SHA256 of preceding bytes]. A final base64 SHA256
        // commits to the ordered concatenation of the frame hashes. These are
        // corruption checks, not authentication of an untrusted author.
        private const string SegmentPrefix="MINGMODAY3.";
        private const int BlockSize=256*1024, MaxBlocks=2048, MaxEncoded=192*1024*1024;
        private const int MaxStringBytes=1024*1024;
        private static readonly UTF8Encoding StrictUtf8=new UTF8Encoding(false,true);

        // A save is ASCII. Its exact file length, including all framing, is
        // known before creating a sibling temporary file. A failed write or
        // unsupported atomic replace must never truncate the previous save.
        public static void SaveAtomic(World world,string path,long maxBytes=long.MaxValue)
        {
            if(world==null)throw new ArgumentNullException(nameof(world));
            if(maxBytes<0)throw new ArgumentOutOfRangeException(nameof(maxBytes));
            string destination=Path.GetFullPath(path);
            string saved=world.Save();
            if(saved.Length>maxBytes)throw new IOException("Checkpoint exceeds the available byte budget");
            string temporary=Path.Combine(Path.GetDirectoryName(destination),Guid.NewGuid().ToString("N")+".tmp");
            bool unpublished=false;
            try
            {
                using(var file=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    unpublished=true;
                    using(var writer=new StreamWriter(file,StrictUtf8,16384,true))writer.Write(saved);
                    file.Flush(true);
                }
                if(File.Exists(destination))File.Replace(temporary,destination,null);
                else File.Move(temporary,destination);
                unpublished=false;
            }
            finally { if(unpublished)File.Delete(temporary); }
        }

        private static bool OptionalField(FieldInfo field) =>
            (field.DeclaringType==typeof(World.DayProgress) &&
                (field.Name==nameof(World.DayProgress.LastP1) || field.Name==nameof(World.DayProgress.LastP2) ||
                 field.Name==nameof(World.DayProgress.PendingRations))) ||
            (field.DeclaringType==typeof(World.RationPosting) && field.Name==nameof(World.RationPosting.TrialFood));

        // Both directions use the same limits. Never preallocate from file counts.
        private sealed class CheckpointBudget
        {
            private int remaining=12000000;
            public int Entries(int count)
            {
                if(count<0 || count>1000000 || count>remaining)
                    throw new InvalidDataException("Checkpoint collection limit exceeded");
                remaining-=count;
                return count;
            }
            public void CheckString(string value)
            {
                if(value.Length>MaxStringBytes || StrictUtf8.GetByteCount(value)>MaxStringBytes)
                    throw new InvalidDataException("Oversized checkpoint string");
            }
        }

        private static string EncodeSegments(WorldOptions options,string configuration,WorldState state,
            World.DayProgress progress,string digest)
        {
            var budget=new CheckpointBudget();
            using(var stream=new SegmentStream())
            using(var w=new BinaryWriter(stream,StrictUtf8,true))
            {
                w.Write(World.EngineVersion);
                Canonical(w,options,budget,typeof(WorldOptions));
                w.Write(configuration);
                Canonical(w,new World.DayCheckpoint{Completed=state,Progress=progress},budget,typeof(World.DayCheckpoint));
                w.Write(digest);
                w.Flush();
                return stream.Finish();
            }
        }

        private static Header DecodeSegments(string saved)
        {
            if(saved.Length>MaxEncoded || saved.Length<=SegmentPrefix.Length+45)
                throw new InvalidDataException("Invalid segmented checkpoint size");
            try
            {
                var budget=new CheckpointBudget();
                using(var stream=new SegmentStream(saved))
                using(var r=new StrictReader(stream))
                {
                    if(r.ReadString()!=World.EngineVersion)throw new InvalidDataException("Unsupported segmented checkpoint release");
                    var options=(WorldOptions)ReadDayCheckpointValue(r,typeof(WorldOptions),budget);
                    if(Game.ReadBaseline(options)!=Game.WorldBaseline ||
                        !options.Parameters.TryGetValue(World.DailyPhaseCheckpointOption,out var phases) || phases.N("enabled")!=1)
                        throw new InvalidDataException("Expected the V5 daily checkpoint baseline");
                    var header=new Header {Options=options,Configuration=r.ReadDigest()};
                    header.DayCheckpoint=(World.DayCheckpoint)ReadDayCheckpointValue(r,typeof(World.DayCheckpoint),budget);
                    header.Result=r.ReadDigest();
                    if(stream.ReadByte()!=-1)
                        throw new InvalidDataException("Invalid segmented checkpoint payload");
                    stream.VerifyManifest();
                    header.Day=header.DayCheckpoint.Completed.Day;
                    return header;
                }
            }
            catch(EndOfStreamException e){throw new InvalidDataException("Truncated segmented checkpoint",e);}
            catch(ArgumentException e){throw new InvalidDataException("Invalid segmented checkpoint field",e);}
        }

        private sealed class StrictReader : BinaryReader
        {
            private readonly byte[] scratch=new byte[256];
            public StrictReader(Stream stream):base(stream,StrictUtf8,true) {}
            public string ReadDigest()
            {
                string value=ReadString();
                if(value.Length!=64)throw new InvalidDataException("Invalid checkpoint digest length");
                foreach(char c in value)
                    if((c<'0' || c>'9') && (c<'a' || c>'f'))throw new InvalidDataException("Invalid checkpoint digest");
                return value;
            }

            public override bool ReadBoolean()
            {
                int b=ReadByte();
                if(b>1)throw new InvalidDataException("Invalid checkpoint boolean");
                return b==1;
            }

            // BinaryWriter strings use 7-bit byte counts. Bound them before
            // allocating and reject overlong prefixes or partial UTF-8 sequences.
            public override string ReadString()
            {
                int length=0;
                for(int shift=0;shift<=14;shift+=7)
                {
                    int b=ReadByte();
                    length|=(b&127)<<shift;
                    if(b>=128)continue;
                    if(length>MaxStringBytes || (shift>0 && b==0))break;
                    byte[] bytes=length<=scratch.Length?scratch:new byte[length];
                    if(Read(bytes,0,length)!=length)throw new EndOfStreamException();
                    return StrictUtf8.GetString(bytes,0,length);
                }
                throw new InvalidDataException("Invalid checkpoint string length");
            }
        }

        private sealed class SegmentStream : Stream
        {
            private const int HeaderSize=8, HashSize=32, TrailerSize=44;
            private const int FrameSize=HeaderSize+BlockSize+1024+HashSize;
            private readonly SHA256 sha=SHA256.Create();
            private readonly byte[] plain=new byte[BlockSize],frame=new byte[FrameSize],hashes=new byte[MaxBlocks*HashSize];
            private readonly string source;
            private readonly StringBuilder output;
            private int ordinal,offset,available,position=SegmentPrefix.Length;

            public SegmentStream(string saved=null)
            {
                source=saved;
                if(saved==null)output=new StringBuilder(SegmentPrefix);
            }

            private string Manifest() => Convert.ToBase64String(sha.ComputeHash(hashes,0,ordinal*HashSize));

            public string Finish()
            {
                if(offset>0)Seal();
                return output.Append(Manifest()).ToString();
            }

            private void Seal()
            {
                if(ordinal>=MaxBlocks)throw new InvalidDataException("Checkpoint block limit exceeded");
                BinaryPrimitives.WriteInt32LittleEndian(frame,ordinal);
                BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4),offset);
                if(!BrotliEncoder.TryCompress(plain.AsSpan(0,offset),frame.AsSpan(HeaderSize,FrameSize-HeaderSize-HashSize),
                    out int length,quality:2,window:18))throw new InvalidDataException("Checkpoint compression limit exceeded");
                int size=HeaderSize+length;
                byte[] hash=sha.ComputeHash(frame,0,size);
                hash.CopyTo(frame,size);
                hash.CopyTo(hashes,ordinal*HashSize);
                int encoded=(size+HashSize+2)/3*4;
                if(output.Length+encoded+1+TrailerSize>MaxEncoded)
                    throw new InvalidDataException("Encoded checkpoint limit exceeded");
                output.Append(Convert.ToBase64String(frame,0,size+HashSize)).Append('.');
                ordinal++;
                offset=0;
            }

            public override void Write(byte[] bytes,int index,int count) => Write(bytes.AsSpan(index,count));
            public override void Write(ReadOnlySpan<byte> bytes)
            {
                while(!bytes.IsEmpty)
                {
                    int n=Math.Min(bytes.Length,BlockSize-offset);
                    bytes.Slice(0,n).CopyTo(plain.AsSpan(offset));
                    offset+=n;
                    bytes=bytes.Slice(n);
                    if(offset==BlockSize)Seal();
                }
            }
            public override void WriteByte(byte value)
            {
                plain[offset++]=value;
                if(offset==BlockSize)Seal();
            }

            public void VerifyManifest()
            {
                if(position!=source.Length-TrailerSize || !source.EndsWith(Manifest(),StringComparison.Ordinal))
                    throw new InvalidDataException("Invalid checkpoint manifest");
            }

            private bool OpenBlock()
            {
                int end=source.Length-TrailerSize;
                if(position==end)return false;
                int separator=source.IndexOf('.',position,Math.Min(end-position,(FrameSize+2)/3*4+1));
                if(ordinal>=MaxBlocks || separator<=position ||
                   !Convert.TryFromBase64Chars(source.AsSpan(position,separator-position),frame,out int size) ||
                   size<=HeaderSize+HashSize)
                    throw new InvalidDataException("Invalid checkpoint segment");
                // TryFromBase64Chars accepts whitespace and redundant pad bits.
                string canonical=Convert.ToBase64String(frame,0,size);
                if(canonical.Length!=separator-position || string.CompareOrdinal(source,position,canonical,0,canonical.Length)!=0)
                    throw new InvalidDataException("Noncanonical checkpoint segment");
                position=separator+1;
                size-=HashSize;
                byte[] hash=sha.ComputeHash(frame,0,size);
                if(!frame.AsSpan(size,HashSize).SequenceEqual(hash) || BinaryPrimitives.ReadInt32LittleEndian(frame)!=ordinal)
                    throw new InvalidDataException("Damaged or out-of-order checkpoint segment");
                hash.CopyTo(hashes,ordinal*HashSize);
                ordinal++;
                available=BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(4));
                if(available<1 || available>BlockSize || (position!=end && available!=BlockSize))
                    throw new InvalidDataException("Invalid expanded checkpoint size");
                using(var decoder=new BrotliDecoder())
                {
                    var block=frame.AsSpan(HeaderSize,size-HeaderSize);
                    if(decoder.Decompress(block,plain.AsSpan(0,available),out int consumed,out int produced)!=OperationStatus.Done ||
                       consumed!=block.Length || produced!=available)
                        throw new InvalidDataException("Incomplete or oversized checkpoint segment");
                }
                offset=0;
                return true;
            }

            public override int ReadByte() => offset<available || OpenBlock()?plain[offset++]:-1;
            public override int Read(byte[] bytes,int index,int count) => Read(bytes.AsSpan(index,count));
            public override int Read(Span<byte> bytes)
            {
                int written=0;
                while(written<bytes.Length && (offset<available || OpenBlock()))
                {
                    int n=Math.Min(bytes.Length-written,available-offset);
                    plain.AsSpan(offset,n).CopyTo(bytes.Slice(written));
                    offset+=n;
                    written+=n;
                }
                return written;
            }
            protected override void Dispose(bool disposing)
            {
                if(disposing)sha.Dispose();
                base.Dispose(disposing);
            }
            public override bool CanRead=>source!=null;
            public override bool CanSeek=>false;
            public override bool CanWrite=>output!=null;
            public override void Flush() {}
            public override long Length=>throw new NotSupportedException();
            public override long Position {get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
            public override void SetLength(long value)=>throw new NotSupportedException();
            public override long Seek(long value,SeekOrigin origin)=>throw new NotSupportedException();
        }
    }
}
