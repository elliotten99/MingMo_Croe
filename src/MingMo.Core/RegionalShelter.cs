using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public static partial class Economy
    {
        private sealed partial class Market
        {
            private bool ShelterOutcomes => input.Options.Parameters.TryGetValue("outcome_feedback",out var options) &&
                options.N("enabled")==1;

            private sealed class ShelterGrant
            {
                public string Id, Controller;
                public long Issued, Expires, Places, ResidentPlaces, LocalUsed, Lodgers, InboundUsed;
            }

            // Each dated public completion offers a finite group of places. A subsequent
            // report of no new work does not cancel an earlier unexpired assignment.
            private long AllocateShelter(string region, Record board, Record previous, Observation reported,
                                         long eligible, ref long offered)
            {
                var jurisdiction=input.Jurisdictions[region].Controller;
                var rowKey="shelter_service/"+region;
                var rows=new SortedDictionary<string,ShelterGrant>(IdOrder);
                if(input.State.Rows.TryGetValue(rowKey,out var old))
                    foreach(var item in old.Text)
                    {
                        var id=item.Key;
                        if(item.Value!=jurisdiction || old.N("expires/"+id)<input.Month)continue;
                        rows.Add(id,new ShelterGrant{Id=id,Controller=item.Value,Issued=old.N("issued/"+id),
                            Expires=old.N("expires/"+id),Places=old.N("places/"+id),ResidentPlaces=old.N("resident/"+id),
                            LocalUsed=old.N("used/"+id),
                            Lodgers=old.N("lodgers/"+id),InboundUsed=old.N("inbound/"+id)});
                    }
                bool live=reported!=null && reported.Status=="received" && reported.ReceivedMonth>0 &&
                    reported.SourceMonth>0 && reported.ReceivedMonth>reported.SourceMonth &&
                    reported.ReceivedMonth<input.Month && reported.Recipient=="region:"+region &&
                    reported.Source==reported.Recipient && reported.Values.S("controller")==jurisdiction &&
                    reported.Values.S("region")==region && reported.Values.N("as_of")==reported.SourceMonth &&
                    reported.Values.N("valid_until")>=input.Month && reported.Values.N("hosting_places")>0 &&
                    reported.Values.Refs.Count>0 && reported.Values.S("service_completed_kind","reception")=="reception" &&
                    reported.Values.N("service_units",reported.Values.N("hosting_places"))>=reported.Values.N("hosting_places") &&
                    reported.Values.N("resident_places")>=0 && reported.Values.N("resident_places")<=reported.Values.N("hosting_places");
                if(live && !rows.ContainsKey(reported.Id))
                    rows.Add(reported.Id,new ShelterGrant{Id=reported.Id,Controller=jurisdiction,Issued=reported.SourceMonth,
                        Expires=reported.Values.N("valid_until"),Places=reported.Values.N("hosting_places"),
                        ResidentPlaces=reported.Values.N("resident_places")});

                // A rejected proposal consumes no place. Debits for an earlier departure
                // survive its arrival, even if the service certificate is still in force.
                foreach(var movement in input.Pools.Where(p=>p.Kind=="migration" && p.Destination==region &&
                    p.StartMonth==input.Month-1 && !string.IsNullOrEmpty(p.Authorization)))
                    if(rows.TryGetValue(movement.Authorization,out var used))
                        used.InboundUsed=checked(used.InboundUsed+movement.People);
                var grants=rows.Values.OrderBy(g=>g.Expires).ThenBy(g=>g.Issued).ThenBy(g=>g.Id,IdOrder).ToArray();
                long remaining=Enabled("shelter_feedback_enabled")?eligible:0;
                long continued=0,admitted=0;
                foreach(var g in grants)
                {
                    g.Lodgers=Math.Min(g.Lodgers,remaining);
                    continued+=g.Lodgers;remaining-=g.Lodgers;
                }
                foreach(var g in grants)
                {
                    long free=Math.Max(0,g.Places-g.LocalUsed-g.InboundUsed);
                    long entrants=Math.Min(remaining,free);
                    g.LocalUsed+=entrants;g.Lodgers+=entrants;
                    admitted+=entrants;remaining-=entrants;
                }
                long previousLodgers=previous.N("service_hosted");
                board.Numbers["service_admitted"]=admitted;
                board.Numbers["service_continued"]=continued;
                board.Numbers["service_released"]=Math.Max(0,previousLodgers-continued);
                if(grants.Length>0)
                {
                    var saved=result.State.Row(rowKey);
                    foreach(var g in grants)
                    {
                        saved.Text[g.Id]=g.Controller;saved.Numbers["issued/"+g.Id]=g.Issued;
                        saved.Numbers["expires/"+g.Id]=g.Expires;saved.Numbers["places/"+g.Id]=g.Places;
                        saved.Numbers["resident/"+g.Id]=g.ResidentPlaces;
                        saved.Numbers["used/"+g.Id]=g.LocalUsed;saved.Numbers["lodgers/"+g.Id]=g.Lodgers;
                        saved.Numbers["inbound/"+g.Id]=g.InboundUsed;
                        if(g.LocalUsed==0)continue;
                        board.Numbers["service_places_used/"+g.Id]=g.LocalUsed;
                        board.Numbers["service_occupants/"+g.Id]=g.Lodgers;
                        board.Refs.Add(g.Id);
                    }
                    var latestUsed=grants.Where(g=>g.LocalUsed>0).OrderByDescending(g=>g.Issued)
                        .ThenBy(g=>g.Id,IdOrder).FirstOrDefault();
                    if(latestUsed!=null)
                    {
                        board.Text["service_receipt"]=latestUsed.Id;
                        board.Numbers["local_shelter_places_used"]=latestUsed.LocalUsed;
                    }
                }
                // A host can attach one signed authority to each proposed placement. Its
                // latest work bulletin may report no new places while a past grant still
                // has admissions available; the clearing authority rechecks that exact ID.
                long reportedFree=offered;
                offered=0;
                foreach(var g in grants)
                {
                    long free=Math.Max(0,g.Places-Math.Max(g.LocalUsed,g.ResidentPlaces)-g.InboundUsed);
                    if(live && g.Id==reported.Id)free=Math.Min(free,reportedFree);
                    if(free==0)continue;
                    result.State.Row("movement/"+region).Text["hosting_receipt"]=g.Id;
                    offered=free;
                    break;
                }
                return admitted+continued;
            }
        }
    }
}
