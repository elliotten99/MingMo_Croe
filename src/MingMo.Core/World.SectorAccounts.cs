using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MingMo.Core
{
    public sealed partial class World
    {
        private static readonly HashSet<string> SectorGoods=new HashSet<string>(new[]{
            "salt","iron_tools","timber","medicine","fish","livestock","ore"},StringComparer.Ordinal);

        private static void ValidateGoods(SortedDictionary<string,long> items)
        {
            if(items==null||items.Any(x=>!SectorGoods.Contains(x.Key)||x.Value<0))
                throw new InvalidOperationException("Unknown or negative regional stock");
        }

        private static long Units(SortedDictionary<string,long> items,string good)
        {return items.TryGetValue(good,out long value)?value:0;}

        private static void PostSectors(Account a,IndustrySettlement unit,IEnumerable<Fact> deliveries)
        {
            ValidateGoods(unit.SectorProduced);ValidateGoods(unit.SectorUsed);ValidateGoods(unit.FoodInputs);
            if(unit.SectorProduced.Values.Sum()>unit.SectorWorkers||unit.FoodDelivered<0||
                unit.FoodInputs.Any(q=>(q.Key!="fish"&&q.Key!="livestock")||q.Value>Units(unit.SectorUsed,q.Key))||
                unit.FoodInputs.Values.Sum()!=unit.FoodDelivered)
                throw new InvalidOperationException("Food or goods exceed actual inputs and person-months");
            var issued=new Record();
            foreach(var d in deliveries)
                foreach(string k in new[]{"medicine","tools","building_material"})
                {
                    long count=d.N(k);
                    if(count<0)throw new InvalidOperationException("Negative supply delivery");
                    Add(issued,k,count);
                }
            long tools=Units(unit.SectorProduced,"iron_tools");
            if(issued.N("medicine")>Units(unit.SectorUsed,"medicine")||issued.N("tools")>Units(unit.SectorUsed,"iron_tools")||
                checked(issued.N("building_material")+tools)>Units(unit.SectorUsed,"timber")||tools>Units(unit.SectorUsed,"ore"))
                throw new InvalidOperationException("An issued good or workshop input was not paid out of stock");
            foreach(string k in unit.SectorUsed.Keys.Concat(unit.SectorProduced.Keys).Distinct(StringComparer.Ordinal))
            {
                long old=Units(a.SectorStock,k),used=Units(unit.SectorUsed,k);
                if(used>old)throw new InvalidOperationException("The workshop cannot spend this period's new goods");
                a.SectorStock[k]=checked(old-used+Units(unit.SectorProduced,k));
            }
            a.Grain=checked(a.Grain+unit.FoodDelivered);a.Produced=checked(a.Produced+unit.FoodDelivered);
            a.IndustryFoodProduced=checked(a.IndustryFoodProduced+unit.FoodDelivered);
            a.CareMedicine=checked(a.CareMedicine+issued.N("medicine"));
        }

        private bool PortMerchant(string id)
        {return opening.PrivateHolders.TryGetValue(id,out var h)&&h.Role=="port_merchants";}

        private bool AllowQuotedTrade(WorldState draft,Claim c,Dictionary<string,long> limits)
        {
            var p=c.Order;
            bool merchant=PortMerchant(p.Origin), community=p.Purpose=="community_exchange";
            if(!(merchant || opening.Regions.ContainsKey(p.Origin)) ||
               !(opening.Regions.ContainsKey(p.Destination) || !merchant && !community && PortMerchant(p.Destination)))return false;
            string from=draft.Accounts[p.Origin].Location,to=draft.Accounts[p.Destination].Location;
            var quote=Received(p.Authorization,merchant?"port_market_offer":"regional_offer","region:"+to,state.Month+1);
            if(from==to || quote==null || quote.Source!="region:"+from ||
               merchant && (community || quote.Values.S("merchant")!=p.Origin))return false;
            long price=community?1:quote.Values.N("unit_price");
            if(price<=0 || (BigInteger)p.Grain*price!=p.Silver)return false;
            // One physical ceiling covers both prices and every buyer using this delivery.
            var prior=state.FlowPools.Values.Where(x=>x.Kind=="trade" && x.Authorization==quote.Id);
            c.GrainOffer=Key("grain_quote",quote.Id);
            if(!limits.ContainsKey(c.GrainOffer))limits[c.GrainOffer]=quote.Values.N("grain")-prior.Sum(x=>x.Grain);
            if(community)
            {
                if(quote.Values.S("arrival_source").Length==0 || p.Route.Count!=1)return false;
                Limit(c,limits,Key("community",quote.Id),quote.Values.N("community_grain")-
                    prior.Where(x=>x.Purpose=="community_exchange").Sum(x=>x.Grain));
            }
            return limits[c.GrainOffer]>0;
        }

        private bool AllowMerchantTrade(WorldState draft,Claim c,Dictionary<string,long> limits)
        {
            var p=c.Order;bool seller=PortMerchant(p.Origin),buyer=PortMerchant(p.Destination);
            if(seller==buyer||!opening.Regions.ContainsKey(seller?p.Destination:p.Origin))return false;
            string from=draft.Accounts[p.Origin].Location,to=draft.Accounts[p.Destination].Location;
            var quote=Received(p.Authorization,seller?"port_market_offer":"regional_offer","region:"+to,state.Month+1);
            if(from==to||quote==null||quote.Source!="region:"+from||quote.Values.N("unit_price")<=0||
                (BigInteger)p.Grain*quote.Values.N("unit_price")!=p.Silver||
                seller&&quote.Values.S("merchant")!=p.Origin)return false;
            long remaining=quote.Values.N("grain");
            var prior=state.FlowPools.Values.Where(x=>x.Kind=="trade"&&x.Authorization==p.Authorization);
            foreach(var shipped in prior)remaining=checked(remaining-shipped.Grain);
            if(remaining<=0)return false;
            long cap=(long)BigInteger.Min(long.MaxValue,(BigInteger)remaining*quote.Values.N("unit_price"));
            Limit(c,limits,Key("merchant_quote",quote.Id),cap);return true;
        }
    }
}
