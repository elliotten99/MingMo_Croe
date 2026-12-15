using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Decisions;

namespace MingMo.Core.People.LocalContact
{
    // Optional, versioned fixture: an instrument identifies the legal holder's existing
    // share for one person and one inquiry. A separate dated command requests its use.
    // Neither item changes the title register or establishes residence.
    public static class ControlledTitleReview
    {
        public const string DeedPrefix = "controlled_title_deed_v1/";
        public const string RequestPrefix = "controlled_title_request_v1/";
        public const string Instrument = "controlled_title_instrument_v1";

        public static bool IsPrivateOption(string key) =>
            key.StartsWith(DeedPrefix,StringComparison.Ordinal) || key.StartsWith(RequestPrefix,StringComparison.Ordinal) ||
            ControlledTitleAppearance.IsPrivateOption(key);

        private static bool Named(string id, string prefix) =>
            id != null && id.StartsWith(prefix,StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(id.Substring(prefix.Length));

        private static bool Live(Record d, int month) => d != null && d.S("source")==Instrument &&
            d.N("from_month")>0 && d.N("from_month")<=month && d.N("through_month")>=month &&
            (d.N("revoked_month",-1)==0 || d.N("revoked_month")>month);

        internal static bool Eligible(WorldOptions options, Opening opening, string id, Record d, Record parcel, int month,
            Func<string,string,string,bool> activeResident)
        {
            if (!Named(id,DeedPrefix) || !Live(d,month) || parcel==null || d.S("right_kind")!="title" ||
                !Named(d.S("case_id"),"title-review/") || d.S("principal").Length==0 || d.S("presence").Length==0 ||
                !opening.PrivateHolders.TryGetValue(d.S("holder"),out var h) || h.Id!=d.S("holder") || h.Region!=d.S("region") ||
                parcel.S("region")!=h.Region || parcel.S("parcel_id")!=d.S("parcel_id") ||
                parcel.S("title_owner")!=h.Id || d.N("right_version")<=0 || d.N("right_version")!=parcel.N("right_version") ||
                d.N("share")<=0 || d.N("share")>parcel.N("case_land_units") ||
                !activeResident(d.S("principal"),h.Region,d.S("presence"))) return false;

            // Distinct cases for the same principal may inquire into the same holding.
            // Competing instruments for this case or a second principal for an
            // undivided holding cannot be resolved by enumeration order.
            return !options.Parameters.Any(p=>p.Key!=id && Named(p.Key,DeedPrefix) && Live(p.Value,month) &&
                (p.Value.S("case_id")==d.S("case_id") || (p.Value.S("holder")==h.Id &&
                 p.Value.S("parcel_id")==d.S("parcel_id") && p.Value.N("right_version")==d.N("right_version") &&
                 p.Value.S("principal")!=d.S("principal"))));
        }

        internal static Fact Proof(string id,Record d,int month)
        {
            var f=new Fact {Topic="title_holder_person",Subject=d.S("holder"),Basis=id};
            foreach(string field in new[]{"holder","principal","region","parcel_id","right_kind","case_id"}) f.Text[field]=d.S(field);
            foreach(string field in new[]{"share","right_version","from_month","through_month","revoked_month"}) f.Numbers[field]=d.N(field);
            f.Numbers["as_of"]=month-1;
            return f;
        }

        internal static void Add(MonthInput input, Record parcel, Fact proof)
        {
            if (!input.PreviousFacts.TryGetValue("title_filing_authority",out var facts))
                input.PreviousFacts["title_filing_authority"]=facts=new List<Fact>();
            if (facts.All(f=>f.Basis!=proof.Basis)) facts.Add(proof);
            // Only the fields the one petition needs may enter the district view.
            input.Land[parcel.S("region")]=new Record {
                Text={["region"]=parcel.S("region"),["parcel_id"]=parcel.S("parcel_id"),["title_owner"]=parcel.S("title_owner")},
                Numbers={["right_version"]=parcel.N("right_version"),["case_land_units"]=parcel.N("case_land_units")}
            };
        }

        private static bool MatchesCommand(Record command,Record d,int month) =>
            command!=null && command.N("send_month")==month && command.S("actor")==d.S("principal") &&
            command.N("transport_lag_months",1)>=1 && command.N("transport_lag_months",1)<=3 &&
            command.S("case_id")==d.S("case_id") && command.N("share")>0 && command.N("share")<=d.N("share");

        public static List<Signal> Proposals(WorldOptions options, Opening opening, WorldState prior, string worldKey,
            int month, Func<string,string,string,bool> activeResident)
        {
            var results=new List<Signal>();
            if (month<2 || month!=prior.Month+1 || !prior.Batches.TryGetValue(month-1,out var last)) return results;
            var chosen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var request in options.Parameters.Where(p=>Named(p.Key,RequestPrefix) && p.Value!=null && p.Value.N("send_month")==month))
            {
                var command=request.Value;
                string id=command.S("deed");
                if (!options.Parameters.TryGetValue(id,out var d) || d==null || !MatchesCommand(command,d,month) ||
                    !last.Land.TryGetValue(d.S("region"),out var parcel) ||
                    !Eligible(options,opening,id,d,parcel,month,activeResident)) continue;
                string key=d.S("case_id"), person=d.S("principal"), target=d.S("parcel_id");
                if (prior.SignalPools.Values.Any(n=>n.Topic=="inheritance_petition" && n.Source=="person:"+person &&
                    n.Values.S("case_id")==key) || !chosen.Add(key)) continue;
                // Conflicting quantity or dispatch terms for this filing do not identify a single instruction.
                if(options.Parameters.Any(p=>Named(p.Key,RequestPrefix) && p.Value!=null && p.Value.S("deed")==id &&
                    MatchesCommand(p.Value,d,month) && (p.Value.N("share")!=command.N("share") ||
                    p.Value.N("transport_lag_months",1)!=command.N("transport_lag_months",1)))) continue;
                var cut=new DecisionReadPoint(worldKey,last.Id,last.Month,last.CutoffExclusive,DecisionReadPhase.DayClosed);
                var input=new MonthInput {Month=month,Opening=opening,Jurisdictions=prior.Jurisdictions};
                input.PreviousFacts["world_cut"]=new List<Fact>{new Fact {Topic="world_cut",Basis=last.Id,
                    Text={["world_key"]=worldKey},Numbers={["version"]=last.Month,["day"]=cut.Day}}};
                Add(input,parcel,Proof(id,d,month));
                var actor=new PersonDecisionContext {ActorKind=DecisionActorKind.Person, ActorId=person,Address="person:"+person,
                    Resolution=Instrument,Day=cut.Day,PlayerControlled=true};
                CommittedDecisionContext Bind() => DecisionCutoff.Bind(actor,cut,cut,Array.Empty<DecisionReadPoint>(),Array.Empty<CommittedDecisionNotice>());
                var opportunity=TitleReviewDispatch.Opportunity(input,Bind(),key,d.S("holder"),command.N("share"));
                if(opportunity==null) continue;
                actor.Permissions=new[]{
                    new DecisionPermission{Id=id,ActorId=person,Scope=TitleFilingAuthority.Review,TargetId=target,FromDay=cut.Day,ThroughDay=cut.Day},
                    new DecisionPermission{Id=request.Key,ActorId=person,Scope="control:"+Instrument,TargetId=opportunity.Id,FromDay=cut.Day,ThroughDay=cut.Day}};
                var context=Bind();
                var act=new PlayerDecisionCommand{ActorId=person,ControllerId=Instrument,OpportunityId=opportunity.Id,PermissionId=request.Key};
                var choice=context.Select(cut,new[]{opportunity},act).Intent;
                var mail=TitleReviewDispatch.Propose(input,context,choice,key,d.S("holder"),command.N("share"),act);
                if(mail==null)continue;
                mail.Lag=(int)command.N("transport_lag_months",1);
                mail.Values.Text["filing_command"]=request.Key;
                mail.Values.Refs.Add(request.Key);
                results.Add(mail);
            }
            return results;
        }

        internal static bool MatchesMail(WorldOptions options, Observation mail, out Record deed)
        {
            deed=null;
            var v=mail.Values;
            string id=v.S("holder_binding"), commandId=v.S("filing_command");
            if (mail.Topic!="inheritance_petition" || !Named(id,DeedPrefix) || !Named(commandId,RequestPrefix) ||
                !options.Parameters.TryGetValue(id,out deed) || deed==null ||
                !options.Parameters.TryGetValue(commandId,out var command) || command==null || command.S("deed")!=id ||
                !Live(deed,mail.SourceMonth) || !MatchesCommand(command,deed,mail.SourceMonth) ||
                (mail.DueMonth>0 && mail.DueMonth-mail.SourceMonth!=command.N("transport_lag_months",1))) return false;
            var registered=deed;
            return mail.Source=="person:"+deed.S("principal") && mail.Recipient=="region:"+deed.S("region") &&
                v.S("actor")==deed.S("principal") && v.S("mode")=="self" && v.S("operation")==TitleFilingAuthority.Review &&
                v.S("observation_key")==deed.S("case_id") && v.N("area")==command.N("share") &&
                v.N("as_of")==mail.SourceMonth && v.N("expected_version")==deed.N("right_version") &&
                new[]{"principal","holder","case_id","parcel_id","right_kind","region"}.All(f=>v.S(f)==registered.S(f)) &&
                Named(v.S("filing_intent"),"person-intent/") &&
                v.Refs.SequenceEqual(new[]{id,v.S("filing_intent"),commandId});
        }

        public static bool CanDeliver(WorldOptions options, Opening opening, WorldState current, Observation mail,
            int month, Func<string,string,string,bool> activeResident)
        {
            if (!MatchesMail(options,mail,out var d) || mail.SourceMonth>month ||
                !current.Domains.TryGetValue("land",out var land) || !land.Rows.TryGetValue("parcel/"+d.S("parcel_id"),out var row))
                return false;
            var parcel=new Record {Text=row.Text,Numbers={["right_version"]=row.N("right_version"),["case_land_units"]=row.N("land_units")}};
            return Eligible(options,opening,mail.Values.S("holder_binding"),d,parcel,month,activeResident);
        }

        public static void ProjectCourt(WorldOptions options, Opening opening, MonthInput input,
            IReadOnlyDictionary<string,Record> currentLand, Func<string,string,string,bool> activeResident)
        {
            foreach(var n in input.Known.Values.Where(n=>n.Topic=="inheritance_petition" && n.Status=="received" &&
                n.ReceivedMonth>n.SourceMonth && n.ReceivedMonth<input.Month && n.Source.StartsWith("person:",StringComparison.Ordinal)))
            {
                if(!MatchesMail(options,n,out var d) || !currentLand.TryGetValue(d.S("region"),out var parcel) ||
                    !Eligible(options,opening,n.Values.S("holder_binding"),d,parcel,input.Month,activeResident)) continue;
                Add(input,parcel,Proof(n.Values.S("holder_binding"),d,input.Month));
            }
        }
    }
}
