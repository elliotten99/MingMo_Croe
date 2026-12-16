using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MingMo.Core.People.Nature
{
    // Every axis counts the same people once. Labels within one axis are
    // mutually exclusive, including "unknown" (lack of a classification).
    public enum PopulationAxis
    {
        Residence, Household, Livelihood, Property, Affiliation, Wellbeing, Knowledge
    }

    public sealed class PopulationCell
    {
        public PopulationAxis Axis { get; }
        public string Label { get; }
        public long Lower { get; }
        public long Upper { get; }
        public string Basis { get; }
        public int ObservedDay { get; }

        public PopulationCell(PopulationAxis axis,string label,long lower,long upper,string basis,int observedDay)
        {
            if(!Enum.IsDefined(typeof(PopulationAxis),axis))throw new ArgumentOutOfRangeException(nameof(axis));
            if(string.IsNullOrWhiteSpace(label) || label!=label.Trim())throw new ArgumentException("Missing or ambiguous population label.",nameof(label));
            if(string.IsNullOrWhiteSpace(basis))throw new ArgumentException("Missing population evidence.",nameof(basis));
            if(observedDay<0)throw new ArgumentOutOfRangeException(nameof(observedDay));
            if(lower<0 || upper<lower)throw new ArgumentException("Invalid population bounds.");
            Axis=axis;
            Label=label;
            Lower=lower;
            Upper=upper;
            Basis=basis;
            ObservedDay=observedDay;
        }
    }

    public sealed class PopulationFrame
    {
        public const string Unknown="unknown";
        public string Key { get; }
        public int Day { get; }
        public long People { get; }
        public IReadOnlyList<PopulationCell> Rows { get; }

        // Keep the exact input evidence intact. Tightened bounds are consequences
        // of a whole partition, not measurements made by one row's source.
        private readonly Dictionary<(PopulationAxis Axis,string Label),(long Lower,long Upper)> bounds=
            new Dictionary<(PopulationAxis,string),(long,long)>();

        // A proof exists only for one call to Split. Names or equivalent counts
        // alone cannot establish disjointness, even at the same cutoff.
        private sealed class SplitProof
        {
            internal readonly PopulationFrame Parent;
            internal SplitProof(PopulationFrame parent) { Parent=parent; }
        }
        private readonly SplitProof proof;
        private readonly bool selectedSide;

        public PopulationFrame(string key,int day,long people,IEnumerable<PopulationCell> rows)
            :this(key,day,people,rows,null,false) { }

        private PopulationFrame(string key,int day,long people,IEnumerable<PopulationCell> rows,
            SplitProof link,bool selected)
        {
            proof=link;
            selectedSide=selected;
            if(string.IsNullOrWhiteSpace(key))throw new ArgumentException("Missing population support.",nameof(key));
            if(day<0)throw new ArgumentOutOfRangeException(nameof(day));
            if(people<0)throw new ArgumentOutOfRangeException(nameof(people));
            if(rows==null)throw new ArgumentNullException(nameof(rows));
            var source=rows.ToArray();
            if(source.Any(r=>r==null || r.ObservedDay!=day || r.Upper>people))
                throw new ArgumentException("Population cell falls outside the support or observation cut.");
            var byAxis=source.ToLookup(r=>r.Axis);
            foreach(PopulationAxis axis in Enum.GetValues(typeof(PopulationAxis)))
            {
                var partition=byAxis[axis];
                long minimum=0;
                BigInteger maximum=0;
                foreach(var r in partition)
                {
                    if(r.Lower>people-minimum)throw new ArgumentException("Disjoint counts exceed the population.");
                    minimum+=r.Lower;
                    maximum+=r.Upper;
                }
                if(maximum<people || !partition.Any(r=>r.Label==Unknown))
                    throw new ArgumentException("Incomplete population partition: "+axis);
                foreach(var r in partition)
                {
                    // An interval may be tighter once all other cells' limits are applied.
                    long lower=(long)BigInteger.Max(r.Lower,(BigInteger)people-(maximum-r.Upper));
                    long upper=Math.Min(r.Upper,people-(minimum-r.Lower));
                    if(!bounds.TryAdd((axis,r.Label),(lower,upper)))
                        throw new ArgumentException("Duplicate population label in one partition.");
                }
            }
            Key=key;
            Day=day;
            People=people;
            Rows=Array.AsReadOnly(source.OrderBy(r=>r.Axis).ThenBy(r=>r.Label,StringComparer.Ordinal).ToArray());
        }

        // Fréchet bounds. Subtract exclusions from the common support, flooring
        // after each term so even seven intervals of Int64.MaxValue are safe.
        public (long Lower,long Upper) Joint(params (PopulationAxis Axis,string Label)[] conditions)
        {
            if(conditions==null)throw new ArgumentNullException(nameof(conditions));
            long lower=People,upper=People;
            var seen=new Dictionary<PopulationAxis,string>();
            foreach(var condition in conditions)
            {
                if(!bounds.TryGetValue(condition,out var b))
                    throw new ArgumentException("Unrecorded population condition.",nameof(conditions));
                if(seen.TryGetValue(condition.Axis,out var label))
                {
                    if(label!=condition.Label)lower=upper=0;
                    continue;
                }
                seen.Add(condition.Axis,condition.Label);
                lower=Math.Max(0,lower-(People-b.Lower));
                upper=Math.Min(upper,b.Upper);
            }
            return (lower,upper);
        }

        // A measured cell can be separated from its complement. Other axes keep
        // ranges unless the support itself proves a tighter overlap. No identity,
        // ownership, obligation or permission is allocated by this projection.
        public (PopulationFrame Selected,PopulationFrame Remaining) Split(PopulationAxis axis,string label,
            string selectedKey,string remainingKey)
        {
            if(selectedKey==remainingKey || selectedKey==Key || remainingKey==Key)
                throw new ArgumentException("A split requires distinct support keys.");
            var cell=Joint((axis,label));
            if(cell.Lower!=cell.Upper)throw new InvalidOperationException("Cannot split an uncertain headcount.");
            long size=cell.Lower,rest=People-size;
            var selected=new List<PopulationCell>();
            var remaining=new List<PopulationCell>();
            foreach(var r in Rows)
            {
                var b=bounds[(r.Axis,r.Label)];
                var a=r.Axis==axis ?
                    (Lower:r.Label==label?size:0L,Upper:r.Label==label?size:0L) :
                    (Lower:Math.Max(0,b.Lower-rest),Upper:Math.Min(size,b.Upper));
                var c=r.Axis==axis ?
                    (Lower:r.Label==label?0L:b.Lower,Upper:r.Label==label?0L:b.Upper) :
                    (Lower:Math.Max(0,b.Lower-size),Upper:Math.Min(rest,b.Upper));
                selected.Add(new PopulationCell(r.Axis,r.Label,a.Lower,a.Upper,r.Basis,Day));
                remaining.Add(new PopulationCell(r.Axis,r.Label,c.Lower,c.Upper,r.Basis,Day));
            }
            var link=new SplitProof(this);
            return (new PopulationFrame(selectedKey,Day,size,selected,link,true),
                new PopulationFrame(remainingKey,Day,rest,remaining,link,false));
        }

        // Recover the exact evidence that preceded the split. Replaying this
        // read returns the same support without adding counts or creating rights.
        public static PopulationFrame Recombine(PopulationFrame selected,PopulationFrame remaining)
        {
            if(selected==null || remaining==null || !selected.selectedSide || remaining.selectedSide ||
                selected.proof==null || !ReferenceEquals(selected.proof,remaining.proof))
                throw new ArgumentException("Expected both complementary sides of one measured split.");
            return selected.proof.Parent;
        }
    }
}
