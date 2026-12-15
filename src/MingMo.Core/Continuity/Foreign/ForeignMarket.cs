using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // A finite opening mandate and standing quotations at the buyer's desk.
    // Each foreign merchant has a disjoint consignment at an existing node.
    // No production, fleet, or society beyond the handover is inferred.
    internal static class ForeignMarket
    {
        internal const string Option = "v5/foreign", Prefix = "foreign/", Desk = Prefix+"desk",
            Quote = Prefix+"quote/", Depot = Prefix+"depot/", Order = Prefix+"order/";

        internal static bool Open(WorldOptions options, Opening opening, DomainState frame)
        {
            var partners = options.Parameters.Where(x => x.Key.StartsWith(Option+"/",StringComparison.Ordinal)).ToArray();
            if (!options.Parameters.TryGetValue(Option,out var mandate) && partners.Length==0) return false;
            if (partners.Length==0 || mandate==null || mandate.Text.Count!=2 || mandate.Numbers.Count!=3 ||
                mandate.Refs.Count!=0 || mandate.S("basis")!="synthetic_consignment" ||
                !opening.Regions.ContainsKey(mandate.S("buyer")) || mandate.N("first_day")<31 ||
                mandate.N("first_day")>int.MaxValue || mandate.N("units")<1 || mandate.N("units")>int.MaxValue ||
                mandate.N("budget")<1)
                throw new ArgumentException("Invalid opening cloth mandate");
            frame.Rows.Add(Desk,WorldSave.Copy(mandate));
            foreach (var pair in partners)
            {
                string id = pair.Key.Substring(Option.Length+1);
                var terms = pair.Value;
                if (string.IsNullOrWhiteSpace(id) || id.Contains("/") || terms==null ||
                    terms.Numbers.Count!=4 || terms.Text.Count!=3 || terms.Refs.Count!=0 ||
                    terms.N("stock",-1)<0 || terms.N("stock")>int.MaxValue ||
                    terms.N("ask")<=0 || terms.N("ask")>int.MaxValue ||
                    terms.N("local_need",-1)<0 || terms.N("local_need")>int.MaxValue ||
                    terms.N("local_value",-1)<0 || string.IsNullOrWhiteSpace(terms.S("local_use")) ||
                    !opening.Routes.TryGetValue(terms.S("out"),out var outward) ||
                    !opening.Routes.TryGetValue(terms.S("back"),out var back) ||
                    outward.Origin!=mandate.S("buyer") || outward.Destination!=back.Origin ||
                    back.Destination!=outward.Origin || id!=back.Origin &&
                    (!opening.PrivateHolders.TryGetValue(id,out var seller) || seller.Region!=back.Origin ||
                        seller.Role!="port_merchants"))
                    throw new ArgumentException("Invalid boundary consignment "+pair.Key);
                long fee = 1+(back.TravelDays-1)/7;
                frame.Rows.Add(Quote+id,new Record {
                    Text={["partner"]=id,["out"]=outward.Id,["back"]=back.Id,["station"]=back.Origin,
                        ["transport"]=back.S("route_transport_class")},
                    Numbers={["ask"]=terms.N("ask"),["fee"]=fee,["total"]=terms.N("ask")+fee}
                });
                frame.Rows.Add(Depot+id,new Record {
                    Text={["partner"]=id,["local_use"]=terms.S("local_use"),["station"]=back.Origin},
                    Numbers={["stock"]=terms.N("stock"),["opening_stock"]=terms.N("stock"),
                        ["local_need"]=terms.N("local_need"),["local_value"]=terms.N("local_value")}
                });
            }
            return true;
        }

        // No access to a depot, unanswered letter, or remote purse here.
        internal static IEnumerable<Record> Candidates(Record desk, long cash, IEnumerable<Record> quotes)
        {
            long limit = Math.Min(cash,desk.N("budget")-desk.N("spent"));
            return quotes.Where(q=>desk.N("declined/"+q.S("partner"))==0 && q.N("total")<=limit)
                .OrderBy(q=>q.N("total")).ThenBy(q=>q.S("partner"),StringComparer.Ordinal);
        }

        // The partner has one open credit slot. The last contested piece
        // can instead be assigned to a named local use, with no silver flow.
        internal static string Decide(Record depot, Record order)
        {
            if (depot.N("stock")==0) return "empty";
            if (depot.N("outstanding")>0) return "awaiting_payment";
            if (depot.N("stock")<=depot.N("local_need")-depot.N("allocated")-depot.N("displaced"))
            {
                order.Text["competing_use"]=depot.S("local_use");
                if (depot.N("local_value")>=order.N("ask")) return "local";
                order.Text["displaced"]=depot.S("local_use");
            }
            return "ship";
        }
    }
}
