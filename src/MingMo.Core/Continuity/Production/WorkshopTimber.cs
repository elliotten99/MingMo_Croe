using System;
using System.Linq;

namespace MingMo.Core.Continuity
{
    internal static partial class ProductionClock
    {
        // Compare today's two possible input pools in the same order as
        // Advance. Only the marginal piece displaced by one cart is at risk.
        // A finished piece from the previous posting period has already left.
        internal static (long LostSeconds,long Tools,long Spare) TimberRisk(Record old,int day,long timber,long ore)
        {
            var kept=new Inputs(0,0,0,timber,ore);
            var spent=new Inputs(0,0,0,timber-1,ore);
            long lost=0,tools=0,spare=timber;
            void Piece(string kind,long count,long age)
            {
                long available=kept.Retain(kind,count);
                spare-=available;
                if(kind=="iron_tools")tools+=available;
                lost=checked(lost+(available-spent.Retain(kind,count))*age);
            }
            if((day-1)%Period!=0)
                foreach(string kind in new[]{"iron_tools","practice"})
                    Piece(kind,old.N(Ready+kind),Period*Shift);
            foreach(var p in old.Numbers.Reverse())
                if(p.Key.StartsWith(Wip,StringComparison.Ordinal) &&
                    (p.Key.EndsWith("/iron_tools",StringComparison.Ordinal) ||
                     p.Key.EndsWith("/practice",StringComparison.Ordinal)))
                    Piece(Kind(p.Key),p.Value,Age(p.Key));
            return (lost,tools,spare);
        }
    }
}
