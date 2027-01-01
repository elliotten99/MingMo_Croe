using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace MingMo.Core
{
    // Replay saves carry the released opening and external interventions.
    // Daily saves materialize the complete committed world and in-flight phase.
    // World.Load verifies the same canonical state digest after either path.
    public static partial class WorldSave
    {
        private static readonly Dictionary<Type,FieldInfo[]> Fields = new Dictionary<Type,FieldInfo[]>();
        private static readonly object FieldLock = new object();

        internal static FieldInfo[] Members(Type t)
        {
            lock (FieldLock)
            {
                if (!Fields.TryGetValue(t, out var result))
                {
                    result=t.GetFields(BindingFlags.Public|BindingFlags.Instance)
                           .OrderBy(f=>f.Name,StringComparer.Ordinal).ToArray();
                    Fields.Add(t,result);
                }
                return result;
            }
        }

        internal static T Copy<T>(T value) { return (T)CopyObject(value); }

        private static object CopyObject(object value)
        {
            if (value==null) return null;
            var t=value.GetType();
            if (t.IsPrimitive || t==typeof(string) || t.IsEnum) return value;
            // Typed clones avoid boxing and repeated insertion. These exact DTO
            // collections contain only immutable values and use ordinal keys.
            if (t==typeof(SortedDictionary<string,long>))
                return new SortedDictionary<string,long>((SortedDictionary<string,long>)value,StringComparer.Ordinal);
            if (t==typeof(SortedDictionary<string,string>))
                return new SortedDictionary<string,string>((SortedDictionary<string,string>)value,StringComparer.Ordinal);
            if (t==typeof(List<string>)) return new List<string>((List<string>)value);
            if (value is IDictionary map)
            {
                var args=t.GetGenericArguments();
                var dest=(IDictionary)(args.Length==2 && args[0]==typeof(string)
                    ? Activator.CreateInstance(t,new object[]{StringComparer.Ordinal}) : Activator.CreateInstance(t));
                foreach (DictionaryEntry pair in map) dest.Add(pair.Key,CopyObject(pair.Value));
                return dest;
            }
            if (value is IList seq)
            {
                var dest=(IList)Activator.CreateInstance(t);
                foreach (var entry in seq) dest.Add(CopyObject(entry));
                return dest;
            }
            var copy=Activator.CreateInstance(t);
            foreach (var field in Members(t)) field.SetValue(copy,CopyObject(field.GetValue(value)));
            return copy;
        }

        internal static string Digest(params object[] values)
        {
            using (var sha=SHA256.Create())
            using (var output=new CryptoStream(Stream.Null,sha,CryptoStreamMode.Write))
            // Feed SHA-256 in blocks instead of per tag, key and scalar.
            using (var buffer=new BufferedStream(output,256))
            using (var writer=new BinaryWriter(buffer,Encoding.UTF8,true))
            {
                foreach (var item in values) Canonical(writer,item);
                writer.Flush(); output.FlushFinalBlock();
                return BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
            }
        }

        private static void WriteLong(BinaryWriter w,long value)
        {
            w.Write((byte)2); w.Write(value);
        }

        private static void Canonical(BinaryWriter w,object v,CheckpointBudget budget=null,Type expected=null,bool optional=false)
        {
            if (v==null)
            {
                if(budget!=null && !optional)throw new InvalidDataException("Missing checkpoint value");
                w.Write((byte)0); return;
            }
            if (v is string s) { budget?.CheckString(s); w.Write((byte)1); w.Write(s); return; }
            if (v is long n) { WriteLong(w,n); return; }
            if (v is int i) { w.Write((byte)3); w.Write(i); return; }
            if (v is bool b) { w.Write((byte)4); w.Write(b); return; }
            if(expected!=null && v.GetType()!=expected &&
               !(expected==typeof(Intervention) && (v is AdmissionExperiment || v is ResidentCoverageChange)))
                throw new InvalidDataException("Unsupported checkpoint subtype");
            if (v is IDictionary map)
            {
                budget?.Entries(map.Count);
                w.Write((byte)5); w.Write(map.Count);
                // Avoid boxed DictionaryEntry and Int64 values on the most
                // common maps. Segmented saves still run all schema checks.
                if (budget==null && v.GetType()==typeof(SortedDictionary<string,long>))
                {
                    foreach (var pair in (SortedDictionary<string,long>)v)
                    {
                        Canonical(w,pair.Key);
                        WriteLong(w,pair.Value);
                    }
                    return;
                }
                if (budget==null && v.GetType()==typeof(SortedDictionary<string,string>))
                {
                    foreach (var pair in (SortedDictionary<string,string>)v)
                    {
                        Canonical(w,pair.Key);
                        Canonical(w,pair.Value);
                    }
                    return;
                }
                var args=expected?.GetGenericArguments();
                // Runtime DTOs use ordinal string/numeric sorted dictionaries.
                foreach (DictionaryEntry item in map)
                {
                    Canonical(w,item.Key,budget,args?[0]);
                    Canonical(w,item.Value,budget,args?[1]);
                }
                return;
            }
            if (v is IList list)
            {
                var type=expected?.GetGenericArguments()[0];
                budget?.Entries(list.Count);
                w.Write((byte)6); w.Write(list.Count);
                foreach (var item in list) Canonical(w,item,budget,type);
                return;
            }
            w.Write((byte)7); w.Write(v.GetType().Name);
            foreach (var f in Members(v.GetType()))
            {
                w.Write(f.Name);
                Canonical(w,f.GetValue(v),budget,budget==null?null:f.FieldType,budget!=null && OptionalField(f));
            }
        }

        private static void WriteRecord(BinaryWriter w,Record row)
        {
            w.Write(row.Numbers.Count);
            foreach(var kv in row.Numbers){w.Write(kv.Key);w.Write(kv.Value);}
            w.Write(row.Text.Count);
            foreach(var kv in row.Text){w.Write(kv.Key);w.Write(kv.Value);}
            w.Write(row.Refs.Count); foreach(var s in row.Refs) w.Write(s);
        }

        private static int Count(BinaryReader r)
        {
            int n=r.ReadInt32();
            if (n<0 || n>100000) throw new InvalidDataException("Invalid serialized count");
            return n;
        }

        private static Record ReadRecord(BinaryReader r)
        {
            var row=new Record();
            int n=Count(r); for(int i=0;i<n;i++) row.Numbers.Add(r.ReadString(),r.ReadInt64());
            n=Count(r); for(int i=0;i<n;i++) row.Text.Add(r.ReadString(),r.ReadString());
            n=Count(r); for(int i=0;i<n;i++) row.Refs.Add(r.ReadString());
            return row;
        }

        private static void WriteOptions(BinaryWriter w,WorldOptions o)
        {
            w.Write(o.Seed); w.Write(o.StartYear); w.Write(o.Profile); w.Write(o.Shock);
            w.Write(o.Relief); w.Write(o.Details); w.Write(o.HistoryEnabled);
            w.Write(o.BlockedRoutes.Count); foreach(var s in o.BlockedRoutes) w.Write(s);
            w.Write(o.Parameters.Count);
            foreach(var item in o.Parameters){w.Write(item.Key);WriteRecord(w,item.Value);}
        }

        private static WorldOptions Options(BinaryReader r)
        {
            var o=new WorldOptions{Seed=r.ReadInt64(),StartYear=r.ReadInt32(),Profile=r.ReadString(),
                Shock=r.ReadBoolean(),Relief=r.ReadBoolean(),Details=r.ReadBoolean(),HistoryEnabled=r.ReadBoolean()};
            int n=Count(r); for(int i=0;i<n;i++) o.BlockedRoutes.Add(r.ReadString());
            n=Count(r); for(int i=0;i<n;i++) o.Parameters.Add(r.ReadString(),ReadRecord(r));
            return o;
        }

        private const int AdmissionSaveVersion=2, ResidentCoverageSaveVersion=3;

        internal sealed class Header
        {
            public WorldOptions Options;
            public World.DayCheckpoint DayCheckpoint;
            public SortedDictionary<string,Record> ArrivalStatusChoices;
            public int Day;
            public string Configuration, Result;
            internal string TownData;
            public List<Intervention> Inputs=new List<Intervention>();
        }

        internal static string Encode(WorldOptions options,string release,WorldState state,string digest)
        {
            using(var stream=new MemoryStream())
            using(var w=new BinaryWriter(stream,Encoding.UTF8,true))
            {
                bool admission=state.Interventions.Any(x=>x is AdmissionExperiment);
                bool coverage=state.Interventions.Any(x=>x is ResidentCoverageChange);
                w.Write(coverage?ResidentCoverageSaveVersion:admission?AdmissionSaveVersion:World.FormatVersion); w.Write(World.EngineVersion);
                WriteOptions(w,options); w.Write(release); w.Write(state.Day); w.Write(state.Interventions.Count);
                foreach(var change in state.Interventions)
                {
                    w.Write(change.Day); w.Write(change.Key);
                    if(coverage)w.Write((byte)(change is ResidentCoverageChange?2:change is AdmissionExperiment?1:0));
                    else if(admission)w.Write(change is AdmissionExperiment);
                    if(change is AdmissionExperiment experiment)
                    {
                        w.Write(experiment.Kind);w.Write(experiment.Target);
                        w.Write(experiment.ThroughMonth);w.Write(experiment.Places);
                    }
                    else if(change is ResidentCoverageChange resident)
                    {
                        w.Write(resident.Person);w.Write(resident.ExpectedVersion);w.Write(resident.Materialize);
                    }
                    else w.Write(change.PoolId);
                }
                w.Write(digest); w.Flush();
                var body=Convert.ToBase64String(stream.ToArray());
                return (coverage?"MINGMO3.":admission?"MINGMO2.":"MINGMO1.")+body+"."+Digest(body);
            }
        }

        internal static Header Decode(string saved)
        {
            if(saved!=null && saved.StartsWith(TownPrefix,StringComparison.Ordinal))return DecodeTown(saved);
            if(saved!=null && saved.StartsWith(SegmentPrefix,StringComparison.Ordinal))return DecodeSegments(saved);
            if(saved!=null && saved.StartsWith(DayCheckpointPrefix,StringComparison.Ordinal))return DecodeDayCheckpoint(saved);
            if (saved==null || saved.Length>16000000) throw new InvalidDataException("Invalid save size");
            var words=saved.Split('.');
            if (words.Length!=3 || (words[0]!="MINGMO1" && words[0]!="MINGMO2" && words[0]!="MINGMO3") || words[2]!=Digest(words[1]))
                throw new InvalidDataException("Invalid save envelope or checksum");
            using(var stream=new MemoryStream(Convert.FromBase64String(words[1]), false))
            using(var r=new BinaryReader(stream,Encoding.UTF8))
            {
                bool admission=words[0]=="MINGMO2";
                bool coverage=words[0]=="MINGMO3";
                if(r.ReadInt32()!=(coverage?ResidentCoverageSaveVersion:admission?AdmissionSaveVersion:World.FormatVersion) || r.ReadString()!=World.EngineVersion)
                    throw new InvalidDataException("Unsupported managed save release");
                var h=new Header{Options=Options(r),Configuration=r.ReadString(),Day=r.ReadInt32()};
                if(Game.ReadBaseline(h.Options)==Game.WorldBaseline)throw new InvalidDataException("V5 requires a segmented checkpoint");
                if(h.Day<0) throw new InvalidDataException("Invalid saved day");
                int count=Count(r);
                for(int i=0;i<count;i++)
                {
                    int day=r.ReadInt32();string key=r.ReadString();
                    int tag=coverage?r.ReadByte():admission && r.ReadBoolean()?1:0;
                    Intervention change;
                    if(tag==0) change=new Intervention{PoolId=r.ReadString()};
                    else if(tag==1) change=new AdmissionExperiment{Kind=r.ReadString(),Target=r.ReadString(),ThroughMonth=r.ReadInt32(),Places=r.ReadInt64()};
                    else if(tag==2) change=new ResidentCoverageChange{Person=r.ReadString(),ExpectedVersion=r.ReadInt64(),Materialize=r.ReadBoolean()};
                    else throw new InvalidDataException("Unknown native intervention tag");
                    change.Day=day;change.Key=key;h.Inputs.Add(change);
                }
                h.Result=r.ReadString();
                if(stream.Position!=stream.Length) throw new InvalidDataException("Trailing save data");
                return h;
            }
        }

        public static WorldOptions ReadOptions(string saved) { return Decode(saved).Options; }
    }
}
