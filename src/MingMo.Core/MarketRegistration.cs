using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core
{
    public static partial class Economy
    {
        private sealed partial class Market
        {
            private bool MarketRegisters => input.Opening.Metadata.S("market_registration_model") == "regional_register/1";

            private bool IsCurrentMarket(Observation quote,string seller)
            {
                if (!MarketRegisters) return true;
                var channel=quote.Values.S("market_channel");
                if (channel=="temporary_market") return Enabled("temporary_markets_enabled");
                if (channel!="licensed_market") return false;
                var reg=result.State.Rows["market_register/"+seller];
                return quote.Values.N("market_valid_until")>=input.Month && reg.N("valid_until")>=input.Month &&
                    reg.S("controller")==quote.Values.S("market_controller") && reg.S("collector")==quote.Values.S("market_collector");
            }

            private static void EnqueueReceipts(Record current,Record previous,Dictionary<string,long> newReceipts)
            {
                foreach(string key in previous.Refs)
                {
                    long amount=previous.N("pending/"+key);
                    if(amount<=0)continue;
                    current.Numbers["pending/"+key]=amount;current.Refs.Add(key);
                }
                foreach(var receipt in newReceipts.OrderBy(p=>p.Key,IdOrder))
                {
                    current.Numbers["pending/"+receipt.Key]=receipt.Value;
                    current.Refs.Add(receipt.Key);
                }
            }

            private long ClearTurnover(string rid,Record row,long available)
            {
                var audit=new Fact{Topic="temporary_market_turnover_registered",Subject=rid};
                long checkedSilver=0;
                foreach(string receipt in row.Refs.ToList())
                {
                    long pending=row.N("pending/"+receipt),applied=Math.Min(available,pending);
                    if(applied<=0)break;
                    checkedSilver+=applied;available-=applied;pending-=applied;
                    audit.Refs.Add(receipt);audit.Numbers[receipt]=applied;
                    if(pending==0){row.Refs.Remove(receipt);row.Numbers.Remove("pending/"+receipt);}
                    else row.Numbers["pending/"+receipt]=pending;
                }
                audit.Basis=audit.Refs.First();audit.Numbers["silver_turnover"]=checkedSilver;
                audit.Numbers["office_hours"]=1;result.Facts.Add(audit);
                return checkedSilver;
            }

            private long MarketAdministration(string rid,long staffed,Dictionary<string,long> incoming)
            {
                if(!MarketRegisters)return 0;
                var j=input.Jurisdictions[rid];var a=input.Accounts[rid];
                var previous=input.State.Rows.TryGetValue("market_register/"+rid,out var before)?before:new Record();
                var row=result.State.Row("market_register/"+rid);
                bool same=previous.S("controller")==j.Controller && previous.S("collector")==j.Collector;
                long since=same?previous.N("authority_since",input.Month):input.Month;
                row.Text["controller"]=j.Controller;row.Text["collector"]=j.Collector;
                row.Numbers["authority_since"]=since;row.Numbers["issued"]=same?previous.N("issued") : 0;
                row.Numbers["actual_temporary_turnover"]=checked(previous.N("actual_temporary_turnover")+incoming.Values.Sum());
                row.Numbers["registered_temporary_turnover"]=previous.N("registered_temporary_turnover");
                EnqueueReceipts(row,previous,incoming);
                long pending=row.N("actual_temporary_turnover")-row.N("registered_temporary_turnover");
                var known=Received(rid,"market_registration").Values.FirstOrDefault(o=>o.Source=="region:"+rid &&
                    o.Values.S("region")==rid && o.Values.S("controller")==j.Controller && o.Values.S("collector")==j.Collector &&
                    o.Values.N("effective_from")<=input.Month && o.Values.N("as_of")==o.SourceMonth && o.SourceMonth>=since &&
                    o.Values.N("valid_until")>=input.Month && o.Values.Refs.Count>0);
                bool initial=since==1 && input.Month<=6 && input.Opening.Polities.TryGetValue(j.Controller,out var p) &&
                    p.Active && p.Seat==rid && input.Opening.Regions[rid].Controller==j.Controller;
                long until=known!=null?known.Values.N("valid_until"):initial?6:0;
                row.Numbers["valid_until"]=until;
                row.Text["license_basis"]=known?.Id??(initial?"opening_market/"+j.Controller+"/"+rid:"");
                var local=Received(rid,"regional_return",4).Values.FirstOrDefault(o=>o.Source=="region:"+rid &&
                    o.Values.S("region")==rid && o.Values.S("controller")==j.Controller && o.Values.S("collector")==j.Collector &&
                    o.SourceMonth>=since);
                var demand=Offers(rid).Where(o=>o.Values.N("food_need")>0 && o.Values.N("buying_budget")>0)
                    .OrderByDescending(o=>Math.Min(o.Values.N("food_need"),o.Values.N("buying_budget"))).ThenBy(o=>o.Id,IdOrder).FirstOrDefault();
                bool applying=demand!=null && locals[rid].Sale>0 && until<input.Month+2 && input.Month-row.N("issued",-10)>=3;
                long reviewed=0;
                if(staffed>0 && a.People>0 && local!=null && Enabled("market_register_review_enabled"))
                {
                    if(pending>0 && (!applying || previous.S("last_service")=="license" || pending>=8))
                    {
                        reviewed=ClearTurnover(rid,row,8);row.Text["last_service"]="review";
                        row.Numbers["registered_temporary_turnover"]+=reviewed;
                    }
                    else if(applying)
                    {
                        var v=new Record();v.Text["kind"]="wholesale_license";v.Text["region"]=rid;
                        v.Text["controller"]=j.Controller;v.Text["collector"]=j.Collector;v.Numbers["as_of"]=input.Month;
                        v.Numbers["effective_from"]=input.Month+1;v.Numbers["valid_until"]=input.Month+8;
                        v.Refs.Add(local.Id);v.Refs.Add(demand.Id);
                        Signal("region:"+rid,"region:"+rid,"market_registration",v);
                        var issue=new Fact{Topic="regional_market_license_issued",Subject=rid,Basis=local.Id};
                        issue.Refs.Add(demand.Id);issue.Numbers["office_hours"]=1;issue.Numbers["valid_until"]=input.Month+8;
                        result.Facts.Add(issue);row.Text["last_service"]="license";row.Numbers["issued"]=input.Month;
                    }
                    if(reviewed>0 || row.N("issued")==input.Month)result.OfficeHoursUsed[rid]=1;
                }
                row.Numbers["pending_temporary_turnover"]=pending-reviewed;
                if(row.N("pending_temporary_turnover")!=row.Refs.Sum(key=>row.N("pending/"+key)))
                    throw new InvalidOperationException("Temporary market turnover does not reconcile with its received regional accounts");
                return reviewed;
            }

            private void DescribeMarket(string rid,string customer,Record offer)
            {
                if(!MarketRegisters)return;
                var row=result.State.Rows["market_register/"+rid];
                if(row.N("valid_until")>=input.Month)
                {
                    offer.Text["market_channel"]="licensed_market";offer.Text["market_controller"]=row.S("controller");
                    offer.Text["market_collector"]=row.S("collector");offer.Numbers["market_valid_until"]=row.N("valid_until");
                    offer.Refs.Add(row.S("license_basis"));return;
                }
                // An unlicensed temporary market is a finite emergency sale. A seller
                // sees a neighbour's past shortage; it cannot spend that neighbour's cash.
                var need=Offers(rid).FirstOrDefault(o=>o.Source=="region:"+customer &&
                    o.Values.N("food_need")>=Math.Max(2,o.Values.N("local_need")/2) && o.Values.N("buying_budget")>0);
                long stock=offer.N("grain");var a=input.Accounts[rid];
                bool willing=Enabled("temporary_markets_enabled") && need!=null && stock>0 && a.Shortfall==0;
                offer.Text["market_channel"]=willing?"temporary_market":"awaiting_market";
                offer.Numbers["grain"]=willing?Math.Min(4,Math.Min(stock,need.Values.N("food_need"))):0;
                if(willing)offer.Refs.Add(need.Id);
            }

            private long PortTurnover(string rid,Record old,Record row)
            {
                long sum=0;
                foreach(var o in input.Observations("region:"+rid,"merchant_payment_received"))
                {
                    var v=o.Values;string holder=v.S("merchant"),key="seen/port/"+holder;
                    if(o.SourceMonth>=input.Month || o.ReceivedMonth<=o.SourceMonth || o.ReceivedMonth>input.Month ||
                        v.S("origin")!=rid || v.S("destination")!=holder || !input.Opening.PrivateHolders.TryGetValue(holder,out var house) ||
                        house.Role!="port_merchants" || house.Region==rid || o.Source!="region:"+house.Region ||
                        v.N("grain")<=0 || v.N("silver")<=0 || v.Refs.Count==0 || o.SourceMonth<=old.N(key,-1))continue;
                    sum=checked(sum+v.N("silver"));row.Numbers[key]=o.SourceMonth;
                }
                return sum;
            }
        }
    }
}
