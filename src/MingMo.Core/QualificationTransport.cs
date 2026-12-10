using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    // Adapts the already-existing general qualification subset to real migration.
    // The World owns ticket selection and all population/outbound/inbound posting.
    // Internally we reuse Society's conserved subset algorithm; no clerical skill,
    // profession, appointment, population or second qualification stock is created.
    internal static class QualificationTransportRules
    {
        internal static bool Enabled(Opening opening)
        {
            return opening.Metadata.N("qualification_transport_enabled")==1 &&
                opening.Metadata.N("population_composition_enabled")!=1;
        }

        internal static Dictionary<string,long> Snapshot(Account account,bool incoming,bool enabled)
        {
            string prefix=incoming?"skill_in/":"skill_out/";
            if(!enabled)return new[]{"clerical","other_qualified","other_residents"}
                .ToDictionary(k=>k,k=>account.N(prefix+k),StringComparer.Ordinal);
            // These internal names are a private adapter, not claims about an
            // unknown occupational breakdown. Only two known-status keys leave NAT.
            return new Dictionary<string,long>(StringComparer.Ordinal)
            {
                {"clerical",0},
                {"other_qualified",account.N(prefix+"qualified")},
                {"other_residents",account.N(prefix+"qualification_unknown")}
            };
        }

        internal static Dictionary<string,long> Publish(IReadOnlyDictionary<string,long> internalGroups)
        {
            if(internalGroups==null || internalGroups.Count!=3 ||
               !internalGroups.TryGetValue("clerical",out var clerical) || clerical!=0 ||
               !internalGroups.TryGetValue("other_qualified",out var qualified) || qualified<0 ||
               !internalGroups.TryGetValue("other_residents",out var unknown) || unknown<0)
                throw new InvalidOperationException("General qualification transport cannot invent a specialized skill.");
            return new Dictionary<string,long>(StringComparer.Ordinal)
            {
                {"qualified",qualified},{"qualification_unknown",unknown}
            };
        }
    }
}
