using MingMo.Core;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

internal static partial class SegmentChecks
{
    private static void Integrity()
    {
        string Fixture(int seed)
        {
            var options=new WorldOptions {Seed=seed};
            options.Parameters["aa-test-key"]=new Record();
            options.Parameters["ab-test-key"]=new Record();
            var extra=new Record();
            for(int i=0;i<2048;i++)extra.Refs.Add(new string((char)('a'+(i+seed)%26),512));
            options.Parameters.Add("fixture",extra);
            return Game.OpenNew(options,Game.WorldBaseline).Save();
        }
        string saved=Fixture(7);
        var parts=saved.Split('.');
        Check(parts.Length>=6,"need several independent segments");
        Reject<InvalidDataException>(()=>Game.Restore(saved+"."),"trailing separator");
        Reject<InvalidDataException>(()=>Game.Restore(saved+"a"),"trailing data");
        Reject<InvalidDataException>(()=>Game.Restore(saved[..^2]),"partial trailer");
        Reject<InvalidDataException>(()=>Game.Restore(saved[..saved.LastIndexOf('.')]),"lost trailer");
        Reject<InvalidDataException>(()=>Game.Restore(saved.Insert(Prefix.Length+5," ")), "noncanonical base64");
        Reject<InvalidDataException>(()=>Game.Restore(string.Join(".",parts.Where((_,i)=>i!=2))),"lost middle segment");
        void CheckParts(Action<string[]> change,string what)
        {
            var copy=parts.ToArray();
            change(copy);
            Reject<InvalidDataException>(()=>Game.Restore(string.Join(".",copy)),what);
        }
        CheckParts(p=>p[2]=p[1],"duplicate");
        CheckParts(p=>(p[1],p[2])=(p[2],p[1]),"reordered segments");
        CheckParts(p=>p[1]=Fixture(9).Split('.')[1],"spliced segment from another opening");
        CheckParts(p=>p[2]=(p[2][0]=='A'?'B':'A')+p[2][1..],"corrupt middle segment");
        CheckParts(p=>p[^1]=(p[^1][0]=='A'?'B':'A')+p[^1][1..],"corrupt manifest");

        // Recompute transport checksums so that the decompressor and closed
        // DTO grammar must independently reject malformed but sealed inputs.
        byte[] frame=Convert.FromBase64String(parts[1])[..^32];
        string Seal(byte[] bytes,int index=1)
        {
            var rewritten=parts.ToArray();
            rewritten[index]=Convert.ToBase64String(bytes.Concat(SHA256.HashData(bytes)).ToArray());
            byte[] hashes=rewritten[1..^1].SelectMany(segment=>Convert.FromBase64String(segment)[^32..]).ToArray();
            rewritten[^1]=Convert.ToBase64String(SHA256.HashData(hashes));
            return string.Join(".",rewritten);
        }
        Check(Seal(frame)==saved,"unexpected frame or manifest hash");
        byte[] Expand(byte[] block)
        {
            byte[] bytes=new byte[BinaryPrimitives.ReadInt32LittleEndian(block.AsSpan(4))];
            Check(BrotliDecoder.TryDecompress(block.AsSpan(8),bytes,out int n) && n==bytes.Length,"block expansion");
            return bytes;
        }
        string Rewrite(Action<byte[]> mutate,int index=1)
        {
            var target=Convert.FromBase64String(parts[index])[..^32];
            var bytes=Expand(target);
            mutate(bytes);
            var packed=new byte[BrotliEncoder.GetMaxCompressedLength(bytes.Length)];
            Check(BrotliEncoder.TryCompress(bytes,packed,out int size,2,18),"packing fixture");
            return Seal(target[..8].Concat(packed[..size]).ToArray(),index);
        }
        Check(Game.Restore(Rewrite(_=>{})).Save()==saved,"repacked valid file");
        byte[] raw=Expand(frame);
        using(var reader=new BinaryReader(new MemoryStream(raw)))
        {
            Check(reader.ReadString()==World.EngineVersion,"opening engine");
            int type=(int)reader.BaseStream.Position;
            Check(reader.ReadByte()==7 && reader.ReadString()=="WorldOptions" && reader.ReadString()=="BlockedRoutes" &&
                reader.ReadByte()==6,"opening options");
            int count=(int)reader.BaseStream.Position;
            Check(reader.ReadInt32()==0 && reader.ReadString()=="Details" && reader.ReadByte()==4,"opening flag");
            int flag=(int)reader.BaseStream.Position;
            void Bad(Action<byte[]> mutate,string label) =>
                Reject<InvalidDataException>(()=>WorldSave.ReadOptions(Rewrite(mutate)),label);
            Bad(bytes=>bytes[type-1]++,"wrong inner engine release");
            Bad(bytes=>bytes[1]=0xff,"invalid UTF-8");
            Bad(bytes=>bytes.AsSpan(0,3).Fill(0xff),"oversized string prefix");
            Bad(bytes=>bytes[type]=0,"null required object");
            Bad(bytes=>bytes[type]=5,"unexpected object tag");
            Bad(bytes=>bytes[type+2]++,"unexpected type name");
            Bad(bytes=>BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(count),1000001),"excessive declared collection");
            Bad(bytes=>BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(count),-1),"negative declared collection");
            Bad(bytes=>bytes[flag]=2,"noncanonical boolean");
            int key=raw.AsSpan().IndexOf(Encoding.ASCII.GetBytes("aa-test-key"));
            Check(key>0,"map fixture");
            Bad(bytes=>bytes[key+1]=(byte)'b',"duplicate key");
            Bad(bytes=>bytes[key+1]=(byte)'z',"unordered map");
        }
        int last=parts.Length-2;
        Reject<InvalidDataException>(()=>WorldSave.ReadOptions(Rewrite(b=>b[^1]=(byte)'z',last)),"non-hex world hash");
        string altered=Rewrite(b=>b[^1]=(byte)(b[^1]=='0'?'1':'0'),last);
        Reject<InvalidDataException>(()=>Game.Restore(altered),"different state hash in a fully sealed archive");
        Reject<InvalidDataException>(()=>Game.Restore(Seal(frame[..^1])),"truncated compressed data");
        Reject<InvalidDataException>(()=>Game.Restore(Seal(frame.Append((byte)0).ToArray())),"trailing compressed data");
        Reject<InvalidDataException>(()=>Game.Restore(Seal(frame[..8])),"empty compressed data");
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4),int.MaxValue);
        Reject<InvalidDataException>(()=>Game.Restore(Seal(frame)),"unbounded output requested by segment");
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4),1);
        Reject<InvalidDataException>(()=>Game.Restore(Seal(frame)),"expansion beyond segment length");
    }

    private static void Limits()
    {
        string Encode(Record extra)
        {
            var options=new WorldOptions();
            options.Parameters["limits"]=extra;
            return Game.OpenNew(options,Game.WorldBaseline).Save();
        }
        Reject<InvalidDataException>(()=>Encode(new Record {Refs={new string('x',1024*1024+1)}}),"overlong encoded field");
        Reject<InvalidDataException>(()=>Encode(new Record {Refs={new string('粮',350000)}}),"overlong multibyte field");
        Reject<InvalidDataException>(()=>Encode(new Record {Refs={null}}),"null reference");
        Reject<InvalidDataException>(()=>Encode(new Record {Refs=Enumerable.Repeat("",1000001).ToList()}),"over-limit collection");
        byte[] random=new byte[768*1024];
        new Random(7).NextBytes(random);
        string limit=Convert.ToBase64String(random),wide=new string('粮',349525)+"!";
        string encoded=Encode(new Record {Refs={limit,wide}});
        var refs=WorldSave.ReadOptions(encoded).Parameters["limits"].Refs;
        Check(refs.Count==2 && refs[0]==limit && refs[1]==wide,"cross-block strings at the UTF-8 byte limit");
    }

    private static void Atomic()
    {
        var world=Game.OpenNew(new WorldOptions(),Game.WorldBaseline);
        string directory=Directory.CreateTempSubdirectory("MingMo-checkpoint-").FullName;
        string path=Path.Combine(directory,"latest.mms");
        try
        {
            string first=world.Save();
            WorldSave.SaveAtomic(world,path,first.Length);
            Check(File.ReadAllBytes(path).SequenceEqual(System.Text.Encoding.ASCII.GetBytes(first)),"wrong save bytes or unexpected BOM");
            world.CommitDayPhase(1,"P1",world.DayPhaseToken());
            string next=world.Save();
            Reject<IOException>(()=>WorldSave.SaveAtomic(world,path,next.Length-1),"insufficient byte budget");
            Check(File.ReadAllText(path)==first && Game.Restore(first).OpenDayPhase==0,"last complete file replaced on failure");
            WorldSave.SaveAtomic(world,path);
            Check(File.ReadAllText(path)==next && Game.Restore(next).OpenDayPhase==1,"lost published reservation");
            var malformed=new WorldOptions();
            malformed.Parameters["fixture"]=new Fact {Topic="A Record slot cannot round-trip a Fact"};
            var bad=Game.OpenNew(malformed,Game.WorldBaseline);
            Reject<InvalidDataException>(()=>WorldSave.SaveAtomic(bad,path),"publishing an unreadable DTO subtype");
            Check(File.ReadAllText(path)==next,"unsupported DTO destroyed previous save");
            string conflict=Directory.CreateDirectory(Path.Combine(directory,"conflict")).FullName;
            Reject<IOException>(()=>WorldSave.SaveAtomic(world,conflict),"destination collision");
            Check(Directory.GetFiles(directory).SequenceEqual(new[]{path}),"unpublished temporary file leaked");
        }
        finally { Directory.Delete(directory,true); }
    }
}
