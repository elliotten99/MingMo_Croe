using System;
using System.Linq;
using MingMo.Core.Continuity;
using MingMo.Core.People.Decisions;

namespace MingMo.LabourChecks
{
    static class Program
    {
        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
        }

        static LabourPerson Person(string id, int slots = 15) => new LabourPerson {
            Id = id, Place = "home", FreeMask = slots, WillWork = true, MinimumWage = 2
        };

        static LabourOffer Canal(string who = "li", string job = "canal") => new LabourOffer {
            Job = job, Worker = who, Place = "across", WorkSlots = 3, TravelSlots = 1,
            Wage = 5, Fund = "works", ReceivedDay = 2
        };

        static LabourFund Fund(long cash = 5) => new LabourFund { Id = "works", Cash = cash };

        static DecisionPermission Right(string actor, string scope, string target) =>
            new DecisionPermission { ActorId = actor, Scope = scope, Id = actor + "/" + scope,
                FromDay = 3, ThroughDay = 4, TargetId = target };

        static void Care()
        {
            var worker = Person("li");
            var relief = Person("sun");
            var child = Person("child", 0);
            var people = new[] { worker, relief, child };
            var duty = new CareDuty { Carer = worker.Id, Recipient = child.Id, Place = child.Place,
                Replacement = relief.Id, Mask = 3 };
            LabourPlan Plan() => LabourPlanner.Plan(3, people, new[] { Canal() }, new[] { Fund() }, new[] { duty });
            void Remains(string reason)
            {
                var plan = Plan();
                Check(!plan.Choices.Single().Accepted && plan.Care.Single().Carer == "li" &&
                    plan.Care.Single().CoveredMask == 3, reason);
            }
            Remains("unconfirmed handover");
            duty.HandedOver = true;
            relief.FreeMask = 14;
            Remains("partial cover cannot replace a two-slot duty");
            relief.FreeMask = 15;
            relief.Place = "away";
            Remains("wrong place");
            relief.Place = "home";
            relief.ArrivedDay = 4;
            Remains("has not arrived");
            relief.ArrivedDay = 3;
            var covered = Plan();
            var shift = covered.Choices.Single();
            Check(shift.Accepted && shift.TravelMask == 1 && shift.WorkMask == 14 &&
                shift.Reserved == 5 && covered.Care.Single().Carer == "sun", "effective handover");
            worker.WillWork = false;
            Check(!Plan().Choices.Single().Accepted && worker.FreeMask == 15 && shift.Accepted,
                "handover releases time without compelling work or changing the first plan");

            var other = new CareDuty { Carer = "sun", Recipient = "other", Place = "home", Mask = 3 };
            var competing = LabourPlanner.Plan(3, people.Append(Person("other", 0)),
                new[] { Canal("sun"), Canal() }, new[] { Fund() }, new[] { duty, other });
            Check(competing.Care.All(c => c.UncoveredMask == 0) &&
                competing.Care.Single(c => c.Recipient == "child").Carer == "li" &&
                !competing.Choices.Any(c => c.Accepted), "prior duty wins over substitution");
            worker.WillWork = true;
            other.Carer = "li";
            var retained = LabourPlanner.Plan(3, people.Append(Person("other", 0)),
                new[] { Canal() }, new[] { Fund() }, new[] { duty, other });
            Check(!retained.Choices.Single().Accepted && retained.Care.All(c => c.CoveredMask == 3) &&
                retained.Care.Single(c => c.Recipient == "other").Carer == "li",
                "a handover may not release an overlapping commitment");
            other.Carer = "missing";
            other.Replacement = "sun";
            other.HandedOver = true;
            var limited = LabourPlanner.Plan(3, people.Append(Person("other", 0)),
                new[] { Canal("sun") }, new[] { Fund() }, new[] { duty, other });
            Check(!limited.Choices.Single().Accepted && limited.Care.Count(c => c.Carer == "sun") == 1 &&
                limited.Care.Single(c => c.Recipient == "other").UncoveredMask == 3,
                "one relief worker cannot cover two people or work at the same time");
            duty.HandedOver = false;
            worker.Place = "away";
            Check(!Plan().Choices.Single().Accepted && Plan().Care.Single().CoveredMask == 0,
                "departing without handover does not discharge a duty");
            worker.Place = "home";
            child.Place = "away";
            Check(Plan().Care.Single().CoveredMask == 0, "no fictitious care after migration");
        }

        static void ArrivalAndProof()
        {
            var worker = Person("li");
            var offer = Canal();
            LabourChoice Decide() => LabourPlanner.Plan(3, new[] { worker }, new[] { offer },
                new[] { Fund() }).Choices.Single();
            worker.ArrivedDay = 4;
            Check(!Decide().Accepted, "no work before arrival");
            worker.ArrivedDay = 3;
            Check(Decide().Accepted, "migrant can take ordinary first job without pay history");
            offer.ReceivedDay = 4;
            Check(!Decide().Accepted, "future invitation");
            offer.ReceivedDay = 0;
            Check(!Decide().Accepted, "missing receipt");
            offer.ReceivedDay = 3;
            offer.RequiredScope = "trial";
            Check(!Decide().Accepted, "restricted job");
            offer.Proof = Right("li", "trial", "canal");
            Check(Decide().Accepted, "trial permitted");
            offer.Proof.ActorId = "sun";
            Check(!Decide().Accepted, "cannot borrow another applicant's proof");
            offer.Proof.ActorId = "li";
            offer.Proof.ThroughDay = 2;
            Check(!Decide().Accepted, "expired proof");
            offer.Proof = Right("li", "trial", "field");
            Check(!Decide().Accepted, "wrong work");
            offer.RequiredScope = "";
            offer.Proof = null;
            offer.Receipt = new DecisionNotice { Id = "letter", Source = "works", Topic = WageWorkDecision.OfferTopic,
                SubjectId = "canal", SentDay = 2, ReceivedDay = 3, ThroughDay = 3,
                Recipient = "person:sun", Status = "received" };
            Check(!Decide().Accepted, "wrong addressee");
            offer.Receipt.Recipient = "person:li";
            Check(Decide().Accepted, "personally received");
            offer.TravelSlots = 0;
            Check(!Decide().Accepted, "no teleport");
            offer.TravelSlots = 1;
            worker.FreeMask = 0b11011;
            Check(!Decide().Accepted, "fragmented time");
            worker.FreeMask = 0b11111;
            offer.ShiftMask = 0b11100;
            Check(Decide().WorkMask == 28 && Decide().TravelMask == 2, "work window and journey");
        }

        static void Windows()
        {
            var worker = Person("li");
            var offer = Canal();
            offer.Place = "home";
            var people = new[] { worker };
            var terms = new[] { offer };
            var accounts = new[] { Fund() };
            LabourChoice Shift() => LabourPlanner.Plan(3, people, terms, accounts).Choices.Single();
            // Independent slot-by-slot comparison, including fragmented calendars.
            for (worker.FreeMask = 0; worker.FreeMask < 64; worker.FreeMask++)
            for (offer.TravelSlots = 0; offer.TravelSlots <= 2; offer.TravelSlots++)
            for (offer.WorkSlots = 1; offer.WorkSlots <= 6; offer.WorkSlots++)
            {
                bool feasible = false;
                for (int start = 0; start + offer.WorkSlots + offer.TravelSlots <= 6; start++)
                {
                    bool clear = true;
                    for (int i = 0; i < offer.WorkSlots + offer.TravelSlots; i++)
                        if ((worker.FreeMask & (1 << (start + i))) == 0) clear = false;
                    if (clear) feasible = true;
                }
                var result = Shift();
                Check(result.Accepted == feasible && (result.WorkMask & result.TravelMask) == 0 &&
                    ((result.WorkMask | result.TravelMask) & ~worker.FreeMask) == 0,
                    "exhaustive six-slot allocation");
            }
            worker.FreeMask = int.MaxValue;
            offer.WorkSlots = 30;
            offer.TravelSlots = 1;
            Check(Shift().WorkMask == int.MaxValue - 1, "last usable slot");
            offer.WorkSlots = int.MaxValue;
            Check(!Shift().Accepted, "unrepresentable window");
        }

        static void Competition()
        {
            var people = new[] { Person("sun"), Person("li") };
            var field = Canal("li", "field");
            field.Place = "home";
            field.TravelSlots = 0;
            field.Wage = 4;
            var offers = new[] { Canal("sun"), field, Canal() };
            var fund = Fund(12);
            fund.Frozen = 4;
            fund.Due = 3;
            fund.Reserve = 2;
            LabourPlan Plan() => LabourPlanner.Plan(3, people, offers, new[] { fund });
            Check(!Plan().Choices.Any(c => c.Accepted), "only three silver free");
            fund.Cash += 5;
            Check(Plan().Choices.Sum(c => c.Reserved) == 5, "one till shared by competing hires");
            fund.Cash++;
            offers[2].Cost = 2;
            var plan = Plan();
            Check(plan.Choices.Single(c => c.Accepted && c.Worker == "li").Job == "field" &&
                plan.Choices.Single(c => c.Accepted && c.Worker == "sun").Job == "canal",
                "net return, overlapping job and fallback");
            static string Signature(LabourPlan p) => string.Join("|", p.Choices.Select(c =>
                $"{c.Worker}/{c.Job}/{c.Reason}/{c.Reserved}/{c.WorkMask}"));
            Check(Signature(plan) == Signature(LabourPlanner.Plan(3, people.Reverse(),
                offers.Reverse(), new[] { fund })), "order independent");
            offers[0].Open = false;
            Check(Plan().Choices.Count(c => c.Accepted) == 1, "employer can withdraw");
            try
            {
                LabourPlanner.Plan(3, people, offers, new[] { fund, fund });
                throw new InvalidOperationException("duplicate account");
            }
            catch (ArgumentException) { }
        }

        static void Payroll()
        {
            var offer = Canal();
            var people = new[] { Person("li") };
            LabourChoice Decide() => LabourPlanner.Plan(3, people, new[] { offer },
                new[] { Fund() }).Choices.Single();
            var shift = Decide();
            var actual = new LabourCompletion { Worker = "li", Job = "canal", Place = "across",
                WorkDay = 3, TravelMask = 1, WorkMask = 14, Fund = "works", PaymentDay = 3,
                Payee = "li", Received = 5 };
            LabourSettlement Pay() => LabourPlanner.Settle(shift, actual);
            Check(Pay().Due == 0, "accepting alone earns nothing");
            actual.Inspection = Right("clerk", LabourPlanner.Inspect, "canal");
            actual.WorkMask = 6;
            Check(Pay().Due == 0, "incomplete fixed shift");
            actual.WorkMask = 14;
            actual.TravelMask = 0;
            Check(Pay().Due == 0, "no arrival");
            actual.TravelMask = 1;
            actual.Payment = Right("clerk", "register", "works");
            Check(Pay().Due == 5 && Pay().Paid == 0 && Pay().Arrears == 5, "registration cannot pay");
            actual.Payment = Right("clerk", LabourPlanner.Pay, "works");
            actual.Payee = "kin";
            Check(Pay().Paid == 0, "no implicit family collection");
            actual.Collection = Right("kin", LabourPlanner.Collect, "li");
            actual.Collection.ThroughDay = 2;
            Check(Pay().Paid == 0, "expired collection");
            actual.Collection.ThroughDay = 4;
            actual.Payment.TargetId = "other";
            Check(Pay().Paid == 0, "wrong payroll fund");
            actual.Payment.TargetId = "works";
            actual.PaymentDay = 2;
            Check(Pay().Paid == 0, "no payment before work");
            actual.PaymentDay = 3;
            actual.Received = 6;
            Check(Pay().Paid == 0 && Pay().Held == 5, "no overdraft");
            actual.Received = 1;
            var first = Pay();
            Check(first.Paid == 1 && first.Arrears == 4 && first.Held == 4, "actual collection only");
            offer.KnownArrears = first.Arrears;
            Check(!Decide().Accepted, "arrears discourage next offer");
            actual.PaidBefore = 1;
            actual.Received = 4;
            actual.PaymentDay = 4;
            var second = Pay();
            Check(second.Paid == 4 && second.Arrears == 0 && second.Held == 0, "later payment");
            offer.KnownArrears = second.Arrears;
            Check(Decide().Accepted, "renewed willingness after payment");
            actual.PaidBefore = 5;
            Check(Pay().Paid == 0, "no duplicate wage");
            actual.PaidBefore = 0;
            offer.MinimumAdvance = 2;
            var credit = LabourPlanner.Plan(3, people, new[] { offer }, new[] { Fund(2) }).Choices.Single();
            actual.Received = 2;
            var payment = LabourPlanner.Settle(credit, actual);
            Check(payment.Due == 5 && payment.Paid == 2 && payment.Arrears == 3 && payment.Held == 0,
                "agreed credit cannot be spent as cash");
            actual.Worker = "sun";
            Check(Pay().Due == 0, "another worker's performance");
        }

        static void Main()
        {
            Care();
            ArrivalAndProof();
            Windows();
            Competition();
            Payroll();
            Console.WriteLine("PASS: care, time, first work, authority, competing funds and wage feedback");
        }
    }
}
