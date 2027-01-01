using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MingMo.Core
{
    public static partial class WorldSave
    {
        private const string DayCheckpointPrefix="MINGMODAY2.";
        private const int MaxDayCheckpointLength=64*1024*1024;

        internal static string EncodeDayCheckpoint(WorldOptions options,string configuration,WorldState done,
            World.DayProgress progress,SortedDictionary<string,Record> arrivalStatusChoices,string digest)
        {
            if(Game.ReadBaseline(options)==Game.WorldBaseline)
            {
                if(arrivalStatusChoices!=null)throw new InvalidDataException("V5 does not support month-gated intents");
                return EncodeSegments(options,configuration,done,progress,digest);
            }
            using(var stream=new MemoryStream())
            using(var w=new BinaryWriter(stream,Encoding.UTF8,true))
            {
                w.Write(World.EngineVersion);
                WriteOptions(w,options);
                w.Write(configuration);
                Canonical(w,new World.DayCheckpoint{Completed=done,Progress=progress});
                if(arrivalStatusChoices!=null)
                {
                    // An empty string cannot be the original state digest.
                    // Unrelated snapshots retain their prior payload shape.
                    w.Write("");
                    Canonical(w,arrivalStatusChoices);
                }
                w.Write(digest);
                w.Flush();
                if(stream.Length>(MaxDayCheckpointLength-80L)*3/4)
                    throw new InvalidOperationException("Daily checkpoint exceeds the supported size");
                string body=Convert.ToBase64String(stream.ToArray());
                return DayCheckpointPrefix+body+"."+Digest(body);
            }
        }

        private static Header DecodeDayCheckpoint(string saved)
        {
            if(saved.Length>MaxDayCheckpointLength)throw new InvalidDataException("Invalid daily checkpoint size");
            var words=saved.Split('.');
            if(words.Length!=3 || words[2]!=Digest(words[1]))throw new InvalidDataException("Invalid daily checkpoint checksum");
            try
            {
                using(var r=new BinaryReader(new MemoryStream(Convert.FromBase64String(words[1]),false),Encoding.UTF8))
                {
                    if(r.ReadString()!=World.EngineVersion)throw new InvalidDataException("Unsupported daily checkpoint release");
                    var header=new Header{Options=Options(r),Configuration=r.ReadString()};
                    if(Game.ReadBaseline(header.Options)==Game.WorldBaseline)throw new InvalidDataException("V5 requires a segmented checkpoint");
                    header.DayCheckpoint=(World.DayCheckpoint)ReadDayCheckpointValue(r,typeof(World.DayCheckpoint));
                    header.Result=r.ReadString();
                    if(header.Result=="")
                    {
                        header.ArrivalStatusChoices=(SortedDictionary<string,Record>)
                            ReadDayCheckpointValue(r,typeof(SortedDictionary<string,Record>));
                        if(header.ArrivalStatusChoices==null)
                            throw new InvalidDataException("Missing daily checkpoint extension");
                        header.Result=r.ReadString();
                    }
                    if(header.Result.Length!=64 || r.BaseStream.Position!=r.BaseStream.Length || header.DayCheckpoint?.Completed==null)
                        throw new InvalidDataException("Invalid daily checkpoint payload");
                    header.Day=header.DayCheckpoint.Completed.Day;
                    return header;
                }
            }
            catch(FormatException e){throw new InvalidDataException("Malformed daily checkpoint",e);}
            catch(EndOfStreamException e){throw new InvalidDataException("Truncated daily checkpoint",e);}
            catch(ArgumentException e){throw new InvalidDataException("Invalid daily checkpoint field",e);}
        }

        // A closed, typed reader for the current canonical DTO grammar. Type
        // names in a file are checked against schema, never used to resolve a
        // type or choose a constructor.
        private static object ReadDayCheckpointValue(BinaryReader r,Type expected,CheckpointBudget budget=null,bool optional=false)
        {
            byte tag=r.ReadByte();
            if(tag==0&&!expected.IsValueType && (budget==null || optional))return null;
            if(tag==1&&expected==typeof(string))return r.ReadString();
            if(tag==2&&expected==typeof(long))return r.ReadInt64();
            if(tag==3&&expected==typeof(int))return r.ReadInt32();
            if(tag==4&&expected==typeof(bool))return r.ReadBoolean();
            if(tag==5&&typeof(IDictionary).IsAssignableFrom(expected))
            {
                var args=expected.GetGenericArguments();
                var dictionary=(IDictionary)(args[0]==typeof(string)
                    ? Activator.CreateInstance(expected,new object[]{StringComparer.Ordinal}) : Activator.CreateInstance(expected));
                object previous=null;
                for(int i=0,count=budget?.Entries(r.ReadInt32())??Count(r);i<count;i++)
                {
                    var key=ReadDayCheckpointValue(r,args[0],budget);
                    if(budget!=null && previous!=null && (key is string s
                        ? StringComparer.Ordinal.Compare((string)previous,s)>=0 : (int)previous>=(int)key))
                        throw new InvalidDataException("Duplicate or unordered checkpoint key");
                    dictionary.Add(key,ReadDayCheckpointValue(r,args[1],budget));
                    previous=key;
                }
                return dictionary;
            }
            if(tag==6&&typeof(IList).IsAssignableFrom(expected))
            {
                var list=(IList)Activator.CreateInstance(expected);
                Type item=expected.GetGenericArguments()[0];
                for(int i=0,count=budget?.Entries(r.ReadInt32())??Count(r);i<count;i++)
                    list.Add(ReadDayCheckpointValue(r,item,budget));
                return list;
            }
            if(tag==7&&expected.Namespace==typeof(World).Namespace)
            {
                var name=r.ReadString();
                if(expected==typeof(Intervention))
                {
                    if(name==nameof(DistrictReviewChange))expected=typeof(DistrictReviewChange);
                    else if(name==nameof(AdmissionExperiment))expected=typeof(AdmissionExperiment);
                    else if(name==nameof(ResidentCoverageChange))expected=typeof(ResidentCoverageChange);
                }
                if(name!=expected.Name)throw new InvalidDataException("Unexpected daily checkpoint type");
                var value=Activator.CreateInstance(expected);
                foreach(var field in Members(expected))
                {
                    if(r.ReadString()!=field.Name) throw new InvalidDataException("Unexpected phase checkpoint field");
                    field.SetValue(value,ReadDayCheckpointValue(r,field.FieldType,budget,budget!=null && OptionalField(field)));
                }
                return value;
            }
            throw new InvalidDataException("Unexpected phase checkpoint value type");
        }
    }
}
