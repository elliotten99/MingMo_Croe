using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public static class BuildingAssets
    {
        public static bool Enabled(WorldOptions o) =>
            o.Parameters.TryGetValue("building_assets",out var config) && config.N("enabled")==1;
        // Person places confirmed both by the office's local return and by the closed population account.
        public static long ReportedHousingShortfall(WorldOptions options,int month,string region,string controller,
            Observation report,long previousPeople,AssetStock housing)
        {
            if (!Enabled(options) || options.Parameters["building_assets"].N("local_crowding_new_build")!=1 ||
                housing==null || housing.Region!=region || housing.Family!="housing" ||
                housing.CapacityPerUnit<=0 || housing.UnderConstruction!=0 || previousPeople<=housing.UsableCapacity)
                return 0;
            string local="region:"+region;
            if (report==null || report.Id.Length==0 || report.Status!="received" || report.Topic!="regional_return" ||
                report.Source!=local || report.Recipient!=local || report.SourceMonth<=0 ||
                report.SourceMonth>=report.ReceivedMonth || report.ReceivedMonth>=month || month-report.SourceMonth>4 ||
                report.Values.S("region")!=region || report.Values.S("controller")!=controller ||
                report.Values.N("as_of")!=report.SourceMonth)
                return 0;
            long people=report.Values.N("people",-1), capacity=report.Values.N("housing_capacity",-1);
            return capacity>=0 && people>capacity ? Math.Min(people-capacity,previousPeople-housing.UsableCapacity) : 0;
        }

        public static string ExposureKey(string region,string family,string eventKey) =>
            string.Join("/",new[]{region,family,eventKey}.Select(Uri.EscapeDataString));
    }

    public sealed partial class World
    {
        private bool AssetsEnabled => BuildingAssets.Enabled(options);
        private static readonly string[] AssetFamilies={"housing","granary","public_service","waterworks"};

        private void OpenAssets()
        {
            if(!AssetsEnabled)return;
            foreach(var pair in opening.Regions)
            foreach(var family in AssetFamilies)
            {
                string prefix="asset/"+family+"/"; var r=pair.Value;
                if(!r.Numbers.TryGetValue(prefix+"opening",out var count))continue; // Unmeasured is distinct from zero.
                var stock=new AssetStock{Region=pair.Key,Family=family,Unit=r.S(prefix+"unit"),CapacityUnit=r.S(prefix+"capacity_unit"),
                    Segment=r.S(prefix+"segment"),Opening=count,Sound=count,Basis=r.S(prefix+"basis"),
                    CapacityPerUnit=r.N(prefix+"capacity_per_unit",-1),DamagedCapacityBp=r.N(prefix+"damaged_capacity_bp")};
                if(count<0 || stock.CapacityPerUnit<0 || (stock.CapacityPerUnit>0 && stock.CapacityUnit.Length==0) || stock.Unit.Length==0 || stock.Basis.Length==0 || stock.DamagedCapacityBp<0 ||
                    stock.DamagedCapacityBp>10000 || (family=="waterworks" && stock.Segment.Length==0))
                    throw new ArgumentException("Invalid regional asset declaration: "+pair.Key+"/"+family);
                CheckAssetStock(stock);
                state.Assets.Add(pair.Key+"/"+family,stock);
            }
        }

        private bool AuthorizeHousingMove(WorldState draft,Claim claim,Dictionary<string,long> limits)
        {
            var move=claim.Order;int month=state.Month+1;
            if(!AssetsEnabled || !draft.Assets.ContainsKey(move.Origin+"/housing") ||
                !draft.Assets.ContainsKey(move.Destination+"/housing") ||
                !opening.Regions[move.Origin].MarketContacts.Contains(move.Destination))return false;
            string source="region:"+move.Origin,host="region:"+move.Destination;
            var invitation=Received(move.Basis,"regional_offer",source,month);
            if(invitation==null || invitation.Source!=host || invitation.Values.S("region")!=move.Destination ||
                month-invitation.SourceMonth>3 || invitation.Values.N("as_of")!=invitation.SourceMonth)return false;
            string knownKey=Key(source,"regional_offer",host,invitation.Values.S("observation_key"));
            if(!state.Known.TryGetValue(knownKey,out var latest) || latest.Id!=invitation.Id)return false;
            long capacity=Math.Min(invitation.Values.N("host_places"),invitation.Values.N("housing_room",invitation.Values.N("host_places")));
            if(capacity<=0)return false;
            claim.HostOffer=Key("housing-offer",invitation.Id);
            if(!limits.ContainsKey(claim.HostOffer))
                limits.Add(claim.HostOffer,Math.Max(0,capacity-MovedOn(invitation,false)));
            return true;
        }

        // Only posted movements consumed a place. Pending and arrived cohorts both count.
        // A delivered offer may still be current after a partial departure.
        private long MovedOn(Observation receipt,bool service)
        {
            long people=0;
            for(int month=receipt.ReceivedMonth+1;month<=state.Month;month++)
                foreach(string id in state.Batches[month].PostedFlows)
                {
                    var pool=state.FlowPools[id];
                    if(pool.Kind=="migration" && (service?pool.Authorization:pool.Basis)==receipt.Id)
                        people=checked(people+pool.People);
                }
            return people;
        }

        private void ValidateReceptionWork(WorldState draft,Batch batch,Signal notice)
        {
            var v=notice.Values; long places=v.N("hosting_places"); string region=v.S("region");
            var jobs=batch.Facts["public"].Where(f=>f.Subject==region).ToList();
            var done=jobs.SingleOrDefault(f=>f.Topic=="local_recovery_completed" && f.N("reception_units")>0);
            if(places<1 || v.N("as_of")!=batch.Month || v.S("observation_key").Length!=0 ||
                done==null || done.N("as_of")!=batch.Month || done.N("reception_units")!=places ||
                v.N("resident_places")!=done.N("resident_places") || v.N("resident_places")<0 || v.N("resident_places")>places ||
                done.N("workers_used")<places || done.N("cloth_used")<0 || done.N("grant_sessions")<0 ||
                checked(done.N("cloth_used")+done.N("grant_sessions"))!=places ||
                done.N("labor_month")!=batch.Month-1 || !v.Refs.Contains(done.Basis) ||
                done.Refs.Any(id=>!v.Refs.Contains(id)) || !state.Batches.TryGetValue(batch.Month-1,out var previous))
                throw new InvalidOperationException("Reception report lacks its own completed local service");
            var crew=previous.Facts["environment"].SingleOrDefault(f=>f.Subject==region && f.Topic=="region_social_settled");
            if(crew==null || !done.Refs.Contains(crew.Basis.Length>0?crew.Basis:"region_social_settled/"+region+"/"+Number(previous.Month)) ||
                jobs.Where(f=>f.Topic=="asset_project_completed" || f.Topic=="local_recovery_completed").Sum(f=>f.N("workers_used"))>crew.N("public_labor_used"))
                throw new InvalidOperationException("Reception report exceeds the actual shared local workforce");
            var office=draft.Domains["public"];var old=state.Domains["public"];
            long paid=0;
            foreach(string id in done.Refs.Distinct(StringComparer.Ordinal))
            {
                var received=Received(id,"relief_arrived","region:"+region,batch.Month);
                if(received==null || received.Values.S("purpose")!="recovery_service" ||
                    !received.Values.Refs.Any(cash=>done.Refs.Contains(cash) && state.FlowPools.TryGetValue(cash,out var flow) &&
                        flow.Kind=="relief" && flow.Status=="settled" && flow.Destination==region && flow.Silver>0))continue;
                string key="recovery_grant/"+id;
                if(!office.Rows.TryGetValue(key,out var grant) || grant.N("paid")!=received.Values.N("amount") ||
                    grant.N("remaining")<0)continue;
                long opening=old.Rows.TryGetValue(key,out var before)?before.N("remaining"):grant.N("paid");
                paid=checked(paid+opening-grant.N("remaining"));
            }
            // A building completed from the same grant has already drawn its part.
            long shared=jobs.Where(f=>f.Topic=="asset_project_completed" && f.S("funding_kind")=="recovery_grant")
                .Sum(f=>f.Numbers.Where(n=>n.Key.StartsWith("grant/stat/",StringComparison.Ordinal) && done.Refs.Contains(n.Key.Substring(6))).Sum(n=>n.Value));
            if(paid-shared<done.N("grant_sessions"))
                throw new InvalidOperationException("Reception spends more than its settled local grant");
            const string prefix="input/cloth/";long cloth=0;
            foreach(var debit in done.Numbers.Where(n=>n.Key.StartsWith(prefix,StringComparison.Ordinal)))
            {
                string lot=debit.Key.Substring(prefix.Length),store="public_store/"+region+"/cloth";
                long delivered=previous.Facts.TryGetValue("nonfarm",out var deliveries)?deliveries
                    .Where(f=>f.Topic=="cloth_provided" && f.Subject==region &&
                        (f.Basis.Length>0?f.Basis:f.Topic+"/"+region+"/"+Number(previous.Month))==lot).Sum(f=>f.N("amount")):0;
                if(debit.Value<=0 || !done.Refs.Contains(lot) || Held(office,store,lot)<0 ||
                    jobs.Sum(f=>f.N(debit.Key))!=checked(Held(old,store,lot)+delivered-Held(office,store,lot)))
                    throw new InvalidOperationException("Reception lacks its actual delivered local cloth");
                cloth=checked(cloth+debit.Value);
            }
            if(cloth!=done.N("cloth_used"))throw new InvalidOperationException("Reception cloth differs from its physical lot debits");
        }

        private Observation Reception(WorldState d,string id,string region,int month)
        {
            string host="region:"+region;
            var proof=Received(id,"local_recovery_return",host,month);
            if(proof==null || proof.Source!=host || proof.Values.S("region")!=region ||
                proof.Values.S("controller")!=d.Jurisdictions[region].Controller ||
                proof.Values.N("valid_until")<month || proof.Values.N("as_of")!=proof.SourceMonth ||
                proof.Values.N("hosting_places")<=0 || proof.Values.Refs.Count==0)return null;
            return proof;
        }

        // These are cumulative local admissions, not everyone still sleeping at the site.
        // Leaving a temporary bed does not create another funded admission on the same receipt.
        private static long LocalAdmissions(Fact board,string id)
        {
            if(board.Numbers.TryGetValue("service_places_used/"+id,out long used))return used;
            if(board.S("service_receipt")==id)return board.N("local_shelter_places_used");
            // Earlier single-certificate shelter boards recorded occupancy plus its received ID.
            if(board.S("service_receipt").Length==0 && board.Refs.Contains(id) &&
                !board.Numbers.Keys.Any(k=>k.StartsWith("service_places_used/",StringComparison.Ordinal)))
                return board.N("service_hosted");
            return 0;
        }

        private long RemainingReception(Batch batch,Observation proof,string region)
        {
            long prior=0;
            for(int m=proof.ReceivedMonth+1;m<=batch.Month;m++)
            {
                var cutoff=m==batch.Month?batch:state.Batches[m];
                var board=cutoff.Facts["economy"].SingleOrDefault(f=>f.Topic=="regional_shelter_balance" && f.Subject==region);
                if(board==null)continue;
                long used=LocalAdmissions(board,proof.Id);
                if(used<0 || used>0 && (!board.Refs.Contains(proof.Id) || used<prior))
                    throw new InvalidOperationException("Local admissions disagree with their received service certificate");
                prior=Math.Max(prior,used);
            }
            // A resident-only place cannot leave the district even if it is still unoccupied.
            long reservedHere=Math.Max(prior,proof.Values.N("resident_places"));
            long left=checked(proof.Values.N("hosting_places")-reservedHere-MovedOn(proof,true));
            if(left<0)throw new InvalidOperationException("Local and travelling admissions exceed the same completed reception service");
            return left;
        }

        private void ReserveLocalAdmissions(WorldState draft,Batch batch,Dictionary<string,long> limits)
        {
            foreach(var board in batch.Facts["economy"].Where(f=>f.Topic=="regional_shelter_balance"))
            {
                const string prefix="service_places_used/";
                var ids=board.Numbers.Keys.Where(k=>k.StartsWith(prefix,StringComparison.Ordinal)).Select(k=>k.Substring(prefix.Length));
                if(board.S("service_receipt").Length>0)ids=ids.Concat(new[]{board.S("service_receipt")});
                else if(board.N("service_hosted")>0 && !ids.Any())
                    ids=board.Refs.Where(id=>Received(id,"local_recovery_return","region:"+board.Subject,batch.Month)!=null);
                foreach(string id in ids.Distinct(StringComparer.Ordinal))
                {
                    var proof=Reception(draft,id,board.Subject,batch.Month);
                    if(proof==null)throw new InvalidOperationException("Temporary lodging requires a live local reception certificate");
                    long occupied=board.N("service_occupants/"+id);
                    if(occupied<0 || occupied>LocalAdmissions(board,id))
                        throw new InvalidOperationException("Current shelter occupants exceed admissions on the certificate");
                    limits[Key("housing-host-service",id)]=RemainingReception(batch,proof,board.Subject);
                }
            }
        }

        private bool AuthorizeReception(WorldState draft,Batch batch,Claim claim,Dictionary<string,long> limits)
        {
            var move=claim.Order;
            var proof=Reception(draft,move.Authorization,move.Destination,batch.Month);
            if(proof==null)return false;
            claim.HostSupport=Key("housing-host-service",proof.Id);
            if(!limits.ContainsKey(claim.HostSupport))
                limits.Add(claim.HostSupport,RemainingReception(batch,proof,move.Destination));
            return true;
        }

        private static long OfficeCapacity(WorldState d,string region,long qualified) =>
            d.Assets.TryGetValue(region+"/public_service",out var stock)?Math.Min(qualified,stock.UsableCapacity):qualified;

        private static void CheckAssetStock(AssetStock a)
        {
            if(a.Sound<0 || a.Damaged<0 || a.Destroyed<0 || a.Repairing<0 || a.Rebuilding<0 || a.NewBuilding<0 ||
                checked(a.Sound+a.Damaged+a.Destroyed+a.Repairing+a.Rebuilding)!=checked(a.Opening+a.NewCompleted) ||
                a.UnderConstruction<0 || a.UsableCapacity<0)
                throw new InvalidOperationException("Asset custody mismatch at "+a.Region+"/"+a.Family);
        }

        private static Fact Posting(Fact source,string topic,int month)
        {
            var f=WorldSave.Copy(source);
            f.Topic=topic; f.Numbers["source_month"]=source.N("as_of"); f.Numbers["applied_month"]=month;
            return f;
        }

        private static AssetStock Asset(WorldState d,Fact f)
        {
            if(!d.Assets.TryGetValue(f.Subject+"/"+f.S("family"),out var a) || f.Basis.Length==0)
                throw new InvalidOperationException("Missing declared region, family, or receipt identity");
            return a;
        }

        private static string FloodKey(int month,string rid) => "flood/"+Number(month)+"/"+rid;

        // The domain estimates family-specific damage. Only a real, contemporaneous local event can underwrite it.
        private string ExposureEvent(Batch source,Fact f)
        {
            if(f.S("channel")=="flood")
            {
                string id=FloodKey(source.Month,f.Subject);
                var evidence=source.Facts["environment"].SingleOrDefault(x=>x.Topic=="region_environment_settled" && x.Subject==f.Subject);
                long wet=evidence?.N("flood_exposure_water")??0;
                long need=opening.Regions[f.Subject].WaterNeed;
                long intensity=need>0?(long)System.Numerics.BigInteger.Min(10000,(System.Numerics.BigInteger)wet*10000/need):0;
                if(evidence==null || wet<=0 || f.N("intensity_bp",-1)!=intensity || f.S("source")!="flood" ||
                    !f.Refs.Contains("region_environment_settled/"+f.Subject+"/"+Number(source.Month)))
                    throw new InvalidOperationException("Flood claim lacks a settled local exposure");
                return id;
            }
            var physical=state.Modifiers.SingleOrDefault(m=>f.Refs.Contains(m.Key) && (m.Target==f.Subject || m.Target=="region/"+f.Subject) &&
                m.Channel==f.S("channel") && m.Source==f.S("source") && m.Value>0 &&
                m.StartMonth<=source.Month && m.EndMonth>=source.Month);
            if(physical==null || physical.Channel!="infrastructure_shock_bp" || f.N("intensity_bp",-1)!=physical.Value)
                throw new InvalidOperationException("Asset shock lacks an effective local modifier");
            return physical.Key;
        }

        private bool AuthorizedAssetRequest(WorldState draft,Record request,int month)
        {
            string region=request.S("region"),family=request.S("family"),op=request.S("operation");
            if(!AssetsEnabled || state.Month==0 || !draft.Assets.TryGetValue(region+"/"+family,out var a) ||
                !request.Refs.Contains(a.Basis))return false;
            var prior=state.Batches[state.Month].Facts["environment"].Where(x=>x.Subject==region);
            bool Cited(Fact f)=> request.Refs.Contains(f.Basis.Length>0?f.Basis:f.Topic+"/"+region+"/"+Number(state.Month));
            var social=prior.SingleOrDefault(f=>f.Topic=="region_social_settled");
            var pressure=prior.SingleOrDefault(f=>f.Topic=="group_pressure");
            bool source=(social!=null && Cited(social)) || (pressure!=null && Cited(pressure)) ||
                request.Refs.Any(id=>Received(id,"regional_return","region:"+region,month)!=null);
            if(!source)return false;
            if(op=="repair")return a.Damaged>0;
            if(op=="rebuild")return a.Destroyed>0;
            if(op!="new_build" || a.CapacityPerUnit<=0 || a.NewBuilding>0)return false;
            if(family=="housing")
            {
                if(social==null)return false;
                if(social.N("migration_in")>0 || (pressure!=null && pressure.N("people_at_risk")>0))
                    return Cited(social) && social.N("people")>a.UsableCapacity;
                string local="region:"+region;
                if(!state.Known.TryGetValue(Key(local,"regional_return",local,""),out var report) ||
                    !request.Refs.Contains(report.Id))return false;
                return BuildingAssets.ReportedHousingShortfall(options,month,region,draft.Jurisdictions[region].Controller,
                    report,social.N("people"),a)>0 && HasRecoveryCredit(draft.Domains["public"],region,month);
            }
            if(family=="public_service")return social!=null && Cited(social) && social.N("care_waiting")>a.UsableCapacity;
            return family=="granary" && request.Refs.Select(id=>Received(id,"regional_return","region:"+region,month))
                .Any(o=>o!=null && o.Source==o.Recipient && o.Values.N("grain")>a.UsableCapacity);
        }

        // Recovery credits are previously paid local services. Buying a kit still requires the treasury's
        // separate purchase authorization and real silver in the receiving escrow.
        private bool HasRecoveryCredit(DomainState office,string region,int month)
        {
            if(!office.Rows.TryGetValue("recovery/"+region,out var store) || store.N("credits")<=0)return false;
            foreach(string id in store.Refs)
            {
                var n=Received(id,"relief_arrived","region:"+region,month);
                if(n==null || n.Values.S("purpose")!="recovery_service" || n.Values.S("region")!=region ||
                    n.Source!="treasury:"+n.Values.S("polity") || n.Values.Refs.Count==0)continue;
                string key="recovery_grant/"+id;
                if(!office.Rows.TryGetValue(key,out var balance) || balance.N("remaining")<=0 ||
                    balance.N("paid")!=n.Values.N("amount") || balance.N("remaining")>balance.N("paid") ||
                    !balance.Refs.SequenceEqual(n.Values.Refs))continue;
                if(state.Domains["public"].Rows.TryGetValue(key,out var prior) &&
                    balance.N("remaining")>prior.N("remaining"))continue;
                if(n.Values.Refs.All(pool=>SeenLocalSupport(pool,region,n.Values.S("polity"),month) &&
                    state.FlowPools[pool].Purpose=="recovery_service"))return true;
            }
            return false;
        }

        private void ValidateAssetEvidence(WorldState draft,Batch b)
        {
            foreach(var service in b.Facts["public"].Where(f=>f.Topic=="local_recovery_completed" && f.N("reconstruction_units")>0))
                foreach(string lot in service.Refs.Distinct(StringComparer.Ordinal))
                    if(state.FlowPools.TryGetValue(lot,out var kit) && RepairDelivery(kit.Kind) &&
                        (service.N("input/tools/"+lot)>0 || service.N("input/building_material/"+lot)>0))
                        CheckAssetMaterialPurpose(state,kit,service);
            foreach(var group in b.Facts)
            foreach(var f in group.Value.Where(x=>x.Topic=="asset_exposure" || x.Topic=="asset_project_started" || x.Topic=="asset_project_completed"))
            {
                var a=Asset(draft,f);
                if(f.N("as_of")!=b.Month)throw new InvalidOperationException("Asset receipt is not from this period");
                if(f.Topic=="asset_exposure")
                {
                    string source=ExposureEvent(b,f);
                    if(group.Key!="environment" || f.Basis!=source+"/"+a.Family || f.N("exposure_bp",-1)!=opening.Regions[a.Region].N("asset/"+a.Family+"/exposure_bp",-2) ||
                        f.N("exposure_bp",-1)<0 || f.N("intensity_bp",-1)<0 || f.N("intensity_bp")>10000 ||
                        f.N("exposure_bp")>10000 || f.N("damage_units")<0 || f.N("destroy_units")<0 || f.N("damaged_destroy_units")<0)
                        throw new InvalidOperationException("Invalid family exposure receipt");
                    continue;
                }
                string op=f.S("operation");long units=f.N("units");
                if(group.Key!="public" || units<1 || !(op=="repair" || op=="rebuild" || op=="new_build") ||
                    f.S("controller")!=draft.Jurisdictions[a.Region].Controller)
                    throw new InvalidOperationException("Invalid local project authority");
                if(f.Topic=="asset_project_started")
                {
                    if(f.Basis!="asset-work/"+Number(b.Month)+"/"+f.Subject+"/"+a.Family+"/"+op ||
                        f.N("valid_until",b.Month+5)<b.Month+1 || f.N("valid_until",b.Month+5)>int.MaxValue ||
                        b.Facts["public"].Count(x=>x.Topic==f.Topic && x.Basis==f.Basis)!=1)
                        throw new InvalidOperationException("Invalid project window or duplicate start");
                    continue;
                }
                if(!draft.AssetProjects.TryGetValue(f.Basis,out var project) || project.Controller!=f.S("controller") ||
                    project.Region!=a.Region || project.Family!=a.Family || project.Operation!=op ||
                    project.Units!=units || project.ValidUntil<b.Month ||
                    b.Facts["public"].Count(x=>x.Topic==f.Topic && x.Basis==f.Basis)!=1)
                    throw new InvalidOperationException("Completion lacks its own current regional cohort");
                if(UsesWorldDay)throw new InvalidOperationException("Monthly rules cannot commission a daily site");
                CheckWorkInputs(draft,b,f);
            }
        }

        private static long Held(DomainState domain,string row,string field) =>
            domain.Rows.TryGetValue(row,out var r)?r.N(field):0;

        private void CheckWorkInputs(WorldState draft,Batch b,Fact f)
        {
            var rid=f.Subject;var office=draft.Domains["public"];var old=state.Domains["public"];
            long units=f.N("units");int labor=b.Month-1;
            if(labor<1 || f.N("labor_month")!=labor || f.N("workers_used")<units ||
                !state.Batches.TryGetValue(labor,out var earlier))
                throw new InvalidOperationException("Public work requires closed local labor");
            var social=earlier.Facts["environment"].SingleOrDefault(r=>r.Topic=="region_social_settled" && r.Subject==rid);
            var work=b.Facts["public"].Where(r=>r.Subject==rid &&
                (r.Topic=="asset_project_completed" || r.Topic=="local_recovery_completed")).ToList();
            if(social==null || !f.Refs.Contains(social.Basis.Length>0?social.Basis:"region_social_settled/"+rid+"/"+Number(labor)) ||
                work.Sum(r=>r.N("workers_used"))>social.N("public_labor_used"))
                throw new InvalidOperationException("Public projects exceed the actual local labor batch");
            foreach(string item in new[]{"building_material","tools"})
            {
                var row="recovery/"+rid;var store="public_store/"+rid+"/"+item;var used=item+"_used";var prefix="input/"+item+"/";
                var drawn=f.Numbers.Where(k=>k.Key.StartsWith(prefix,StringComparison.Ordinal)).ToList();
                if(f.N(used)<units || drawn.Sum(k=>k.Value)!=f.N(used) ||
                    work.Sum(r=>r.N(used))!=Held(office,row,used)-Held(old,row,used))
                    throw new InvalidOperationException("Public work lacks a physical warehouse debit");
                foreach(var entry in drawn)
                {
                    string lot=entry.Key.Substring(prefix.Length);
                    long opened=Held(old,store,lot);
                    // Deliveries from the preceding window can be accepted before this period's job.
                    long incoming=0;
                    if(state.FlowPools.TryGetValue(lot,out var kit) && RepairDelivery(kit.Kind))
                    {
                        CheckAssetMaterialPurpose(state,kit,f);
                        if(kit.SettledMonth==labor)incoming=1;
                    }
                    if(earlier.Facts.TryGetValue("nonfarm",out var supply))
                        incoming+=supply.Where(r=>r.Topic=="regional_supplies_delivered" && r.Subject==rid &&
                            (r.Basis.Length>0?r.Basis:r.Topic+"/"+rid+"/"+Number(labor))==lot).Sum(r=>r.N(item));
                    if(entry.Value<=0 || !f.Refs.Contains(lot) || work.Sum(r=>r.N(entry.Key))!=opened+incoming-Held(office,store,lot))
                        throw new InvalidOperationException("Unmatched or reused local material lot");
                }
            }
            string fund=f.S("funding_pool");long silver=f.N("silver_used");
            if(!state.FlowPools.TryGetValue(fund,out var cash) || cash.Status!="settled" || silver<=0 || !f.Refs.Contains(cash.Id))
                throw new InvalidOperationException("Project requires a settled funding receipt");
            bool localPaid=f.Refs.Any(id=>state.SignalPools.TryGetValue(id,out var n) && n.Status=="received" && n.Recipient=="region:"+rid &&
                n.ReceivedMonth<b.Month && n.Values.Refs.Contains(fund) &&
                ((cash.Kind=="repair_payment" && n.Topic=="repair_seller_paid") ||
                 (cash.Kind=="relief" && n.Topic=="relief_arrived" && cash.Destination==rid && cash.Origin==n.Source &&
                  cash.Purpose=="recovery_service" && n.Values.S("purpose")==cash.Purpose &&
                  f.N("grant/"+n.Id)==silver && VerifiedGrantSpend(old,office,n,work.Sum(r=>r.N("grant/"+n.Id))))));
            if(!localPaid || (cash.Kind=="repair_payment" && (f.N("input/building_material/"+cash.Basis)<=0 ||
                f.N("input/tools/"+cash.Basis)<=0)) || !(cash.Kind=="relief" || cash.Kind=="repair_payment"))
                throw new InvalidOperationException("Funding does not belong to this work or its informed custodian");
            draft.AssetFundingUsed.TryGetValue(fund,out var previous);
            if(checked(previous+silver)>cash.Silver)throw new InvalidOperationException("Reused project finance");
            draft.AssetFundingUsed[fund]=previous+silver;
        }

        // A purchased or donated repair kit travels under its original mandate. Ordinary
        // regional production has no procurement mandate and uses the warehouse debit above.
        private static void CheckAssetMaterialPurpose(WorldState ledger,FlowPool kit,Fact project)
        {
            string region=project.Subject, local="region:"+region;
            if(kit.Status!="settled" || kit.Destination!=RepairProcurement.Escrow(region) ||
                !ledger.SignalPools.TryGetValue(kit.Basis,out var request) ||
                request.Topic!="public_material_request" || request.Status!="received" ||
                request.Source!=local || request.Recipient!=local || request.Values.S("case_id")!=kit.Purpose ||
                request.Values.S("region")!=region ||
                (project.Topic=="asset_project_completed" && request.Values.S("controller")!=project.S("controller")) ||
                request.Values.S("family")!=(project.Topic=="asset_project_completed"?project.S("family"):"") ||
                request.Values.S("operation")!=(project.Topic=="asset_project_completed"?project.S("operation"):""))
                throw new InvalidOperationException("Material lot does not authorize this regional project, operation, or office");
        }

        private static bool VerifiedGrantSpend(DomainState old,DomainState office,Observation n,long silver)
        {
            var key="recovery_grant/"+n.Id;
            if(!office.Rows.TryGetValue(key,out var now))return false;
            var available=old.Rows.TryGetValue(key,out var before)?before.N("remaining"):now.N("paid");
            return now.N("paid")==n.Values.N("amount") && now.N("remaining")>=0 && available-now.N("remaining")>=silver;
        }

        private static void WriteAssetBalance(Record f,string k,AssetStock s)
        {
            f.Numbers[k+"sound"]=s.Sound;f.Numbers[k+"damaged"]=s.Damaged;f.Numbers[k+"destroyed_sites"]=s.Destroyed;
            f.Numbers[k+"repairing"]=s.Repairing;f.Numbers[k+"rebuilding"]=s.Rebuilding;f.Numbers[k+"new_building"]=s.NewBuilding;
            f.Numbers[k+"existing_structures"]=s.ExistingStructures;f.Numbers[k+"recorded_sites"]=s.RecordedSites;
            f.Numbers[k+"usable_capacity"]=s.UsableCapacity;f.Numbers[k+"repairs_completed"]=s.RepairsCompleted;
            f.Numbers[k+"rebuilds_completed"]=s.RebuildsCompleted;f.Numbers[k+"net_new_completed"]=s.NewCompleted;
            f.Numbers[k+"gross_new_completed"]=s.GrossNewCompletions;
        }

        private List<Fact> OpenAssetPeriod(WorldState draft,int month)
        {
            var changes=new List<Fact>();
            if(!AssetsEnabled || month==1)return changes;
            var prior=state.Batches[month-1];
            // Claims share the previous opening's two disjoint stocks. A fresh injury is not another
            // event's previously damaged structure. New completions are unavailable to these shocks.
            var remaining=draft.Assets.ToDictionary(x=>x.Key,x=>x.Value.Damaged,StringComparer.Ordinal);
            foreach(var f in prior.Facts["environment"].Where(x=>x.Topic=="asset_exposure"))
            {
                var a=Asset(draft,f);string site=f.Subject+"/"+a.Family;
                var eventId=BuildingAssets.ExposureKey(f.Subject,a.Family,ExposureEvent(prior,f));
                if(draft.AssetExposures.ContainsKey(eventId))continue;
                draft.AssetExposures[eventId]=month;
                long lost=Math.Min(a.Sound,f.N("destroy_units")),hurt=Math.Min(a.Sound-lost,f.N("damage_units"));
                long failed=Math.Min(remaining[site],f.N("damaged_destroy_units"));
                remaining[site]-=failed;
                a.Sound-=lost+hurt;a.Damaged=checked(a.Damaged+hurt-failed);a.Destroyed=checked(a.Destroyed+lost+failed);
                var entry=Posting(f,"asset_exposure_settled",month);
                entry.Numbers["damage_units"]=hurt;entry.Numbers["destroy_units"]=lost;entry.Numbers["damaged_destroy_units"]=failed;
                changes.Add(entry);
            }
            foreach(var f in prior.Facts["public"].Where(x=>x.Topic=="asset_project_completed"))
            {
                var a=Asset(draft,f);var project=draft.AssetProjects[f.Basis];long n=project.Units;
                if(project.Operation=="repair"){a.Repairing-=n;a.RepairsCompleted=checked(a.RepairsCompleted+n);}
                else if(project.Operation=="rebuild"){a.Rebuilding-=n;a.RebuildsCompleted=checked(a.RebuildsCompleted+n);}
                else {a.NewBuilding-=n;a.NewCompleted=checked(a.NewCompleted+n);}
                a.Sound=checked(a.Sound+n);draft.AssetProjects.Remove(project.Id);
                changes.Add(Posting(f,"asset_project_commissioned",month));
            }
            foreach(var p in draft.AssetProjects.Values.Where(x=>UsesWorldDay?x.ValidUntil<=month:x.ValidUntil<month).ToArray())
            {
                var a=draft.Assets[p.Region+"/"+p.Family];
                if(p.Operation=="repair"){a.Repairing-=p.Units;a.Damaged=checked(a.Damaged+p.Units);}
                else if(p.Operation=="rebuild"){a.Rebuilding-=p.Units;a.Destroyed=checked(a.Destroyed+p.Units);}
                else a.NewBuilding-=p.Units;
                draft.AssetProjects.Remove(p.Id);
                var entry=new Fact{Topic="asset_project_expired",Subject=p.Region,Basis=p.Id};
                entry.Text["family"]=p.Family;entry.Text["operation"]=p.Operation;
                entry.Numbers["units"]=p.Units;entry.Numbers["applied_month"]=month;changes.Add(entry);
            }
            if(!UsesWorldDay)
            foreach(var f in prior.Facts["public"].Where(x=>x.Topic=="asset_project_started"))
            {
                var a=Asset(draft,f);string op=f.S("operation");long n=f.N("units");
                if(draft.AssetProjects.ContainsKey(f.Basis) || (op=="repair" && a.Damaged<n) || (op=="rebuild" && a.Destroyed<n))
                {changes.Add(Posting(f,"asset_project_unavailable",month));continue;}
                if(op=="repair"){a.Damaged-=n;a.Repairing=checked(a.Repairing+n);}
                else if(op=="rebuild"){a.Destroyed-=n;a.Rebuilding=checked(a.Rebuilding+n);}
                else a.NewBuilding=checked(a.NewBuilding+n);
                draft.AssetProjects.Add(f.Basis,new AssetProject{Id=f.Basis,StartMonth=prior.Month,
                    ValidUntil=checked((int)f.N("valid_until",prior.Month+5)),Units=n,Region=f.Subject,Family=a.Family,Operation=op,Controller=f.S("controller")});
                changes.Add(Posting(f,"asset_project_registered",month));
            }
            foreach(var pair in draft.Assets)
            {
                CheckAssetStock(pair.Value);
                var before=state.Assets[pair.Key];var after=pair.Value;
                if(before.Sound==after.Sound && before.Damaged==after.Damaged && before.Destroyed==after.Destroyed &&
                    before.Repairing==after.Repairing && before.Rebuilding==after.Rebuilding &&
                    before.NewBuilding==after.NewBuilding && before.RepairsCompleted==after.RepairsCompleted &&
                    before.RebuildsCompleted==after.RebuildsCompleted && before.NewCompleted==after.NewCompleted)continue;
                var journal=new Fact{Topic="asset_stock_closed",Subject=after.Region,Basis=Key("asset-stock",Number(month),pair.Key)};
                journal.Text["family"]=after.Family;journal.Text["unit"]=after.Unit;journal.Text["capacity_unit"]=after.CapacityUnit;
                journal.Text["segment"]=after.Segment;journal.Numbers["as_of"]=month;journal.Refs.Add(after.Basis);
                journal.Refs.AddRange(changes.Where(f=>f.Subject==after.Region && f.S("family")==after.Family).Select(f=>f.Basis).Distinct());
                WriteAssetBalance(journal,"opening/",before);WriteAssetBalance(journal,"closing/",after);
                changes.Add(journal);
            }
            return changes;
        }
    }
}
