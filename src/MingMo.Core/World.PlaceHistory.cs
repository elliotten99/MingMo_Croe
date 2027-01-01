using System;
using System.Collections.Generic;
using MingMo.Core.Spatial;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private static string AuthorityRole(string topic) => topic switch
        {
            "aggregate_collector_changed" => "collector",
            "aggregate_administration_changed" => "controller",
            "aggregate_contested_control" => "controller",
            _ => null
        };

        // ValidateJurisdictions already requires a specific decision with locally
        // settled evidence for each change. Also enforce the converse on the
        // published batch: only one such fact per actual transition, from its owner.
        private void CheckAuthorityFacts(WorldState draft,Batch batch)
        {
            var changes=new HashSet<(string region,string role)>();
            foreach(var pair in draft.Jurisdictions)
            {
                if(pair.Value.ControllerSince==batch.Month)changes.Add((pair.Key,"controller"));
                if(pair.Value.CollectorSince==batch.Month)changes.Add((pair.Key,"collector"));
            }
            foreach(var domain in batch.Facts)
            foreach(var fact in domain.Value)
            {
                var role=AuthorityRole(fact.Topic);
                if(role==null)continue;
                if(domain.Key!="polities" || !changes.Remove((fact.Subject,role)) ||
                    fact.N("effective_month",batch.Month)!=batch.Month)
                    throw new InvalidOperationException("Unmatched jurisdiction decision");
                var old=state.Jurisdictions[fact.Subject];
                var next=draft.Jurisdictions[fact.Subject];
                if(fact.S("former")!=(role=="collector"?old.Collector:old.Controller) ||
                    fact.S("polity")!=(role=="collector"?next.Collector:next.Controller))
                    throw new InvalidOperationException("Jurisdiction holders disagree with decision");
            }
            if(changes.Count!=0)throw new InvalidOperationException("Missing jurisdiction decision");
        }

        /// <summary>
        /// Detached observer view through an elapsed world second, inclusive.
        /// A site points to its reference group only. Legal title, administration
        /// and collection are separate regional terms [from, until), in seconds.
        /// An absent until means no replacement was committed by the requested cut.
        /// </summary>
        public DomainState ReadPlaceHistory(long asOf) => ReadPlaceHistory(asOf,null);

        /// <summary>Apply caller-sourced names to the detached view only.</summary>
        public DomainState ReadPlaceHistory(long asOf,PlaceNames names)
        {
            RequireWorldClock();
            if(asOf<0 || asOf>ElapsedSeconds)throw new ArgumentOutOfRangeException(nameof(asOf));
            var atlas=Atlas.Reference;
            atlas.Match(opening);
            var history=new DomainState();
            var header=history.Row("history");
            header.Numbers["as_of"]=asOf;
            header.Text["access"]="observer_only";
            header.Text["extent"]="reference_points_not_boundaries";
            header.Text["source_sha256"]=Atlas.DataHash;
            header.Text["time"]="elapsed_seconds";

            void Begin(string id,string role,string polity,Batch batch=null,Fact decision=null)
            {
                long from=batch==null?0:CloseAt(batch.CutoffExclusive);
                var region=history.Rows["region/"+id];
                string since=role+"_since";
                string prefix="term/"+id+"/"+role+"/";
                if(decision!=null)
                {
                    if(region.S(role)!=decision.S("former") || region.N(since)>=from)
                        throw new InvalidOperationException("Broken jurisdiction history");
                    history.Rows[prefix+Number(region.N(since))].Numbers["until"]=from;
                }
                region.Text[role]=polity;
                region.Numbers[since]=from;
                var key=prefix+Number(from);
                region.Refs.Add(key);
                var term=history.Row(key);
                term.Text["region"]=id;
                term.Text["role"]=role;
                term.Text["polity"]=polity;
                term.Numbers["from"]=from;
                term.Text["batch"]=batch?.Id??"opening";
                term.Text["basis"]=decision?.Basis??"opening";
                term.Text["topic"]=decision?.Topic??"opening";
                if(decision!=null)
                {
                    term.Text["former"]=decision.S("former");
                    term.Refs.AddRange(decision.Refs);
                }
            }

            foreach(var pair in opening.Regions)
            {
                var region=history.Row("region/"+pair.Key);
                region.Text["label"]=pair.Value.Label;
                region.Text["basin"]=pair.Value.Basin;
                region.Text["access_site"]=servicePlaces[pair.Key].AccessSite;
                Begin(pair.Key,"legal_polity",pair.Value.LegalPolity);
                Begin(pair.Key,"controller",pair.Value.Controller);
                Begin(pair.Key,"collector",pair.Value.Controller);
            }
            foreach(var pair in atlas.Sites)
            {
                var site=EnvironmentRules.CloneRecord(pair.Value);
                if(site.S("group")!="")site.Refs.Add("region/"+site.S("group"));
                history.Rows.Add("site/"+pair.Key,site);
            }
            foreach(var batch in LatestClose.Batches.Values)
            {
                if(CloseAt(batch.CutoffExclusive)>asOf)break;
                foreach(var fact in batch.Facts["polities"])
                {
                    var role=AuthorityRole(fact.Topic);
                    if(role!=null)Begin(fact.Subject,role,fact.S("polity"),batch,fact);
                }
            }
            BindMapPlaces(history,asOf);
            names?.Apply(history,asOf);
            return history;
        }
    }
}
