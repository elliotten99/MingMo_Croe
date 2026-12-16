using System;
using System.Collections.Generic;

namespace MingMo.Core
{
    public sealed partial class World
    {
        // A derived lookup only. SignalPools owns every archived document.
        // Before a month closes, planners need the most recent source at the
        // previous cutoff and the ordinal list of this month's actual receipts.
        private sealed class PostIndex
        {
            internal DomainState Cut;
            internal readonly SortedSet<string> Received=new SortedSet<string>(StringComparer.Ordinal);
            internal readonly Dictionary<string,string> Prior=new Dictionary<string,string>(StringComparer.Ordinal);

            internal void File(WorldState closed,Observation note)
            {
                string key=PostKey(note);
                if(Prior.TryGetValue(key,out string id))
                {
                    var old=closed.SignalPools[id];
                    // A full ordinal pass through SignalPools used to keep the
                    // first id at equal source month, regardless of arrival day.
                    if(old.SourceMonth>note.SourceMonth || old.SourceMonth==note.SourceMonth &&
                        StringComparer.Ordinal.Compare(id,note.Id)<=0)return;
                }
                Prior[key]=note.Id;
            }
        }

        private PostIndex postIndex;

        private PostIndex PostsAt(WorldState closed)
        {
            var cut=closed.Domains[DayFrame];
            if(postIndex!=null && ReferenceEquals(postIndex.Cut,cut))return postIndex;

            // Restore, or retry after a discarded close. Never use a proposal's
            // index for a different frame even if day and batch numbers match.
            var fresh=new PostIndex {Cut=cut};
            // Group exact components first. Escape only the winning versions
            // into canonical keys, not every superseded letter on a cold read.
            var prior=new Dictionary<(string,string,string,string),Observation>();
            foreach(var note in closed.SignalPools.Values)
            {
                if(note.Status!="received" || !IsPost(note))continue;
                if(note.ReceivedMonth<=closed.Month)
                {
                    var slot=(note.Recipient,note.Topic,note.Source,PostGroup(note));
                    if(!prior.TryGetValue(slot,out var old) || old.SourceMonth<note.SourceMonth)prior[slot]=note;
                }
                else if(note.ReceivedMonth==closed.Month+1)fresh.Received.Add(note.Id);
            }
            foreach(var winner in prior.Values)fresh.File(closed,winner);
            return postIndex=fresh;
        }
    }
}
