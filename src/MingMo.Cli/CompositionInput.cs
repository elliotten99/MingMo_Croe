using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MingMo.Core;

namespace MingMo.Cli
{
    internal static class CompositionInput
    {
        internal static Record Read(string path)
        {
            using(var doc=JsonDocument.Parse(File.ReadAllBytes(path)))
            {
                var root=doc.RootElement;
                if(root.ValueKind!=JsonValueKind.Object || root.EnumerateObject().Count()!=3 ||
                    root.GetProperty("schema").GetString()!="synthetic-clerical-opening/1")
                    throw new InvalidDataException("Expected an explicit synthetic-clerical-opening/1 data file.");
                int year=root.GetProperty("opening_year").GetInt32();
                var groups=root.GetProperty("initial_clerical");
                if(groups.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Expected explicit regional counts.");
                var result=new Record();result.Numbers.Add("enabled",1);result.Numbers.Add("opening_year",year);
                foreach(var region in groups.EnumerateObject())
                {
                    if(region.Value.ValueKind!=JsonValueKind.Number || !region.Value.TryGetInt64(out long count) || count<0 ||
                        result.Numbers.ContainsKey("initial_clerical/"+region.Name))
                        throw new InvalidDataException("Invalid or repeated regional count: "+region.Name);
                    result.Numbers.Add("initial_clerical/"+region.Name,count);
                }
                return result;
            }
        }
    }
}
