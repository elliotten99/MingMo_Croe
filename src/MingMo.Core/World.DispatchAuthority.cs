using System;
using MingMo.Core.Continuity;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A local proposal can materialize the incumbent. Merely checking
        // authority must neither create a resident nor fill a vacant office.
        private string AuthorizedSteward(DomainState frame,string owner)
        {
            string seat=Key(owner,"steward","1");
            if(!CanSignToday(frame,owner) || !frame.Rows.TryGetValue(Member+seat,out var steward) ||
                steward.S("region")!=owner || steward.S("role")!="steward" ||
                steward.S("seat")!=Member+seat || steward.N("index")!=1)return null;
            string actor=options.Parameters.TryGetValue(OpeningMember+seat,out var profile)
                ? "local/"+Uri.EscapeDataString(profile.S("id")) : Member+seat;
            return steward.S("id")==actor ? actor : null;
        }
    }
}
