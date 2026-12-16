using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MingMo.Core;
using MingMo.Core.People.Livelihood;

internal static class OrdinaryRentReceiptChecks
{
    const string District="nanjing", Head="private:nanjing:land_head", Title="private:nanjing:land_title";
    const string First=District+"/holding/harvest/5/tier2", Next=District+"/holding/harvest/10/tier2";
    static int checks;
    static void Check(bool condition,string reason)
    {
        if(!condition)throw new InvalidOperationException(reason);
        checks++;
    }

    static Observation Rent(WorldState state,string claim) =>
        state.SignalPools.Values.Single(n=>n.Topic=="rent_settled" && n.Values.S("obligation_id")==claim);

    static IEnumerable<Observation> Terms(WorldState state,int month) =>
        state.SignalPools.Values.Where(n=>n.Topic=="credit_terms" && n.SourceMonth==month &&
            n.Values.S("facility")=="rent_funded_seasonal_working_capital" && n.Values.S("lender")==Title &&
            n.Values.S("borrower")==District);

    static long AllSilver(WorldState state) =>
        state.Accounts.Values.Sum(a=>a.Silver)+state.FlowPools.Values.Where(p=>p.Status=="in_transit").Sum(p=>p.Silver);

    internal static void Run(string output)
    {
        var world=Game.OpenNew(new WorldOptions {StartYear=1640,Seed=0,HistoryEnabled=false});
        long total=AllSilver(world.State);
        world.AdvanceTo(210);
        var before=world.State;
        string checkpoint=world.Save();
        var options=WorldSave.ReadOptions(checkpoint);
        var opening=Geography.Create(options);
        var holder=opening.PrivateHolders[Title];
        Check(Game.ReadBaseline(options)==Game.CurrentBaseline &&
            !options.Parameters.Keys.Any(key=>key.StartsWith("controlled_title_",StringComparison.Ordinal)),
            "Expected a current ordinary opening without a personal title instrument.");
        var harvest=before.Batches[5].Land[District];
        var claim=before.RentClaims[First];
        var first=Rent(before,First);
        var payment=before.FlowPools[first.Values.Refs.Single()];
        Check(harvest.S("title_owner")==Title && harvest.S("operating_holder")==Head &&
            claim.Payer==Head && claim.Payee==Title && claim.Assessed==2 && claim.Paid==2 && claim.InPayment==0,
            "The two original rights and the generated second-tier harvest receivable did not reconcile.");
        Check(payment.Origin==Head && payment.Destination==Title && payment.Kind=="rent" && payment.Basis==First &&
            payment.StartMonth==6 && payment.SettledMonth==7 && payment.Silver==2 && payment.Status=="settled" &&
            before.Batches[7].SettledFlows.Contains(payment.Id),"Expected actual cash from the operating holder to the original title holder.");
        Check(first.Status=="pending" && first.SourceMonth==7 && first.DueMonth==8 &&
            !before.Known.Values.Any(n=>n.Id==first.Id) && before.Accounts[Title].Silver==2,
            "Receipt custody and actual payment did not separate at the fork.");
        var held=Game.Restore(checkpoint);
        Check(held.Save()==checkpoint,"The held arm did not start from exactly the same native checkpoint.");
        held.WithholdStatistic(first.Id,"test/withhold-original-private-rent-receipt");

        var rows=new List<string>{"arm\tmonth\tholder\tright_version\tpurse\tpaid_on_first_claim\tfirst_notice\tterms_issued\tlimit\tfunding_receipt\trequests_for_holder\tloan_sent\tloan_received"};
        foreach(var arm in new[]{world,held})
        {
            bool observed=arm==world;
            for(int m=7;m<=15;m++)
            {
                arm.AdvanceTo(m*30);var state=arm.State;
                var rent=Rent(state,First);var terms=Terms(state,m).ToArray();
                var requests=state.SignalPools.Values.Count(n=>n.Topic=="credit_request" &&
                    n.Values.S("lender")==Title && n.SourceMonth==m);
                var loans=state.FlowPools.Values.Where(p=>p.Kind=="loan" && p.Origin==Title).ToArray();
                var parcel=state.Domains["land"].Rows["parcel/"+District+"/holding"];
                Check(AllSilver(state)==total && state.RentClaims[First].Paid==2 &&
                    state.FlowPools[payment.Id].Status=="settled" && parcel.S("title_owner")==Title &&
                    parcel.N("right_version")==harvest.N("right_version"),
                    "A message changed the settled first rent, original title or the conserved silver.");
                Check(requests==0 && loans.Length==0,"Expected the regional borrower to leave the quoted private facility unused in this window.");
                if(m==8)
                {
                    var operatingRent=Rent(state,District+"/holding/harvest/5/tier1");
                    Check(operatingRent.Values.S("payee")==Head && operatingRent.Status=="received" &&
                        state.Batches[8].ReachedStatistics.Contains(operatingRent.Id),"The single cutoff affected a different payee at the same address.");
                    Check(rent.Status==(observed?"received":"withheld") && state.Batches[m].ReachedStatistics.Contains(rent.Id)==observed &&
                        state.Accounts[Title].Silver==2 && terms.Length==0,"The recipient chose before reading the evidence.");
                }
                if(m==9)
                {
                    Check(terms.Length==(observed?1:0) && terms.All(n=>n.Values.N("limit")==1 &&
                        n.Values.Refs.Contains(first.Id) && n.Source=="region:"+District && n.Recipient==n.Source) &&
                        state.Accounts[Title].Silver==2,"The legal regional terms failed to depend on the holder's own received payment.");
                    var paid=TenureRent.ReadOwnReceipt(holder,state.Accounts[Title],state.RentClaims[First],state.FlowPools[payment.Id],rent,m);
                    Check((paid!=null)==observed && (paid==null || paid.SilverAlreadyCredited==2),
                        "The private holder gained or lost reported purchasing power without its own delivered receipt.");
                    var head=opening.PrivateHolders[Head];
                    Check(TenureRent.ReadOwnReceipt(head,state.Accounts[Head],state.RentClaims[First],state.FlowPools[payment.Id],rent,m)==null,
                        "The operating holder appropriated the separate title holder's receipt.");
                }
                if(m==11 && observed)
                {
                    var quoted=Terms(state,9).Single();
                    var paid=TenureRent.ReadOwnReceipt(holder,state.Accounts[Title],state.RentClaims[First],state.FlowPools[payment.Id],rent,m);
                    var choice=RentCredit.ReadTerms(opening,holder,state.Accounts[Title],paid,quoted,1640,m);
                    Check(quoted.ReceivedMonth==10 && choice!=null && choice.Limit==1 && choice.RentReceipt==first.Id,
                        "The borrower's delivered terms did not reconcile to the same funded private choice.");
                }
                if(m==14)
                {
                    var later=Rent(state,Next);
                    Check(later.Status=="received" && later.ReceivedMonth==13 && terms.Length==1 && terms[0].Values.N("limit")==(observed?3:2) &&
                        state.Accounts[Title].Silver==4 && terms[0].Values.Refs.Contains(later.Id) &&
                        (observed || !terms[0].Values.Refs.Contains(first.Id)),
                        "A later independently settled rent was ignored, or the withheld source was reused.");
                }
                rows.Add(string.Join("\t",observed?"received":"held",m,Title,parcel.N("right_version"),state.Accounts[Title].Silver,
                    state.RentClaims[First].Paid,rent.Status,terms.Length,terms.Sum(n=>n.Values.N("limit")),
                    string.Join(",",terms.SelectMany(n=>n.Values.Refs)),requests,
                    loans.Where(p=>p.StartMonth==m).Sum(p=>p.Silver),loans.Where(p=>p.SettledMonth==m).Sum(p=>p.Silver)));
            }
        }
        if(output!=null)
        {
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output,"common-M7.mms"),checkpoint);
            File.WriteAllLines(Path.Combine(output,"holder-results.tsv"),rows);
            File.WriteAllLines(Path.Combine(output,"original-ids.txt"),new[]{First,payment.Id,first.Id,Next});
        }
        Console.WriteLine(string.Join("\n",rows));
        Console.WriteLine($"PASS {checks} ordinary rent receipt checks, conserved silver={total}.");
    }
}
