using System;
using System.Collections.Generic;
using System.Linq;
using MingMo.Core.People.Nature;

namespace MingMo.Core
{
    public static partial class Economy
    {
        private sealed partial class Market
        {
            private bool BuildingNetwork => input.Options.Parameters.TryGetValue("building_assets", out var policy) &&
                policy.N("enabled") == 1 && input.Assets.Count > 0;

            // Inventory beyond usable storage belongs to its holder. The warehouse limits
            // offers and new bulk intake for this period; it never deletes or transfers grain.
            private void ApplyGranary(string id, Local place, long incomingPeople, long committedIncomingGrain)
            {
                if (!BuildingNetwork || !input.Assets.TryGetValue(id + "/granary", out var store)) return;
                var a = input.Accounts[id];
                long accessible = Math.Min(a.Grain, store.UsableCapacity);
                long localReserve = checked(a.Need * input.Opening.Regions[id].SaleReserveMonths + incomingPeople * place.Ration);
                place.Sale = Math.Min(place.Sale, Math.Max(0, accessible - localReserve));
                long intake = Math.Max(0, store.UsableCapacity - a.Grain - committedIncomingGrain);
                place.NeedToBuy = Math.Min(place.NeedToBuy, intake);
            }

            private long ReviewShelter(string id, Local place, Record ledger, Record priorMovement, Observation service,
                                      ref long servicePlaces, long incomingPeople)
            {
                if (!BuildingNetwork || !input.Assets.TryGetValue(id + "/housing", out var houses)) return long.MaxValue;
                var a = input.Accounts[id];
                var board = result.State.Row("shelter/" + id);
                if (!input.State.Rows.TryGetValue("shelter/" + id, out var old)) old = new Record();
                long occupied = Math.Min(a.People, houses.UsableCapacity);
                long shortage = a.People - occupied;
                long lostPlaces = Math.Max(0, checked((houses.Opening + houses.NewCompleted) * houses.CapacityPerUnit) - houses.UsableCapacity);
                long displaced = Math.Min(shortage, lostPlaces);
                long first = displaced == 0 ? 0 : old.N("episode_start") > 0 ? old.N("episode_start") : input.Month;
                long accessible = a.Grain;
                if (input.Assets.TryGetValue(id + "/granary", out var store))
                {
                    board.Numbers["granary_capacity"] = store.UsableCapacity;
                    accessible = Math.Min(a.Grain, store.UsableCapacity);
                }
                // Sharing crowded occupied homes lasts at most two months per loss episode.
                // It is conditional on an intact host household, food and local working adults.
                long kin = first > 0 && input.Month-first < 2 && accessible >= Math.Max(1, a.Need) ?
                    Math.Min(displaced, Math.Min(occupied / 16, a.AbleWorkers)) : 0;
                long lodge = 0;
                if (ShelterOutcomes)
                {
                    long eligible = Math.Min(displaced - kin, accessible / place.Ration);
                    lodge = AllocateShelter(id, board, old, service, eligible, ref servicePlaces);
                }
                else if (service != null)
                {
                    bool same = priorMovement.S("service") == service.Id;
                    long consumed = same ? priorMovement.N("local_shelter_places_used") : 0;
                    long stillHosted = same ? priorMovement.N("current_service_lodgers") : 0;
                    long desired = Math.Min(displaced - kin, accessible / place.Ration);
                    long continuing = Math.Min(stillHosted, desired);
                    servicePlaces = Math.Max(0,servicePlaces - consumed);
                    long fresh = Math.Min(servicePlaces, desired - continuing);
                    lodge = continuing + fresh;
                    ledger.Numbers["local_shelter_places_used"] = consumed + fresh;
                    ledger.Numbers["current_service_lodgers"] = lodge;
                    servicePlaces -= fresh;
                    if (lodge > 0) board.Refs.Add(service.Id);
                }
                long room = Math.Max(0, houses.UsableCapacity - a.People - incomingPeople);
                board.Numbers["as_of"] = input.Month;
                board.Numbers["people"] = a.People;
                board.Numbers["ordinary_housed"] = occupied;
                board.Numbers["capacity_shortfall"] = shortage;
                board.Numbers["other_shortfall"] = shortage - displaced;
                board.Numbers["housing_capacity"] = houses.UsableCapacity;
                board.Numbers["housing_places_lost"] = lostPlaces;
                board.Numbers["displaced"] = displaced;
                board.Numbers["episode_start"] = first;
                board.Numbers["kin_hosted"] = kin;
                board.Numbers["service_hosted"] = lodge;
                board.Numbers["unsheltered"] = displaced - kin - lodge;
                board.Numbers["housing_room"] = room;
                board.Numbers["already_inbound"] = incomingPeople;
                board.Numbers["grain_held"] = a.Grain;
                board.Numbers["grain_accessible"] = accessible;
                board.Numbers["cumulative_migration_out"] = a.MigrationOut;
                board.Numbers["cumulative_deaths"] = a.Deaths;
                TrackHostedOrigins(id, board, old);
                return room;
            }

            private const int HostedExitCutoffs = 4;

            private static string HostedExitKey(int month) =>
                "hosted_exit/"+month.ToString(System.Globalization.CultureInfo.InvariantCulture)+"/";

            private static long ReduceHostedBound(Dictionary<string,long> cohorts,string home,long possibleLoss)
            {
                if(!cohorts.TryGetValue(home,out long existing))return 0;
                long absorbed=Math.Min(existing,possibleLoss);
                cohorts[home]=existing-absorbed;
                return absorbed;
            }

            // At the economy read, current natural deaths are posted. The
            // previous clearing posted outward traffic before inward settlement.
            // A late arrival report makes the settled group available as evidence,
            // with any intervening unabsorbed exits charged to that source once.
            private void TrackHostedOrigins(string here, Record board, Record old)
            {
                const string prefix="from/";
                var cohort=old.Numbers.Where(k=>k.Key.StartsWith(prefix,StringComparison.Ordinal)&&k.Value>0)
                    .ToDictionary(k=>k.Key.Substring(prefix.Length),k=>k.Value,IdOrder);
                foreach(var seen in old.Numbers.Where(k=>k.Key.StartsWith("arrivals_seen/",StringComparison.Ordinal)))
                    board.Numbers[seen.Key]=seen.Value;

                int firstCutoff=Math.Max(1,input.Month-HostedExitCutoffs+1);
                for(int month=firstCutoff;month<input.Month;month++)
                {
                    string key=HostedExitKey(month);
                    foreach(var field in old.Numbers.Where(k=>k.Key.StartsWith(key,StringComparison.Ordinal)))
                        board.Numbers[field.Key]=field.Value;
                }

                var account=input.Accounts[here];
                long departures=Math.Max(0,account.MigrationOut-old.N("cumulative_migration_out",account.MigrationOut));
                long deaths=Math.Max(0,account.Deaths-old.N("cumulative_deaths",account.Deaths));
                var homeward=input.Pools.Where(p=>p.Kind=="migration" && p.Origin==here &&
                    p.Status=="in_transit" && p.StartMonth==input.Month-1 && p.Purpose=="housing_return")
                    .GroupBy(p=>p.Destination,IdOrder).ToDictionary(g=>g.Key,g=>g.Sum(p=>p.People),IdOrder);
                long labelled=homeward.Values.Sum();
                if(labelled>departures){homeward.Clear();labelled=0;}

                void ApplyExits(int month,long anonymous,Dictionary<string,long> named)
                {
                    string key=HostedExitKey(month);
                    board.Numbers[key+"anonymous"]=checked(board.N(key+"anonymous")+anonymous);
                    if(named!=null)
                        foreach(var exit in named)
                            board.Numbers[key+"named/"+exit.Key]=exit.Value;
                    foreach(string home in cohort.Keys.ToArray())
                    {
                        long direct=named!=null && named.TryGetValue(home,out var returned)?returned:0;
                        string used=key+"absorbed/"+home;
                        board.Numbers[used]=checked(board.N(used)+ReduceHostedBound(cohort,home,checked(direct+anonymous)));
                    }
                }

                if(old.N("as_of")==input.Month-1 && input.Month>1)
                {
                    ApplyExits(input.Month-1,departures-labelled,homeward);
                    ApplyExits(input.Month,deaths,null);
                }
                var received=input.Observations("region:"+here,"migration_arrived")
                    .OrderBy(o=>o.SourceMonth).ThenBy(o=>o.ReceivedMonth).ThenBy(o=>o.Id,IdOrder);
                foreach(var o in received)
                {
                    string home=o.Values.S("origin"), last="arrivals_seen/"+home;
                    string seen=HostedExitKey(o.SourceMonth+1)+"arrival/"+home;
                    long landed=o.Values.N("people_by_purpose/housing_displacement",
                        o.Values.S("purpose")=="housing_displacement"?o.Values.N("people"):0);
                    if(o.Status!="received" || o.SourceMonth<=0 || o.ReceivedMonth<=o.SourceMonth ||
                        o.ReceivedMonth>=input.Month || o.Source!="region:"+home || here==home ||
                        !input.Opening.Regions.ContainsKey(home) || o.Values.S("destination")!=here ||
                        o.Values.N("as_of",-1)!=o.SourceMonth || o.Values.Refs.Count==0 ||
                        board.N(seen)>0 || landed<=0 || landed>o.Values.N("people"))
                        continue;
                    if(o.SourceMonth+1<firstCutoff)
                    {
                        if(o.SourceMonth>board.N(last))
                        {
                            board.Refs.Add(o.Id);
                            board.Numbers[last]=o.SourceMonth;
                            board.Numbers["unanchored_displaced_arrival_people"]=checked(board.N("unanchored_displaced_arrival_people")+landed);
                        }
                        continue;
                    }
                    board.Refs.Add(o.Id);
                    board.Numbers[last]=Math.Max(board.N(last),o.SourceMonth);
                    board.Numbers[seen]=landed;
                    for(int month=o.SourceMonth+1;month<=input.Month;month++)
                        if(!board.Numbers.ContainsKey(HostedExitKey(month)+"anonymous"))
                        {
                            board.Numbers["unanchored_displaced_arrival_people"]=checked(board.N("unanchored_displaced_arrival_people")+landed);
                            landed=0;
                            break;
                        }

                    // One unidentified exit can invalidate the guarantee of each
                    // distinct source, but cannot be charged twice to one source.
                    long surviving=landed;
                    for(int month=o.SourceMonth+1;month<=input.Month && surviving>0;month++)
                    {
                        string key=HostedExitKey(month), used=key+"absorbed/"+home;
                        long remaining=checked(board.N(key+"anonymous")+board.N(key+"named/"+home)-board.N(used));
                        long loss=Math.Min(surviving,Math.Max(0,remaining));
                        board.Numbers[used]=checked(board.N(used)+loss);
                        surviving-=loss;
                    }
                    if(surviving>0)
                        cohort[home]=checked((cohort.TryGetValue(home,out var held)?held:0)+surviving);
                }

                long excess=Math.Max(0,cohort.Values.Sum()-account.People);
                foreach(var source in cohort)
                {
                    long bound=Math.Max(0,source.Value-excess);
                    if(bound>0)board.Numbers[prefix+source.Key]=bound;
                }
            }

            private void DescribeBuildingRoom(string id, Record report)
            {
                if (!BuildingNetwork || !result.State.Rows.TryGetValue("shelter/"+id, out var board)) return;
                foreach (string key in new[]{"housing_capacity","housing_room","housing_places_lost","displaced",
                                             "unsheltered","kin_hosted","service_hosted","granary_capacity"})
                    if (board.Numbers.TryGetValue(key,out long value)) report.Numbers[key] = value;
                // The local office and its fiscal authority receive the placement evidence.
                // A public market offer contains only the aggregate shelter and food terms.
                if (ShelterOutcomes && report.Text.ContainsKey("collector"))
                {
                    foreach (string key in new[]{"service_admitted","service_continued","service_released","local_shelter_places_used"})
                        if (board.Numbers.TryGetValue(key,out var amount)) report.Numbers[key]=amount;
                    if (board.Text.TryGetValue("service_receipt",out var receipt)) report.Text["service_receipt"]=receipt;
                    foreach (var proof in board.Refs.Where(id=>board.Numbers.ContainsKey("service_places_used/"+id)))
                    {
                        report.Refs.Add(proof);
                        report.Numbers["service_places_used/"+proof]=board.N("service_places_used/"+proof);
                        report.Numbers["service_occupants/"+proof]=board.N("service_occupants/"+proof);
                    }
                }
            }

            private sealed class MovementRequest
            {
                public string Source, Purpose;
                public Bid Choice;
            }

            private void PlanBuildingMovements()
            {
                var petitions = new SortedDictionary<string,List<MovementRequest>>(IdOrder);
                bool migrationEnabled = Enabled("migration_enabled");
                bool voluntary = migrationEnabled && VoluntaryHousing;
                bool groupChoice = migrationEnabled && input.Options.Parameters.TryGetValue(ResidentMobilityRules.Policy,out var policy)
                    && policy.N("enabled")==1;
                foreach (string source in input.Opening.Regions.Keys)
                {
                    if (!result.State.Rows.TryGetValue("shelter/"+source,out var board)) board = new Record();
                    var local = locals[source];
                    var a = input.Accounts[source];
                    long budget = Math.Min(a.People,Math.Max(1,a.People/10));
                    long exposed = board.N("unsheltered");
                    // Physical limits constrain submitted petitions. The same residents
                    // can still want to leave, find no offer or wait for promised food.
                    long permits = Continuity.CompoundExperiment.Places(input, result, source, budget, exposed);
                    var offers = Offers(source).Where(o=>o.Status=="received" && o.ReceivedMonth<input.Month).ToList();
                    var refusals = Received(source,"migration_host_response",3);
                    if (voluntary)
                        refusals = refusals.Where(p => HousingReply(source, p.Value)).ToDictionary(p => p.Key, p => p.Value, IdOrder);
                    var withdrawn = voluntary ? new List<Observation>() : null;
                    var choices = new Dictionary<string,Bid>(IdOrder);
                    foreach (var offer in offers)
                    {
                        if (voluntary && !HousingMail(offer)) continue;
                        string host = offer.Values.S("region");
                        long headroom = Math.Min(offer.Values.N("host_places"),offer.Values.N("housing_room",offer.Values.N("host_places")));
                        if (headroom <= 0) continue;
                        var path = roads.Find(source,host);
                        if (path == null) continue;
                        if (refusals.TryGetValue("region:"+host,out var refusal) && Enabled("migration_feedback_enabled") &&
                            refusal.Values.S("origin")==source && refusal.Values.S("destination")==host &&
                            refusal.Values.N("declined")>0 && offer.SourceMonth<=refusal.SourceMonth+1 &&
                            headroom<=refusal.Values.N("requested"))
                        {
                            withdrawn?.Add(refusal);
                            continue;
                        }
                        long routePlaces = Roads.Available(input,path);
                        choices[host] = new Bid{Partner=host,Amount=Math.Min(headroom,routePlaces),Path=path,Offer=offer};
                    }
                    if (!migrationEnabled) choices.Clear();
                    var returns = choices.Where(p=>board.N("from/"+p.Key)>0 &&
                                  p.Value.Offer.Values.N("unsheltered",long.MaxValue) == 0 && p.Value.Offer.Values.N("housing_room") > 0)
                        .ToDictionary(p=>p.Key,p=>Math.Min(p.Value.Amount,board.N("from/"+p.Key)),IdOrder);
                    // Only the surviving lower bound from an actual landed cohort
                    // can contemplate return. Do not infer that these are the same
                    // people as today's unsheltered residents.
                    var homeChoices = voluntary ? new Dictionary<string, Fact>(IdOrder) : null;
                    if (voluntary)
                        foreach (string home in returns.Keys.ToArray())
                        {
                            var decision = ChooseShelter(source, board, board.N("from/" + home), choices, refusals, withdrawn, home);
                            if (decision.S("choice") == "wait") returns.Remove(home);
                            else homeChoices.Add(home, decision);
                        }
                    long returning = Petition(source,"housing_return",permits,returns,choices,petitions,homeChoices);
                    budget -= returning;
                    permits -= returning;
                    long ordinary = Math.Min(a.MigrationPressure, Math.Min(budget,a.People));
                    long pressure = Math.Min(budget, Math.Max(exposed,ordinary));
                    long fromHousing = Math.Min(exposed,pressure);
                    long ordinaryPressure = pressure-fromHousing;
                    var mobility = groupChoice && ordinaryPressure>0
                        ? ResidentMobilityRules.ReadLocal(input,source,ordinaryPressure,local.InboundGrain,local.Ration)
                        : null;
                    long expectedFood = mobility?.WaitForFood ?? Math.Min(ordinaryPressure,local.InboundGrain/local.Ration);
                    WaitForPlacement(source,expectedFood,"expecting_purchased_food");
                    long seek = mobility?.Seek ?? ordinaryPressure-expectedFood;
                    var displacement = voluntary && fromHousing > 0
                        ? ChooseShelter(source, board, fromHousing, choices, refusals, withdrawn) : null;
                    var slots = displacement == null ? choices.ToDictionary(p=>p.Key,p=>p.Value.Amount,IdOrder)
                        : new Dictionary<string,long>(IdOrder);
                    long preferred = fromHousing;
                    if (displacement != null)
                    {
                        string target = displacement.S("target");
                        if (displacement.S("choice") == "seek_host") slots[target] = choices[target].Amount;
                        preferred = Math.Min(fromHousing, slots.Values.Sum());
                    }
                    long possible=0;
                    if (permits<preferred+seek)
                        foreach (var choice in choices.Values)
                            possible+=Math.Min(preferred+seek-possible,Math.Max(0,choice.Amount));
                    long pending = Petition(source,"housing_displacement",Math.Min(fromHousing,permits),slots,choices,petitions);
                    if (displacement != null) displacement.Numbers["proposed"] = pending;
                    slots = choices.ToDictionary(p=>p.Key,p=>p.Value.Amount,IdOrder);
                    long usual = Petition(source,"hosted_migration",Math.Min(seek,permits-pending),slots,choices,petitions);
                    long blocked = Math.Max(0,possible-pending-usual);
                    if (mobility!=null)
                    {
                        var evidence=mobility.Evidence;
                        evidence.Numbers["reachable_host_offers"]=slots.Count(p=>p.Value>0);
                        evidence.Numbers["proposed"]=usual;
                        evidence.Text["choice"]=seek>0 ? (usual>0?"seek_host":
                            permits==0 && possible>preferred?"wait_for_departure":"wait_for_credible_host")
                            : mobility.Remain>0?"retain_local":"wait_for_food";
                        foreach(var offer in slots.Where(p=>choices[p.Key].Amount<p.Value))
                            evidence.Refs.Add(choices[offer.Key].Offer.Id);
                        result.Facts.Add(evidence);
                    }
                    board.Numbers["return_requested"] = returning;
                    board.Numbers["housing_requested"] = pending;
                    // At this cutoff everyone in the unsheltered count is physically still present.
                    // A request, including one that the host can admit, is not a departure.
                    board.Numbers["housing_waiting"] = exposed;
                    board.Numbers["housing_without_application"] = exposed-pending;
                    board.Numbers["last_received_refusals"] = refusals.Values.Where(r=>r.Status=="received" &&
                        r.ReceivedMonth==input.Month-1 && r.Values.S("origin")==source).Sum(r=>r.Values.N("declined"));
                    board.Numbers["housing_without_reachable_offer"] = choices.Count==0 ? exposed : 0;
                    // Attribute only requests with known capacity to the gate.
                    // The remaining unmet needs already lacked an available host.
                    if (blocked>0) WaitForPlacement(source,blocked,"departure_limit");
                    long unplaced=fromHousing-pending+seek-usual-blocked;
                    if (displacement?.S("choice") == "wait" && displacement.N("alternatives") > 0)
                    {
                        WaitForPlacement(source, fromHousing, "wait_for_safer_offer", displacement.S("intent"));
                        unplaced -= fromHousing;
                    }
                    if (unplaced>0) WaitForPlacement(source,unplaced,
                        choices.Count==0?"no_reported_open_host":"offered_places_limited");
                }
                foreach (var host in petitions) AdmitAtHost(host.Key,host.Value);
                foreach (var rid in input.Opening.Regions.Keys)
                {
                    if (!result.State.Rows.TryGetValue("shelter/"+rid,out var board)) continue;
                    var fact = new Fact{Topic="regional_shelter_balance",Subject=rid,Basis="housing/"+rid+"/"+input.Month.ToString(System.Globalization.CultureInfo.InvariantCulture)};
                    foreach (var p in board.Numbers.Where(x=>!x.Key.StartsWith("from/",StringComparison.Ordinal) &&
                                                            !x.Key.StartsWith("arrivals_seen/",StringComparison.Ordinal) &&
                                                            !x.Key.StartsWith("hosted_exit/",StringComparison.Ordinal)))
                        fact.Numbers[p.Key]=p.Value;
                    if (board.Text.TryGetValue("service_receipt",out var receipt)) fact.Text["service_receipt"]=receipt;
                    fact.Refs.AddRange(board.Refs);
                    result.Facts.Add(fact);
                }
            }

            private long Petition(string source,string purpose,long limit,Dictionary<string,long> capacity,
                                  Dictionary<string,Bid> choices,SortedDictionary<string,List<MovementRequest>> petitions,
                                  Dictionary<string, Fact> homeChoices = null)
            {
                if (limit<=0) return 0;
                long proposed=0;
                foreach (var part in Apportion(capacity,limit,rotation).Where(p=>p.Value>0))
                {
                    var offer=choices[part.Key];
                    var bid=new Bid{Amount=part.Value,Partner=part.Key,Path=offer.Path,Offer=offer.Offer};
                    if (!petitions.TryGetValue(part.Key,out var list)) petitions[part.Key]=list=new List<MovementRequest>();
                    list.Add(new MovementRequest{Source=source,Purpose=purpose,Choice=bid});
                    if (homeChoices != null) homeChoices[part.Key].Numbers["proposed"] = part.Value;
                    offer.Amount-=part.Value;
                    proposed+=part.Value;
                }
                return proposed;
            }

            private void AdmitAtHost(string host, List<MovementRequest> petitions)
            {
                var place=locals[host];
                // One decision across all places of origin and migration purposes.
                var requests=petitions.ToDictionary(p=>p.Source+"/"+p.Purpose,p=>p.Choice.Amount,IdOrder);
                var admitted=Apportion(requests,place.Vacancies,rotation);
                var ordinary=Apportion(admitted,place.OrdinaryPlaces,rotation);
                foreach (var group in petitions.GroupBy(p=>p.Source,IdOrder).OrderBy(g=>g.Key,IdOrder))
                {
                    var reply=new Record();
                    reply.Text["origin"]=group.Key; reply.Text["destination"]=host; reply.Numbers["as_of"]=input.Month;
                    long want=0,yes=0;
                    foreach (var p in group.OrderBy(p=>p.Purpose,IdOrder))
                    {
                        var choice=p.Choice; string key=p.Source+"/"+p.Purpose;
                        long count=admitted[key];ordinary.TryGetValue(key,out long beds);
                        string purpose=p.Purpose;
                        if (beds>0) Flow("migration",p.Source,host,choice.Path,choice.Offer.Id,people:beds,purpose:purpose);
                        if (count>beds)
                        {
                            string service=ShelterOutcomes ? result.State.Rows["movement/"+host].S("hosting_receipt") : place.Reception.Id;
                            Flow("migration",p.Source,host,choice.Path,choice.Offer.Id,people:count-beds,
                                purpose:purpose=="hosted_migration"?"supported_migration":purpose,authorization:service);
                        }
                        if (purpose=="housing_displacement" && result.State.Rows.ContainsKey("shelter/"+host))
                        {
                            var hostBoard=result.State.Rows["shelter/"+host];
                            hostBoard.Numbers["housing_declined_here"]=checked(hostBoard.N("housing_declined_here")+choice.Amount-count);
                        }
                        if (!reply.Refs.Contains(choice.Offer.Id)) reply.Refs.Add(choice.Offer.Id);
                        want+=choice.Amount;yes+=count;
                    }
                    reply.Numbers["requested"]=want;reply.Numbers["offered"]=yes;reply.Numbers["declined"]=want-yes;
                    Signal("region:"+host,"region:"+group.Key,"migration_host_response",reply);
                    var decision=new Fact{Topic="regional_migration_admission",Subject=host,Basis=reply.Refs[0]};
                    decision.Text["origin"]=group.Key;decision.Numbers["requested"]=want;decision.Numbers["offered"]=yes;
                    decision.Numbers["local_food"]=place.Sale;
                    decision.Numbers["local_regular_places"]=place.OrdinaryPlaces;
                    decision.Refs.AddRange(reply.Refs);
                    result.Facts.Add(decision);
                    place.Sale-=checked(yes*place.Ration);
                }
            }
        }
    }
}
