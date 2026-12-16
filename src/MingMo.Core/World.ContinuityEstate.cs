using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core.People.LocalContact;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private const string EstateOption="v5/estate/", EstateLine="estate/", EstateNotice="estate_notice";
        private const string FrozenDay="estate_frozen_day", NamedLoss="death_by_registered_vital_slot";
        private readonly SortedDictionary<string,Record> estateBindings=new SortedDictionary<string,Record>(StringComparer.Ordinal);

        // An explicit allocation of ONE existing ordinary-adult loss to ONE
        // already represented resident. It cannot generate a loss, establish
        // an ordinary resident as owner, or create another account or heir.
        private void OpenEstates()
        {
            if(options.Parameters.TryGetValue("land",out var policy) &&
               policy.N(LandTenure.SyntheticRegionalDeathInheritance)!=0)
                throw new ArgumentException("V5 inheritance requires a named death. A regional threshold is not evidence.");
            foreach(var entry in options.Parameters.Where(p=>p.Key.StartsWith(EstateOption,StringComparison.Ordinal)))
            {
                string id=entry.Key.Substring(EstateOption.Length);
                var b=entry.Value;
                string events=Continuity.VitalClock.Event+id+"/";
                if(b==null || b.Text.Count!=6 || b.Numbers.Count!=3 || b.Refs.Count!=0 ||
                   b.S("source")!="synthetic_named_vital_slot" || !opening.Regions.ContainsKey(id) ||
                   !b.S("event").StartsWith(events,StringComparison.Ordinal) ||
                   !int.TryParse(b.S("event").Substring(events.Length),out int date) || date<=1 ||
                   b.S("event")!=events+Number(date) || b.N("ordinary_ordinal")<1 || b.N("through_day")<1 ||
                   b.S("scope")!="title_only" && b.S("scope")!="title_and_collected_silver" ||
                   !options.Parameters.TryGetValue(SyntheticResidentCoveragePrefix+b.S("principal"),out var anchor) ||
                   anchor.S("region")!=id || anchor.N("slot")!=b.N("slot",-1) || anchor.S("obligation")=="" ||
                   !options.Parameters.TryGetValue(b.S("deed"),out var d) || d==null ||
                   d.S("principal")!=b.S("principal") || d.S("presence")!=anchor.S("presence") ||
                   d.S("holder")!="private:"+id+":land_title" || d.S("region")!=id ||
                   b.S("recipient")!="private:"+id+":land_heir" ||
                   !opening.PrivateHolders.TryGetValue(b.S("recipient"),out var h) || h.Region!=id || h.Role!="land_heir" ||
                   !state.Domains.ContainsKey("land"))
                    throw new ArgumentException("Invalid estate fixture or missing existing register: "+entry.Key);
                estateBindings.Add(id,b);
            }
            OpenBequests();
        }

        internal static bool FrozenEstate(Account a) => a.N(FrozenDay)>0;

        // Called at physical loss, before coverage is retired and before
        // monthly proposals. Missing or competing title proof remains unresolved.
        private bool FreezeEstate(Account residents,string person,Record vital,int day)
        {
            string id=residents.Id;
            var b=EstateRegistration(id,person);
            if(b==null || b.S("event")!=Continuity.VitalClock.Event+id+"/"+Number(day) ||
               vital.N("ordinary_deaths")<b.N("ordinary_ordinal") || vital.N("day")!=day ||
               residents.N(ActiveResident+person)<1 || residents.N(ActiveResident+person)>=day)return false;
            var d=options.Parameters[b.S("deed")];
            var parcel=state.Domains["land"].Rows["parcel/"+id+"/holding"];
            var projection=new Record{Text=parcel.Text,Numbers={["case_land_units"]=parcel.N("land_units"),
                ["right_version"]=parcel.N("right_version")}};
            if(d.N("share")!=parcel.N("land_units") || !PreviousTitleApplied(id,parcel,b,day) ||
               !ControlledTitleReview.Eligible(options,opening,b.S("deed"),d,projection,BusinessMonthForDay(day),
                   (p,r,presence)=>p==person && r==id && CoverageAnchor(person).S("presence")==presence))return false;
            state.Accounts[d.S("holder")].Numbers.Add(FrozenDay,day);
            return true;
        }

        private static string EstateOwner(string region) => "private:"+region+":land_title";
        private static string EstateId(string region) => EstateLine+EstateOwner(region);

        private static Observation EstateMail(WorldState w,string region,string topic,string group,int day)
        {
            string address="region:"+region;
            return w.Known.TryGetValue(Key(address,topic,address,group),out var note) && note.Topic==topic &&
                note.Source==address && note.Recipient==address && note.Status=="received" &&
                note.Values.N("post_readable_day")>0 && note.Values.N("post_readable_day")<=day &&
                note.Values.S("observation_key")==group && PostCurrent(note,day) ? note : null;
        }

        // Only the minimal local certificate leaves the private census. No
        // household, personal identity, health history or former contacts.
        private void PublishEstates(WorldState draft,Batch batch)
        {
            foreach(var (rid,owner,id,b) in EstateCases())
            {
                string address="region:"+rid;
                long death=draft.Accounts[owner].N(FrozenDay);
                if(death==0)continue;
                if(death>batch.CutoffExclusive-30 && BequestHold(draft,rid,owner)=="")
                {
                    var fact=batch.Facts["resident_coverage_outcomes"].Single(f=>f.Subject==b.S("principal") &&
                        f.S("region")==rid && f.S("outcome")==NamedLoss && f.N("day")==death &&
                        f.N("ordinary_ordinal")==b.N("ordinary_ordinal") && f.N("slot",-1)==b.N("slot") &&
                        f.Refs.Contains(b.S("event")));
                    var d=options.Parameters[b.S("deed")];
                    var certificate=new Record{
                        Text={["region"]=rid,["case_id"]=id,["observation_key"]=id,["from"]=owner,
                            ["to"]=b.S("recipient"),["parcel_id"]=d.S("parcel_id"),["right_kind"]="title"},
                        Numbers={["death_day"]=death,["expected_version"]=d.N("right_version"),["area"]=d.N("share")},
                        Refs={WorldSave.Digest(fact.Basis,b.S("deed"),b.S("event"),b.N("ordinary_ordinal"))}};
                    AddSignal(draft,batch,new Signal{Topic=EstateNotice,Sender=address,Recipient=address,Values=certificate},true);
                }
                if(!draft.Domains["land"].Rows.TryGetValue("return/"+id,out var receipt) ||
                   receipt.N("executed_month")!=batch.Month)continue;
                AddSignal(draft,batch,new Signal{Topic="inheritance_execution_receipt",Sender=address,
                    Recipient=address,Values=WorldSave.Copy(receipt)},true);
                var copy=EnvironmentRules.CloneRecord(receipt);
                batch.Facts["land"].Add(new Fact{Topic=copy.S("result")=="applied"?"inheritance_executed":"inheritance_returned",
                    Subject=id,Basis=copy.Refs[0],Text=copy.Text,Numbers=copy.Numbers,Refs=copy.Refs});
            }
        }

        // The land registry and the hearing office each require their own
        // delivered document. Reuse the normal monthly mail cut at both desks.
        private void ProjectEstate(MonthInput input,string domain)
        {
            if(domain!="land" && domain!="public")return;
            foreach(var (rid,owner,id,_) in EstateCases())
            {
                if(BequestHold(state,rid,owner)!="")continue;
                var certificate=EstateMail(state,rid,EstateNotice,id,input.Day);
                if(certificate==null || certificate.ReceivedMonth>=input.Month ||
                    certificate.Values.N("death_day")!=state.Accounts[owner].N(FrozenDay))continue;
                if(domain=="land")input.Known[PostKey(certificate)]=WorldSave.Copy(certificate);
                if(domain=="public" && state.Domains["land"].Rows.TryGetValue("case/"+id,out var claim) &&
                    claim.S("status")=="pending" && claim.S("cause_basis")=="registered_estate" &&
                    claim.Refs.Contains(certificate.Id) && certificate.Values.Refs.All(claim.Refs.Contains) &&
                    new[]{"from","to","case_id","right_kind","parcel_id","region"}.All(k=>claim.S(k)==certificate.Values.S(k)) &&
                    new[]{"expected_version","area","death_day"}.All(k=>claim.N(k)==certificate.Values.N(k)))
                {
                    if(!input.PreviousFacts.TryGetValue("estate_registry",out var records))
                        input.PreviousFacts.Add("estate_registry",records=new List<Fact>());
                    var c=EnvironmentRules.CloneRecord(claim);
                    records.Add(new Fact{Topic="registered_estate",Subject=id,Basis=certificate.Id,
                        Text=c.Text,Numbers=c.Numbers,Refs=c.Refs});
                }
            }
        }

        internal static Record EstateClaim(MonthInput input,string region,Record parcel)
        {
            string address="region:"+region,id=EstateLine+parcel.S("title_owner");
            if(input.State.Rows.ContainsKey("case/"+id))return null;
            if(!input.Known.TryGetValue(Key(address,EstateNotice,address,id),out var o) ||
               o.Status!="received" || o.ReceivedMonth<=o.SourceMonth || o.ReceivedMonth>=input.Month ||
               o.Values.S("case_id")!=id || o.Values.S("parcel_id")!=parcel.S("parcel_id") ||
               o.Values.S("from")!=parcel.S("title_owner") || o.Values.N("expected_version")!=parcel.N("right_version") ||
               o.Values.N("area")!=parcel.N("land_units") || o.Values.N("area")<1 || o.Values.Refs.Count!=1)return null;
            var claim=EnvironmentRules.CloneRecord(o.Values);
            claim.Text["status"]="pending";
            claim.Text["cause_basis"]="registered_estate";
            claim.Numbers["as_of"]=input.Month;
            claim.Refs.Insert(0,o.Id);
            return claim;
        }

        internal static bool RegisteredEstatePetition(MonthInput input,string region,Observation notice)
        {
            if(notice.Status!="received" || notice.Source!="region:"+region || notice.Recipient!=notice.Source ||
               notice.ReceivedMonth<=notice.SourceMonth || notice.ReceivedMonth>=input.Month ||
               !input.PreviousFacts.TryGetValue("estate_registry",out var records))return false;
            var v=notice.Values;
            return records.Any(r=>r.Topic=="registered_estate" && r.Subject==EstateLine+v.S("from") &&
                v.S("case_id")==r.Subject && v.N("as_of")==notice.SourceMonth &&
                r.Text.All(t=>v.S(t.Key)==t.Value) && v.N("area")==r.N("area") &&
                v.N("expected_version")==r.N("expected_version") && v.N("death_day")==r.N("death_day") &&
                v.Refs.SequenceEqual(r.Refs));
        }

        // The existing land registrar remains the only writer of the title.
        // Its hearing, staff, warrant, controller, area and version guards are
        // unchanged. Only service of the actual order moves to a daily cut.
        private void ApplyEstateTitle(int day,WorldState closed,Action<MonthInput,DomainPlan,string,Record,bool> execute)
        {
            foreach(var (rid,owner,id,_) in EstateCases())
            {
                if(!FrozenEstate(state.Accounts[owner]) || BequestHold(state,rid,owner)!="")continue;
                var notice=EstateMail(closed,rid,"inheritance_warrant",id,day);
                if(notice==null)continue;
                var land=state.Domains["land"];
                if(land.Rows.ContainsKey("seen/"+notice.Id) || !land.Rows.TryGetValue("case/"+id,out var claim) ||
                   claim.S("status")!="pending" || claim.S("deferred_warrant")==notice.Id)continue;
                var petition=EstateMail(closed,rid,"inheritance_petition",id,day);
                if(petition==null || !notice.Values.Refs.Contains(petition.Id) ||
                   !closed.Domains["public"].Rows.TryGetValue("case/"+id,out var ruling) ||
                   ruling.S("petition_id")!=petition.Id || ruling.N("authorized_month")!=notice.SourceMonth ||
                   ruling.N("awarded")!=claim.N("area"))continue;
                var i=new MonthInput{Month=BusinessMonthForDay(day),Day=day,Jurisdictions=closed.Jurisdictions,Options=options};
                i.Known.Add(PostKey(notice),notice);
                i.Known.Add(PostKey(petition),petition);
                var plan=new DomainPlan{State=new DomainState{Rows=Table(land.Rows)}};
                string key="parcel/"+claim.S("parcel_id");
                var parcel=plan.State.Rows[key]=EnvironmentRules.CloneRecord(land.Rows[key]);
                plan.State.Rows["case/"+id]=EnvironmentRules.CloneRecord(claim);
                execute(i,plan,rid,parcel,true);
                if(plan.Signals.Count==0)continue;
                var result=plan.Signals.Single();
                if(result.Topic!="inheritance_execution_receipt" || result.Values.Refs.Single()!=notice.Id)
                    throw new InvalidOperationException("Wrong return from land registry");
                result.Values.Numbers["executed_day"]=day;
                plan.State.Rows["return/"+id]=result.Values;
                state.Domains["land"]=plan.State;
            }
        }

        private static bool ReceiptMatches(WorldState w,int day,string region,string owner,Record receipt,Record registration)
        {
            string id=EstateLine+owner;
            var ack=EstateMail(w,region,"inheritance_execution_receipt",id+"/execution",day);
            var order=EstateMail(w,region,"inheritance_warrant",id,day);
            var district=w.Jurisdictions[region];
            return ack!=null && order!=null && ack.Values.Refs.Contains(order.Id) && receipt.Refs.Contains(order.Id) &&
                ack.Values.S("case_id")==id && ack.Values.S("to")==receipt.S("to") &&
                ack.Values.S("from")==receipt.S("from") && ack.Values.S("parcel_id")==receipt.S("parcel_id") &&
                ack.Values.N("area")==registration.N("land_units") &&
                ack.Values.S("result")=="applied" && ack.Values.N("executed_day")==receipt.N("executed_day") &&
                order.Values.S("jurisdiction")==district.Controller && order.Values.N("decided_month")>=district.ControllerSince &&
                registration.S("title_owner")==receipt.S("to") && registration.N("right_version")==receipt.N("expected_version")+1 &&
                receipt.S("from")==owner && receipt.S("parcel_id")==registration.S("parcel_id");
        }

        private void CloseEstates(int day,WorldState closed,DomainState frame)
        {
            foreach(var (rid,owner,id,b) in EstateCases())
            {
                var a=state.Accounts[owner];
                long death=a.N(FrozenDay);
                if(death==0)continue;
                closed.Domains[DayFrame].Rows.TryGetValue(id,out var old);
                var r=old==null?new Record{Text={["region"]=rid,["holder"]=owner,["recipient"]=b.S("recipient"),
                    ["case_id"]=id,["state"]="frozen",["custody"]="sealed_account"},
                    Numbers={["death_day"]=death,["opening_silver"]=closed.Accounts[owner].Silver,
                        ["ordinary_ordinal"]=b.N("ordinary_ordinal")},
                    Refs={b.S("event"),b.S("deed"),state.Accounts[rid].S(ResidentIdentityBasis+b.S("principal"))}}:
                    EnvironmentRules.CloneRecord(old);
                frame.Rows.Add(id,r);
                string hold=BequestHold(state,rid,owner);
                if(householdClaims.TryGetValue(owner,out var claims))
                {
                    r.Numbers["claims"]=claims.Length;
                    if(owner!=EstateOwner(rid))r.Text["predecessor_case"]=EstateId(rid);
                }
                long openingCash=closed.Accounts[owner].Silver;
                long inflow=0;
                foreach(var p in WithPrefix(frame,FreightLine).Where(p=>p.Value.N("arrived_day")==day &&
                    p.Value.S("destination")==owner))
                {
                    var f=state.FlowPools[p.Value.Refs[0]];
                    if(f.Status!="settled" || !IsContractPayment(f.Kind))
                        throw new InvalidOperationException("Unsupported estate receipt");
                    inflow=checked(inflow+f.Silver);
                    Add(r,f.Kind=="rent"?"rent_received":"credit_received",f.Silver);
                    r.Refs.Add(f.Id);
                }
                if(checked(openingCash+inflow)!=a.Silver)throw new InvalidOperationException("Frozen estate cash moved without a receipt");
                r.Numbers["received_today"]=inflow;
                r.Numbers["released_today"]=0;
                r.Numbers["rent_due"]=state.RentClaims.Values.Where(c=>c.Payee==owner).Sum(c=>c.Assessed-c.Paid);
                r.Numbers["loan_due"]=state.Credits.Values.Where(c=>c.Lender==owner).Sum(c=>c.Principal-c.Repaid);
                r.Numbers["advance_in_transit"]=state.FlowPools.Values.Where(f=>f.Kind=="loan" &&
                    f.Origin==owner && f.Status=="in_transit").Sum(f=>f.Silver);
                r.Numbers["rent_in_transit"]=state.RentClaims.Values.Where(c=>c.Payee==owner).Sum(c=>c.InPayment);
                r.Numbers["credit_in_transit"]=state.Credits.Values.Where(c=>c.Lender==owner).Sum(c=>c.InRepayment);
                r.Numbers["payable"]=state.RentClaims.Values.Where(c=>c.Payer==owner).Sum(c=>c.Assessed-c.Paid)+
                    state.Credits.Values.Where(c=>c.Borrower==owner).Sum(c=>c.Principal-c.Repaid);

                var notice=EstateMail(closed,rid,EstateNotice,id,day);
                if(notice!=null)
                {
                    r.Text["notice"]=notice.Id;
                    r.Numbers["readable_day"]=notice.Values.N("post_readable_day");
                    r.Text["custody"]="receive_only";
                    r.Text["state"]="await_filing";
                }
                var registry=state.Domains["land"];
                if(registry.Rows.TryGetValue("case/"+id,out var claim))r.Text["state"]="await_warrant";
                if(registry.Rows.TryGetValue("return/"+id,out var result))
                {
                    r.Text["warrant"]=result.Refs.Single();
                    if(result.S("result")!="applied")r.Text["state"]=result.S("reason");
                    else
                    {
                        var parcel=registry.Rows["parcel/"+claim.S("parcel_id")];
                        r.Numbers["title_day"]=result.N("executed_day");
                        r.Text["state"]="await_return";
                        bool current=day<=b.N("through_day") && b.S("scope")=="title_and_collected_silver" &&
                            b.S("recipient")==result.S("to") && r.N("payable")==0;
                        if(!current)r.Text["state"]="restricted";
                        else if(hold=="" && ReceiptMatches(closed,day,rid,owner,result,parcel) &&
                            state.Jurisdictions[rid].Controller==closed.Jurisdictions[rid].Controller &&
                            state.Jurisdictions[rid].ControllerSince==closed.Jurisdictions[rid].ControllerSince)
                        {
                            var ack=EstateMail(closed,rid,"inheritance_execution_receipt",id+"/execution",day);
                            r.Text["return"]=ack.Id;
                            r.Text["state"]="administered";
                            long transfer=old.N("scheduled");
                            if(transfer>0 && old.S("return")==ack.Id && old.N("scheduled_day")==day-1L)
                            {
                                if(transfer>openingCash)throw new InvalidOperationException("Estate payment exceeds prior custody");
                                var recipient=state.Accounts[b.S("recipient")];
                                a.Silver-=transfer;
                                recipient.Silver=checked(recipient.Silver+transfer);
                                r.Numbers["released_today"]=transfer;
                                Add(r,"released",transfer);
                                r.Numbers["last_released_day"]=day;
                            }
                            // One local handover interval after authorization.
                            // A receipt posted today is not part of today's offer.
                            long ready=openingCash-r.N("released_today");
                            if(ready>0)
                            {
                                r.Text["state"]="handover";
                                r.Numbers["scheduled_day"]=day;
                                r.Numbers["scheduled"]=ready;
                            }
                        }
                    }
                }
                if(hold!="")r.Text["state"]=hold;
                if(r.S("state")!="handover")r.Numbers["scheduled"]=0;
                r.Numbers["held"]=a.Silver;
                if(day%30==0)
                {
                    var batch=state.Batches[state.Month];
                    if(!batch.Facts.TryGetValue("estate",out var records))
                        batch.Facts.Add("estate",records=new List<Fact>());
                    var snapshot=EnvironmentRules.CloneRecord(r);
                    records.Add(new Fact{Topic="estate_custody",Subject=owner,Basis=id,
                        Numbers=snapshot.Numbers,Text=snapshot.Text,Refs=snapshot.Refs});
                }
            }
        }

        private void ReadEstates(DomainState view)
        {
            foreach(var (_,_,key,_) in EstateCases())
            {
                if(!LatestClose.Domains[DayFrame].Rows.TryGetValue(key,out var record))continue;
                var r=EnvironmentRules.CloneRecord(record);
                r.Numbers["frozen_at"]=CloseAt(r.N("death_day"));
                if(r.N("scheduled")>0)r.Numbers["remaining"]=Math.Max(0,CloseAt(r.N("scheduled_day")+1)-ElapsedSeconds);
                view.Rows.Add(key,r);
            }
        }

        private void ValidateEstates(DomainState frame)
        {
            foreach(var (rid,owner,id,b) in EstateCases())
            {
                string person=b.S("principal");
                var account=state.Accounts[owner];
                bool exists=frame.Rows.TryGetValue(id,out var row);
                if(!exists && !FrozenEstate(account))continue;
                if(!exists || row.S("holder")!=owner || row.S("recipient")!=b.S("recipient") ||
                   row.N("death_day")!=account.N(FrozenDay) || row.N("death_day")<1 || row.N("death_day")>state.Day ||
                   state.Accounts[rid].S(ResidentIdentityOutcome+person)!=NamedLoss ||
                   row.N("held")!=account.Silver || row.N("scheduled")<0 || row.N("scheduled")>account.Silver ||
                   row.N("released")<0 || row.N("released")>0 && row.N("title_day")<=0 ||
                   checked(row.N("opening_silver")+row.N("rent_received")+row.N("credit_received"))!=
                       checked(row.N("held")+row.N("released")))
                    throw new InvalidDataException("Invalid registered estate custody");
            }
        }
    }
}
