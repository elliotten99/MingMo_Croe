using MingMo.Core.People.Nature;
using A=MingMo.Core.People.Nature.PopulationAxis;

internal static class PopulationFrameChecks
{
    public static void Run()
    {
        int checks=0;
        void Check(bool ok,string message)
        {
            checks++;
            if(!ok)throw new InvalidOperationException(message);
        }
        void Reject(Action action,string message)
        {
            try{action();}
            catch(ArgumentException){checks++;return;}
            throw new InvalidOperationException(message);
        }
        const int day=30;
        const string key="support/a";
        PopulationCell Cell(A axis,string label,long lower,long upper)=>
            new PopulationCell(axis,label,lower,upper,"prior/"+axis+"/"+label,day);
        List<PopulationCell> Source(long people,long housed,long working)
        {
            var rows=new List<PopulationCell>();
            foreach(var axis in Enum.GetValues<A>())
            {
                long n=axis==A.Household?housed:axis==A.Livelihood?working:0;
                rows.Add(Cell(axis,"unknown",people-n,people-n));
                if(axis==A.Household || axis==A.Livelihood)rows.Add(Cell(axis,"known",n,n));
            }
            return rows;
        }
        var src=Source(10,8,5);
        var frame=new PopulationFrame(key,day,10,src);
        var h=(A.Household,"known");
        var w=(A.Livelihood,"known");
        var u=(A.Household,"unknown");
        Check(frame.Joint()==(10,10) && frame.Joint(h,h)==(8,8),"Independent axes inflated support");
        Check(frame.Joint(h,w)==(3,5) && frame.Joint(w,h,w)==(3,5),"Marginal attendance became exact");
        Check(frame.Joint(h,u)==(0,0) && frame.Joint(h,w,u)==(0,0),"Exclusive labels overlapped");
        Check(frame.Joint(h,w,(A.Property,"unknown"))==(3,5),"Unknown became a substantive property right");
        var reverse=new PopulationFrame(key,day,10,src.AsEnumerable().Reverse());
        Check(frame.Rows.SequenceEqual(reverse.Rows),"Source enumeration changed evidence order");
        Check(frame.Key==key && frame.Day==day && frame.People==10,"Frame identity");
        src.Clear();
        Check(frame.Rows.Count==9 && frame.Joint(w)==(5,5),"Caller mutated frame");
        Check(((IList<PopulationCell>)frame.Rows).IsReadOnly,"Rows were writable");
        var halves=frame.Split(A.Household,"known","support/known","support/rest");
        Check(halves.Selected.People==8 && halves.Remaining.People==2 &&
            halves.Selected.Joint(h)==(8,8) && halves.Remaining.Joint(h)==(0,0),"Wrong support split");
        Check(halves.Selected.Joint(w)==(3,5) && halves.Remaining.Joint(w)==(0,2),
            "Subgroups silently assigned a particular income");
        var original=PopulationFrame.Recombine(halves.Selected,halves.Remaining);
        Check(ReferenceEquals(original,frame) && original.Joint(h,w)==(3,5),
            "Recombination lost the parent constraints");
        Check(ReferenceEquals(original,PopulationFrame.Recombine(halves.Selected,halves.Remaining)),
            "Readback minted another support");
        Reject(()=>PopulationFrame.Recombine(halves.Selected,halves.Selected),"Reused left half");
        Reject(()=>PopulationFrame.Recombine(halves.Remaining,halves.Selected),"Reversed split roles");
        var other=frame.Split(A.Household,"known","support/known","support/rest");
        Reject(()=>PopulationFrame.Recombine(halves.Selected,other.Remaining),"Mixed operations with identical keys");
        Reject(()=>PopulationFrame.Recombine(halves.Selected,new PopulationFrame("support/rest",day,
            halves.Remaining.People,halves.Remaining.Rows)),"Copied evidence treated as sibling");
        var later=new PopulationFrame(key,day+1,10,frame.Rows.Select(r=>
            new PopulationCell(r.Axis,r.Label,r.Lower,r.Upper,r.Basis,day+1)))
            .Split(A.Household,"known","support/known","support/rest");
        Reject(()=>PopulationFrame.Recombine(halves.Selected,later.Remaining),"Mixed cuts");
        var nested=halves.Selected.Split(A.Residence,"unknown","one","empty");
        Check(nested.Remaining.People==0 && ReferenceEquals(frame,PopulationFrame.Recombine(
            PopulationFrame.Recombine(nested.Selected,nested.Remaining),halves.Remaining)),"Nested split lost lineage");
        bool blocked=false;
        try { halves.Selected.Split(A.Livelihood,"known","known/jobs","known/others"); }
        catch(InvalidOperationException){blocked=true;}
        Check(blocked,"Split uncertain headcount");
        Reject(()=>frame.Split(A.Household,"known","same","same"),"Overlapping support keys");
        var intervals=Source(10,8,5).Where(r=>r.Axis!=A.Knowledge).Concat(new[]{
            Cell(A.Knowledge,"witnessed",0,9),Cell(A.Knowledge,"other",1,2),Cell(A.Knowledge,"unknown",2,3)});
        var narrowed=new PopulationFrame(key,day,10,intervals);
        Check(narrowed.Joint((A.Knowledge,"witnessed"))==(5,7),"Complement limits ignored");
        Check(narrowed.Joint(h,w,(A.Knowledge,"witnessed"))==(0,5),"Three-way lower bound");
        Check(narrowed.Joint(h,(A.Knowledge,"witnessed"))==(3,7),"Implied lower bound");
        Check(new PopulationFrame(key,day,0,Source(0,0,0)).Joint(h,w)==(0,0),"Empty support");
        var huge=new PopulationFrame(key,day,long.MaxValue,Enum.GetValues<A>().SelectMany(axis=>new[]{
            Cell(axis,"unknown",0,long.MaxValue),Cell(axis,"known",0,long.MaxValue)}));
        Check(huge.Joint(Enum.GetValues<A>().Select(axis=>(axis,"known")).ToArray())==(0,long.MaxValue),
            "Overflowed seven uncertain partitions");
        var rows=Source(10,8,5);
        void Make(IEnumerable<PopulationCell> cells)=>new PopulationFrame(key,day,10,cells);
        Reject(()=>Make(rows.Skip(1)),"Missing axis");
        Reject(()=>Make(rows.Append(rows[0])),"Duplicate cell");
        Reject(()=>Make(rows.Append(Cell(A.Livelihood,"extra",1,1))),"Overspent partition");
        Reject(()=>Make(rows.Where(r=>r.Axis!=A.Property).Append(Cell(A.Property,"title",10,10))),
            "Required explicit unknown even when its count is zero");
        Reject(()=>Make(rows.Skip(1).Append(Cell(A.Residence,"unknown",0,9))),"Missing support");
        Reject(()=>Make(rows.Append(Cell(A.Household,"extra",0,11))),"Upper bound beyond population");
        Reject(()=>Make(rows.Append(new PopulationCell(A.Affiliation,"member",0,0,"event",day+1))),"Future evidence");
        Reject(()=>Make(rows.Append(new PopulationCell(A.Affiliation,"member",0,0,"event",day-1))),"Wrong observation cut");
        Reject(()=>Cell((A)127,"known",1,1),"Invented axis");
        Reject(()=>Cell(A.Affiliation," ",0,0),"Missing label");
        Reject(()=>new PopulationCell(A.Affiliation,"s",0,0,"",day),"Missing basis");
        Reject(()=>Cell(A.Property,"negative",-1,0),"Negative bound");
        Reject(()=>Cell(A.Property,"crossed",2,1),"Reversed bounds");
        Reject(()=>frame.Joint((A.Household,"absent")),"Missing label became zero");
        Reject(()=>frame.Joint(h,u,(A.Household,"absent")),"Early exit hid malformed condition");
        Reject(()=>new PopulationFrame("",day,10,rows),"Empty support key");
        Reject(()=>new PopulationFrame(key,day,-1,rows),"Negative support");
        // Small supports admit exhaustive direct counts without assuming
        // independence. Enumerate every pair of possible household/work sets.
        for(int pop=1;pop<=5;pop++)
        {
            int Count(int mask)=>System.Numerics.BitOperations.PopCount((uint)mask);
            var sets=Enumerable.Range(0,1<<pop).ToLookup(Count);
            for(int a=0;a<=pop;a++)
                for(int b=0;b<=pop;b++)
                {
                    var exact=from i in sets[a] from j in sets[b] select Count(i&j);
                    var bounds=new PopulationFrame(key,day,pop,Source(pop,a,b)).Joint(h,w);
                    Check(bounds==(exact.Min(),exact.Max()),"Wrong possible intersections");
                }
        }
        Console.WriteLine($"PASS employment-frame checks={checks} axes=7 support=10 overlap=3..5");
    }
}
