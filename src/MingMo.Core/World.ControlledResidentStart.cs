using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public sealed partial class World
    {
        public const string LiveResidentCoverageOption="live_resident_coverage";
        private const string ControlledPlayerSource="synthetic_controlled_player";
        private const string ControlledPlayerPerson="resident_player_start_person";
        private const string ControlledPlayerFlow="resident_player_start_flow";
        private const string ControlledPlayerOrigin="resident_player_start_origin";
        private const string ControlledPlayerGroup="resident_player_start_group";
        private const string ControlledPlayerDeaths="resident_player_start_deaths";
        private const string ControlledPlayerExits="resident_player_start_exits";
        private const string ControlledPlayerReleased="resident_player_start_released";
        private const string ControlledPlayerBinding="controlled_resident_player_bound";

        private Record ControlledResidentProfile =>
            options.Parameters.TryGetValue(LiveResidentCoverageOption,out var profile) && profile.N("enabled")==1?profile:null;

        private void ValidateControlledResidentStart(int syntheticSlots)
        {
            if(!options.Parameters.TryGetValue(LiveResidentCoverageOption,out var raw))return;
            if(raw==null || raw.N("enabled")<0 || raw.N("enabled")>1)
                throw new ArgumentException("Invalid controlled resident opening");
            var profile=ControlledResidentProfile;
            if(profile==null)return;
            string origin=profile.S("origin"), destination=profile.S("destination");
            if(!UsesDailyPhaseCheckpoint || syntheticSlots!=0 ||
               ((CompositionEnabled || QualificationTransportEnabled) && rules["environment"].Plan!=EnvironmentRules.Plan) ||
               origin==destination ||
               !opening.Regions.ContainsKey(origin) || !opening.Regions.ContainsKey(destination) ||
               profile.N("settled_month")<=0 || profile.N("settled_month")>int.MaxValue/30 ||
               string.IsNullOrWhiteSpace(profile.S("purpose")) || profile.S("scope")!="representation_proof_only")
                throw new ArgumentException("Controlled coverage requires an explicit representation-only scope, a single real arrival and a materialized checkpoint");
        }

        private void BindControlledResidentStart(WorldState draft,Batch batch,List<Fact> arrivals)
        {
            var profile=ControlledResidentProfile;
            if(profile==null || profile.N("settled_month")!=batch.Month)return;
            string region=profile.S("destination");
            var matches=arrivals.Where(a=>a.Subject==region && a.S("source_region")==profile.S("origin") &&
                draft.FlowPools[a.Refs.Single()].Purpose==profile.S("purpose")).ToArray();
            if(matches.Length!=1)return;
            var source=matches[0];
            var holder=draft.Accounts[region];
            var flow=source.Refs.Single();
            string group=SoloResidentParentGroup(draft.FlowPools[flow]);
            if(group==null)return;
            string person=Key("resident",flow);
            holder.Text.Add(ControlledPlayerPerson,person);
            holder.Text.Add(ControlledPlayerFlow,flow);
            holder.Text.Add(ControlledPlayerOrigin,source.Basis);
            if(group.Length>0)holder.Text.Add(ControlledPlayerGroup,group);
            // A later anonymous exit cannot identify who remains.
            holder.Numbers[ControlledPlayerDeaths]=holder.Deaths;
            holder.Numbers[ControlledPlayerExits]=holder.MigrationOut;
            var fact=new Fact { Topic=ControlledPlayerBinding,Subject=person,Basis=source.Basis };
            fact.Text["source"]=ControlledPlayerSource;
            fact.Text["region"]=region;
            fact.Text["name"]="unknown";
            fact.Text["scope"]="representation_proof_only";
            if(group.Length>0)fact.Text["parent_group"]=group;
            fact.Numbers["day"]=batch.CutoffExclusive;
            fact.Refs.Add(flow);
            batch.Facts.Add(ControlledPlayerBinding,new List<Fact>{fact});
        }

        private Record ControlledResidentAnchor()
        {
            var profile=ControlledResidentProfile;
            if(profile==null)return null;
            var region=profile.S("destination");
            var holding=state.Accounts[region];
            var person=holding.S(ControlledPlayerPerson);
            if(person.Length==0)return null;
            string flow=holding.S(ControlledPlayerFlow);
            var binding=state.Batches[(int)profile.N("settled_month")].Facts[ControlledPlayerBinding].Single();
            if(binding.Subject!=person || binding.Refs.Single()!=flow || binding.Basis!=holding.S(ControlledPlayerOrigin) ||
               !state.FlowPools.TryGetValue(flow,out var ticket) || ticket.Status!="settled" ||
               ticket.Destination!=region || SoloResidentParentGroup(ticket)!=holding.S(ControlledPlayerGroup) ||
               binding.S("parent_group")!=holding.S(ControlledPlayerGroup))
                throw new InvalidOperationException("The controlled resident lost its committed arrival binding");
            return new Record { Text={ ["source"]=ControlledPlayerSource, ["region"]=region,
                ["person"]=person, ["household"]="unknown", ["flow"]=flow,
                ["presence"]=binding.Basis, ["parent_group"]=holding.S(ControlledPlayerGroup) }, Numbers={ ["clear_obligations"]=1 } };
        }

        // Trusted local fixture only. This command supplies neither a personal
        // address nor the consent, authority or assets of any external party.
        public Fact ChangePlayerResidentCoverage(string operationId,int day,long expectedVersion,bool materialize)
        {
            var binding=ControlledResidentAnchor();
            if(binding==null)throw new InvalidOperationException("No controlled player seat has a unique committed arrival");
            return ApplyResidentCoverageChange(new ResidentCoverageChange { Person=binding.S("person"),
                PoolId=binding.S("flow"),Key=operationId,Day=day,ExpectedVersion=expectedVersion,Materialize=materialize });
        }

        public Fact ReadControlledResidentStart()
        {
            var profile=ControlledResidentProfile;
            if(profile==null || !state.Batches.TryGetValue((int)profile.N("settled_month"),out var batch) ||
                !batch.Facts.TryGetValue(ControlledPlayerBinding,out var bindings))return null;
            return WorldSave.Copy(bindings.Single());
        }

        private string SoloResidentParentGroup(FlowPool ticket)
        {
            if(ticket.People!=1)return null;
            if(!CompositionEnabled && !QualificationTransportEnabled)return "";
            if(ticket.PeopleGroups.Count!=1)return null;
            var group=ticket.PeopleGroups.Single();
            return group.Value==1 && ResidentCensusNames.Contains(group.Key)?group.Key:null;
        }

        private void VerifyControlledResidentAction(Account account,ResidentCoverageChange change)
        {
            if(account.N(ControlledPlayerReleased)>0)
                throw new InvalidOperationException("The controlled arrival may be separated only once");
            if(change.Materialize && (account.Deaths!=account.N(ControlledPlayerDeaths) ||
                account.MigrationOut!=account.N(ControlledPlayerExits)))
                throw new InvalidOperationException("Later anonymous departures or deaths leave this arrival's presence unknown");
            if(!change.Materialize && state.SignalPools.Values.Any(o=>
                (o.Status=="pending" || o.Status=="received") &&
                o.Values.N("valid_through_day",int.MaxValue)>=state.Day &&
                (o.Source=="person:"+change.Person || o.Recipient=="person:"+change.Person ||
                 o.Values.Refs.Contains(change.Person))))
                throw new InvalidOperationException("A live external reference prevents release of this resident coverage");
        }
    }
}
