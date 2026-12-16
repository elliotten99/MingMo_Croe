using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MingMo.Core.Continuity
{
    // Only for a journey without any age manifest. Different regional age
    // margins can put a previously restricted adult in a provisional arrival
    // cohort. They can rest at home but cannot take an adult service place.
    internal static partial class HealthClock
    {
        internal const string Held = "health_age/";
        internal static long Burden(Record r) => checked(r.N("health_light") + r.N("health_waiting"));

        // Split a travelling or held history at an age boundary. Only the
        // journey adds unavailable days. A residence check never resets onset.
        private static void Move(Record from, Record to, long count, int away = 0)
        {
            if (count == 0) return;
            foreach (var c in TreatmentClock.Cases(from, "health/case/", from.N("sent_day")).ToArray())
            {
                long part = Math.Min(count, c.Count);
                string key = "health/case/" + c.Key;
                if (part == c.Count) from.Numbers.Remove(key);
                else Add(from, key, -part);
                Add(from, "health_waiting", -part);
                Add(from, "health_shifts", -part * c.Done);
                if (to != null)
                {
                    Add(to, "health/case/" + TreatmentClock.Key(c.Day, c.Done, c.Kind, checked(c.Away + away)), part);
                    Add(to, "health_waiting", part);
                    Add(to, "health_shifts", part * c.Done);
                }
                if ((count -= part) == 0) return;
            }
            for (int i = 1; i <= LightDays && count > 0; i++)
            {
                string key = "health/" + Light(i);
                long part = Math.Min(count, from.N(key));
                Add(from, key, -part);
                Add(from, "health_light", -part);
                if (to != null)
                {
                    Add(to, key, part);
                    Add(to, "health_light", part);
                }
                count -= part;
            }
            if (count != 0) throw new InvalidDataException("Not enough provisional age records");
        }

        internal static void AdmitUnknown(Record r, Record queue, Record ticket, Record hold, long confirmed)
        {
            var part = EnvironmentRules.CloneRecord(ticket);
            long waiting = Burden(part) - confirmed;
            if (waiting > 0)
            {
                int journey = checked((int)(r.N("day") - ticket.N("sent_day")));
                Move(part, hold, waiting, journey);
                Add(r, "provisional_in", waiting);
            }
            Receive(r, queue, part);
        }

        internal static void RestAtHome(Record h, Record r)
        {
            long day = r.N("day");
            long released = h.N("health/" + Light(1));
            Add(r, "provisional_released", released);
            Add(h, "health_light", -released);
            for (int i = 1; i < LightDays; i++)
                h.Numbers["health/" + Light(i)] = h.N("health/" + Light(i + 1));
            h.Numbers["health/" + Light(LightDays)] = 0;
            foreach (var c in TreatmentClock.Cases(h, "health/case/", day).ToArray())
            {
                if (day - c.Day - c.Away + c.Done < RestDays) continue;
                h.Numbers.Remove("health/case/" + c.Key);
                Add(h, "health_waiting", -c.Count);
                Add(h, "health_shifts", -c.Count * c.Done);
                Add(h, "health_light", c.Count);
                Add(h, "health/" + Light(LightDays), c.Count);
                Add(r, "provisional_rested", c.Count);
            }
            h.Numbers["sent_day"] = h.Numbers["arrived_day"] = day;
        }

        internal static void ReduceHold(Record h, Record r, long lost, long moved, IEnumerable<Record> tickets)
        {
            long deaths = Math.Min(lost, Burden(h));
            Move(h, null, deaths);
            Add(r, "provisional_lost", deaths);
            long outflow = Math.Min(moved, Burden(h));
            if (outflow == 0) return;
            foreach (var ticket in tickets)
            {
                long room = ticket.N("nutrition_people") - ticket.N("health_adults") - ticket.N("health_provisional");
                long part = Math.Min(outflow, room);
                Move(h, ticket, part);
                Add(ticket, "health_provisional", part);
                Add(r, "provisional_out", part);
                if ((outflow -= part) == 0) return;
            }
            throw new InvalidDataException("Unverified transfer exceeds passenger places");
        }
    }
}
