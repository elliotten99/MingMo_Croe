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
    // A save describes the released opening and the externally recorded interventions.
    // Load replays the same public clock and verifies the whole state's canonical digest.
    // Restore cost is proportional to elapsed batches; this format is not a random-access dump.
    public static class WorldSave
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
            using (var writer=new BinaryWriter(output,Encoding.UTF8,true))
            {
                foreach (var item in values) Canonical(writer,item);
                writer.Flush(); output.FlushFinalBlock();
                return BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
            }
        }

        private static void Canonical(BinaryWriter w,object v)
        {
            if (v==null) { w.Write((byte)0); return; }
            if (v is string s) { w.Write((byte)1); w.Write(s); return; }
            if (v is long n) { w.Write((byte)2); w.Write(n); return; }
            if (v is int i) { w.Write((byte)3); w.Write(i); return; }
            if (v is bool b) { w.Write((byte)4); w.Write(b); return; }
            if (v is IDictionary map)
            {
                w.Write((byte)5); w.Write(map.Count);
                // Runtime DTOs use ordinal string/numeric sorted dictionaries.
                foreach (DictionaryEntry item in map) { Canonical(w,item.Key); Canonical(w,item.Value); }
                return;
            }
            if (v is IList list)
            {
                w.Write((byte)6); w.Write(list.Count);
                foreach (var item in list) Canonical(w,item);
                return;
            }
            w.Write((byte)7); w.Write(v.GetType().Name);
            foreach (var f in Members(v.GetType())) { w.Write(f.Name); Canonical(w,f.GetValue(v)); }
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

        private const int AdmissionSaveVersion=2;

        internal sealed class Header
        {
            public WorldOptions Options;
            public int Day;
            public string Configuration, Result;
            public List<Intervention> Inputs=new List<Intervention>();
        }

        internal static string Encode(WorldOptions options,string release,WorldState state,string digest)
        {
            using(var stream=new MemoryStream())
            using(var w=new BinaryWriter(stream,Encoding.UTF8,true))
            {
                bool admission=state.Interventions.Any(x=>x is AdmissionExperiment);
                w.Write(admission?AdmissionSaveVersion:World.FormatVersion); w.Write(World.EngineVersion);
                WriteOptions(w,options); w.Write(release); w.Write(state.Day); w.Write(state.Interventions.Count);
                foreach(var change in state.Interventions)
                {
                    w.Write(change.Day); w.Write(change.Key);
                    if(admission)w.Write(change is AdmissionExperiment);
                    if(change is AdmissionExperiment experiment)
                    {
                        w.Write(experiment.Kind);w.Write(experiment.Target);
                        w.Write(experiment.ThroughMonth);w.Write(experiment.Places);
                    }
                    else w.Write(change.PoolId);
                }
                w.Write(digest); w.Flush();
                var body=Convert.ToBase64String(stream.ToArray());
                return (admission?"MINGMO2.":"MINGMO1.")+body+"."+Digest(body);
            }
        }

        internal static Header Decode(string saved)
        {
            if (saved==null || saved.Length>16000000) throw new InvalidDataException("Invalid save size");
            var words=saved.Split('.');
            if (words.Length!=3 || (words[0]!="MINGMO1" && words[0]!="MINGMO2") || words[2]!=Digest(words[1]))
                throw new InvalidDataException("Invalid save envelope or checksum");
            using(var stream=new MemoryStream(Convert.FromBase64String(words[1]), false))
            using(var r=new BinaryReader(stream,Encoding.UTF8))
            {
                bool admission=words[0]=="MINGMO2";
                if(r.ReadInt32()!=(admission?AdmissionSaveVersion:World.FormatVersion) || r.ReadString()!=World.EngineVersion)
                    throw new InvalidDataException("Unsupported managed save release");
                var h=new Header{Options=Options(r),Configuration=r.ReadString(),Day=r.ReadInt32()};
                if(h.Day<0) throw new InvalidDataException("Invalid saved day");
                int count=Count(r);
                for(int i=0;i<count;i++)
                {
                    int day=r.ReadInt32();string key=r.ReadString();
                    Intervention change=admission && r.ReadBoolean()
                        ? (Intervention)new AdmissionExperiment{Kind=r.ReadString(),Target=r.ReadString(),ThroughMonth=r.ReadInt32(),Places=r.ReadInt64()}
                        : new Intervention{PoolId=r.ReadString()};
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
