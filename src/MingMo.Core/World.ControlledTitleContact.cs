using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.LocalContact;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private static bool IsControlledTitleMail(Observation mail) =>
            mail.Topic==ControlledTitleAppearance.Topic ||
            mail.Topic=="inheritance_petition" && mail.Source.StartsWith("person:",StringComparison.Ordinal);

        private bool HasFiledTitleCommands =>
            options.Parameters.Keys.Any(key=>key.StartsWith(ControlledTitleReview.RequestPrefix,StringComparison.Ordinal));

        private bool ActiveTitleApplicant(WorldState cut,string person,string region,string presence)
        {
            return options.Parameters.TryGetValue(SyntheticResidentCoveragePrefix+person,out var anchor) &&
                anchor.S("region")==region && anchor.S("presence")==presence &&
                cut.Accounts.TryGetValue(region,out var account) &&
                account.N(ActiveResident+person)>0 && account.S(ResidentIdentityOutcome+person)=="" &&
                account.Deaths==state.Accounts[region].Deaths;
        }

        private bool MayReceiveControlledTitle(WorldState draft,Observation mail,int month) =>
            mail.Topic==ControlledTitleAppearance.Topic
                ? ControlledTitleAppearance.CanDeliver(options,opening,draft,mail,month)
                : ControlledTitleReview.CanDeliver(options,opening,draft,mail,month,
                (person,region,presence)=>ActiveTitleApplicant(draft,person,region,presence));

        private void SendControlledTitle(WorldState draft,Batch batch)
        {
            if(!HasFiledTitleCommands)return;
            var fillings=ControlledTitleReview.Proposals(options,opening,state,behaviourKey,batch.Month,
                (person,region,presence)=>ActiveTitleApplicant(state,person,region,presence));
            var appearances=UsesDailyArrivalReview ? Enumerable.Empty<Signal>() :
                ControlledTitleAppearance.Proposals(options,opening,state,batch.Month);
            foreach(var signal in fillings.Concat(appearances))
            {
                var note=new Observation{Source=signal.Sender,Recipient=signal.Recipient,Topic=signal.Topic,
                    SourceMonth=batch.Month,Values=signal.Values};
                if(!MayReceiveControlledTitle(draft,note,batch.Month))continue;
                string region=signal.Values.S("region");
                AddSignal(draft,batch,signal,false,region,region);
            }
        }

        private static bool IsDailyTitleAppearance(Observation mail) =>
            mail.Topic==ControlledTitleAppearance.Topic && mail.Values.N(DailyStatusSent)>0;

        private void StageDailyTitleAppearance(int day,WorldState authority,ref List<Observation> updates)
        {
            if(!HasFiledTitleCommands || !options.Parameters.Keys.Any(
                key=>key.StartsWith(ControlledTitleAppearance.SeenPrefix,StringComparison.Ordinal)))return;

            foreach(var pending in state.SignalPools.Values.Where(n=>n.Status=="pending" &&
                IsDailyTitleAppearance(n) && n.Values.N(DailyStatusDue)<=day))
            {
                var received=WorldSave.Copy(pending);
                if(ControlledTitleAppearance.CanDeliverOnDay(options,opening,authority,pending,day))
                {
                    received.Status="received";
                    received.ReceivedMonth=BusinessMonthForDay(day);
                    received.Values.Numbers[DailyStatusReached]=day;
                }
                else received.Status="expired";
                (updates??=new List<Observation>()).Add(received);
            }

            foreach(var signal in ControlledTitleAppearance.ProposalsForDay(options,opening,state,day))
            {
                string region=signal.Values.S("region");
                if(signal.Sender!="region:"+region || signal.Recipient!=signal.Sender ||
                   !authority.Jurisdictions.TryGetValue(region,out var current) ||
                   current.Controller!=state.Jurisdictions[region].Controller ||
                   current.ControllerSince!=state.Jurisdictions[region].ControllerSince ||
                   !ControlledTitleAppearance.CanDispatchOnDay(options,opening,state,signal,day))continue;
                int due=checked(day+LocalHandoverDays);
                string id=Key("daily-title-appearance",Number(day),signal.Sender,signal.Values.S("observation_key"));
                if(state.SignalPools.ContainsKey(id))continue;
                var values=WorldSave.Copy(signal.Values);
                values.Numbers[DailyStatusSent]=day;
                values.Numbers[DailyStatusDue]=due;
                (updates??=new List<Observation>()).Add(new Observation{Id=id,Source=signal.Sender,
                    Recipient=signal.Recipient,Topic=signal.Topic,Status="pending",BatchId=DailyStatusCommit(day),
                    SourceMonth=BusinessMonthForDay(day),DueMonth=BusinessMonthForDay(due),Values=values});
            }
        }

        private void ProjectControlledTitle(WorldState draft,MonthInput court,IReadOnlyDictionary<string,Record> land)
        {
            if(!HasFiledTitleCommands || land==null || state.Month==0)return;
            var arrived=new SortedDictionary<string,Observation>(StringComparer.Ordinal);
            foreach(var kv in state.Known)
            {
                var note=kv.Value;
                if(!IsControlledTitleMail(note))continue;
                if(IsDailyTitleAppearance(note))
                {
                    if(!ControlledTitleAppearance.CanReadOnDay(options,opening,state,note,state.Day) ||
                       !ControlledTitleAppearance.CanReadOnDay(options,opening,draft,note,draft.Day))continue;
                }
                else if(!ArrivalStatusDelivered(state,note) || !MayReceiveControlledTitle(draft,note,court.Month) ||
                   note.Topic==ControlledTitleAppearance.Topic && note.ReceivedMonth!=state.Month)continue;
                arrived.Add(kv.Key,note);
            }
            if(arrived.Count==0)return;
            var prior=state.Batches[state.Month];
            court.PreviousFacts["world_cut"]=new List<Fact>{new Fact{Topic="world_cut",Basis=prior.Id,
                Text={["world_key"]=behaviourKey},Numbers={["day"]=prior.CutoffExclusive,["version"]=prior.Month}}};
            foreach(var kv in arrived)court.Known.Add(kv.Key,WorldSave.Copy(kv.Value));
            ControlledTitleReview.ProjectCourt(options,opening,court,land,
                (person,region,presence)=>ActiveTitleApplicant(draft,person,region,presence));
            ControlledTitleAppearance.ProjectCourt(options,opening,court,land,state);
        }
    }
}
