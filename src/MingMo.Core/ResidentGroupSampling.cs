using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace MingMo.Core
{
    // Synthetic neutral composition of an already admitted migration. It does
    // not decide who consents, how many leave, their route, or a job on arrival.
    public static class ResidentGroupSampling
    {
        internal static readonly string[] GroupNames={"clerical","other_qualified","other_residents"};

        internal static readonly string[] QualificationGroups={"qualified","qualification_unknown"};

        // For a uniform integer phase in [0,N), the expected carried total up
        // to a census boundary B is n*B/N: the remainder rounds up for exactly
        // (n*B)%N phases. Adjacent differences conserve the entire n-person flow.
        public static Dictionary<string,long> AtPhase(IReadOnlyDictionary<string,long> groups,long count,long phase)
            => AtPhase(groups,count,phase,GroupNames);

        private static Dictionary<string,long> AtPhase(IReadOnlyDictionary<string,long> groups,long count,long phase,string[] names)
        {
            if(groups==null || groups.Count!=names.Length || names.Any(g=>!groups.ContainsKey(g) || groups[g]<0))
                throw new ArgumentException("A nonnegative count is required for each resident group",nameof(groups));
            long total=groups.Values.Sum();
            if(count<0 || count>total)throw new ArgumentOutOfRangeException(nameof(count));
            if(phase<0 || phase>=Math.Max(1L,total))throw new ArgumentOutOfRangeException(nameof(phase));
            var shares=new Dictionary<string,long>(StringComparer.Ordinal);
            long boundary=0,previous=0;
            foreach(var group in names)
            {
                boundary+=groups[group];
                long end=total==0 ? 0 : (long)(((BigInteger)count*boundary+phase)/total);
                shares.Add(group,end-previous);
                previous=end;
            }
            return shares;
        }

        internal static Dictionary<string,long> Draw(Dictionary<string,long> groups,long count,long seed,string origin,int month,string shipment,string[] names)
        {
            long total=groups.Values.Sum();
            if(count==0 || count==total)return AtPhase(groups,count,0,names);
            // Reject the incomplete interval before taking the remainder. Every
            // possible phase has the same number of accepted 64-bit words.
            ulong bound=(ulong)total;
            ulong threshold=unchecked(0UL-bound)%bound;
            for(int attempt=0;;attempt++)
            {
                string digest=WorldSave.Digest("migration/resident-composition/1",seed,origin,month,shipment,attempt);
                ulong word=ulong.Parse(digest.Substring(0,16),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture);
                if(word>=threshold)return AtPhase(groups,count,(long)(word%bound),names);
            }
        }
    }
}
