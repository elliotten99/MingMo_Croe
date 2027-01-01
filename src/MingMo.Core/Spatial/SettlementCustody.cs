using System;
using System.Collections.Generic;
using System.Linq;

namespace MingMo.Core.Spatial
{
    // Detached index. Counts represent links to native records, never spendable
    // balances. Each record has a single key even when both ends share a group.
    internal static class SettlementCustody
    {
        internal static void Project(DomainState result, WorldState state, Opening opening,
            IReadOnlyDictionary<string, string> memberships, DomainState time)
        {
            if (!state.Domains.TryGetValue("day_frame", out var frame) ||
                !time.Rows.TryGetValue("clock", out var clock) || clock.N("closed_day", -1) != state.Day ||
                clock.N("closed_month", -1) != state.Month)
                throw new InvalidOperationException("Custody requires the matching continuous World read.");
            var header = result.Row("custody/index");
            header.Text["basis"] = "native_records_only";
            header.Numbers["now"] = clock.N("now");
            header.Numbers["closed_day"] = state.Day;
            header.Numbers["open_day"] = clock.N("open_day");
            header.Text["mode"] = clock.S("mode");
            var unknown = result.Row("custody/unassigned");
            unknown.Text["basis"] = "missing_role_location_or_membership";
            var linked = new HashSet<string>(StringComparer.Ordinal);

            Record Add(string type, string id)
            {
                string key = "custody/" + type + "/" + id;
                var row = new Record();
                result.Rows.Add(key, row);
                row.Text["id"] = id;
                row.Text["kind"] = type;
                header.Refs.Add(key);
                header.Numbers[type] = checked(header.N(type) + 1);
                linked.Clear();
                return row;
            }

            // Owner and issuing place have different meanings. Endpoints carry
            // their role and original ID even if a host cannot assign a group.
            void Link(Record row, string role, string id)
            {
                string key = "custody/" + row.S("kind") + "/" + row.S("id");
                row.Text[role] = id;
                string region = state.Accounts.TryGetValue(id, out var a) ? a.Location : id;
                if (!opening.Regions.ContainsKey(region) || !memberships.TryGetValue(region, out var group) ||
                    !result.Rows.TryGetValue(group, out var holder))
                {
                    row.Text[role + "_group"] = "custody/unassigned";
                    if (linked.Add("custody/unassigned")) unknown.Refs.Add(key);
                    return;
                }
                row.Text[role + "_region"] = "region/" + region;
                row.Text[role + "_group"] = group;
                if (linked.Add(group))
                {
                    holder.Refs.Add(key);
                    holder.Numbers["custody_count"] = checked(holder.N("custody_count") + 1);
                }
            }

            foreach (var entry in state.Accounts)
            {
                if (opening.Regions.ContainsKey(entry.Key)) continue;
                var a = entry.Value;
                bool treasury = entry.Key == "treasury:" + a.Polity && opening.Polities.ContainsKey(a.Polity);
                var row = Add("account", entry.Key);
                row.Text["account_type"] = treasury ? "treasury" :
                    opening.PrivateHolders.ContainsKey(entry.Key) ? "private" : a.S("account_type", "other");
                row.Text["polity"] = a.Polity;
                row.Text["location"] = a.Location;
                Link(row, "issuer", entry.Key);
                if (a.S("custody_status") != "")
                {
                    row.Text["custody_status"] = a.S("custody_status");
                    row.Text["custody_journey"] = a.S("custody_journey");
                    row.Text["custody_receipt"] = a.S("custody_receipt");
                    if (a.S("custody_status") == "resident") Link(row, "custodian", a.S("custody_region"));
                }
            }
            foreach (var entry in state.Assets)
            {
                var asset = entry.Value;
                var row = Add("asset", entry.Key);
                Link(row, "site", asset.Region);
                row.Text["family"] = asset.Family;
                row.Text["basis"] = asset.Basis;
                row.Text["unit"] = asset.Unit;
            }
            foreach (var entry in state.AssetProjects)
            {
                var project = entry.Value;
                var row = Add("project", entry.Key);
                Link(row, "site", project.Region);
                row.Text["controller"] = project.Controller;
                row.Text["family"] = project.Family;
                row.Text["operation"] = project.Operation;
            }
            if (state.Domains.TryGetValue("land", out var land))
            foreach (var pair in land.Rows.Where(p => p.Key.StartsWith("parcel/", StringComparison.Ordinal)))
            {
                var parcel = pair.Value;
                var row = Add("parcel", pair.Key);
                row.Text["parcel_id"] = parcel.S("parcel_id");
                Link(row, "site", parcel.S("region"));
                Link(row, "title_owner", parcel.S("title_owner"));
                Link(row, "operating_holder", parcel.S("operating_holder"));
                Link(row, "cultivator", parcel.S("cultivator"));
                Select(parcel, row, "right_version", "operating_version", "operating_expires");
            }
            foreach (var entry in state.Credits)
            {
                var claim = entry.Value;
                var row = Add("credit", entry.Key);
                Link(row, "lender", claim.Lender);
                Link(row, "borrower", claim.Borrower);
                row.Text["request"] = claim.Request;
                row.Text["purpose"] = claim.Purpose;
                row.Numbers["due_month"] = claim.DueMonth;
                row.Numbers["in_repayment"] = claim.InRepayment;
                row.Numbers["still_due"] = checked(claim.Principal - claim.Repaid - claim.InRepayment);
            }
            foreach (var entry in state.RentClaims)
            {
                var rent = entry.Value;
                var row = Add("rent", entry.Key);
                Link(row, "site", rent.Region);
                Link(row, "payer", rent.Payer);
                Link(row, "payee", rent.Payee);
                row.Numbers["due_month"] = rent.DueMonth;
                row.Numbers["in_payment"] = rent.InPayment;
                row.Numbers["still_due"] = checked(rent.Assessed - rent.Paid - rent.InPayment);
            }
            foreach (var entry in state.ServiceAccounts)
            {
                var service = entry.Value;
                var row = Add("service", entry.Key);
                Link(row, "site", service.Region);
                Link(row, "target", service.Target);
                row.Text["polity"] = service.Polity;
                row.Text["status"] = service.Status;
                row.Text["transit_pool"] = service.TransitPool;
                row.Text["renewal_of"] = service.RenewalOf;
                row.Text["renewed_by"] = service.RenewedBy;
            }
            // The closed frame records past authorizations. A receipt never
            // grants authority to spend again after regrouping or expiry.
            foreach (var pair in frame.Rows)
            {
                var r = pair.Value;
                if (r.S("authority/source") != "")
                {
                    var row = Add("authorization", pair.Key);
                    Link(row, "account", r.S("authority/account"));
                    Select(r, row, "authority/source", "authority/actor", "authority/basis", "authority/other",
                        "authority/purpose", "authority/at", "authority/issued", "authority/known",
                        "authority/until", "authority/amount", "authority/limit");
                }
                if (pair.Key.StartsWith("due/", StringComparison.Ordinal) && r.N("paid_day") == 0)
                {
                    var row = Add("obligation", pair.Key);
                    Link(row, "payer", r.S("from"));
                    Link(row, "payee", r.S("to"));
                    Select(r, row, "claim", "due_day", "sent_day", "route", "held", "state");
                    if (time.Rows.TryGetValue("journey/" + pair.Key, out var journey))
                        Select(journey, row, "state", "elapsed", "remaining", "stopped", "delivered_at");
                }
            }
            foreach (var entry in state.FlowPools)
            {
                var pool = entry.Value;
                if (pool.Status != "in_transit") continue;
                var row = Add("transit", entry.Key);
                Link(row, "origin", pool.Origin);
                Link(row, "destination", pool.Destination);
                row.Text["flow_kind"] = pool.Kind;
                row.Text["status"] = pool.Status;
                row.Text["batch_id"] = pool.BatchId;
                row.Text["basis"] = pool.Basis;
                row.Text["authorization"] = pool.Authorization;
                row.Text["purpose"] = pool.Purpose;
                row.Text["route"] = string.Join(",", pool.Route);
                row.Text["return_route"] = string.Join(",", pool.ReturnRoute);
                row.Numbers["load"] = pool.Load;
                row.Numbers["people"] = pool.People;
                row.Numbers["grain"] = pool.Grain;
                row.Numbers["silver"] = pool.Silver;
                row.Numbers["fiber"] = pool.Fiber;
                string ticket = "freight/" + entry.Key;
                row.Text["ticket"] = ticket;
                if (frame.Rows.TryGetValue(ticket, out var closed))
                    Select(closed, row, "sent_day", "passage_packed", "passage_eaten_total", "passage_stock");
                // Reaching a physical endpoint does not post a second receipt.
                // Current seconds and meal consumption come from the live view.
                if (!time.Rows.TryGetValue("route/" + ticket, out var progress))
                {
                    row.Text["progress"] = "unreported";
                    continue;
                }
                row.Text["progress"] = "route/" + ticket;
                Select(progress, row, "state", "started", "elapsed", "leg", "leg_elapsed", "remaining",
                    "stopped", "delivered_at", "segment", "segment_elapsed", "covered_metres", "map_stage",
                    "passage_day", "passage_stock", "passage_private_stock", "passage_used", "passage_eaten",
                    "passage_eaten_total", "passage_posted_today", "passage_meal_at", "passage_gap_total");
            }
            unknown.Numbers["count"] = unknown.Refs.Count;
            header.Numbers["unassigned"] = unknown.Refs.Count;
        }

        private static void Select(Record source, Record target, params string[] names)
        {
            foreach (var name in names)
            {
                if (source.Text.TryGetValue(name, out var s)) target.Text[name] = s;
                if (source.Numbers.TryGetValue(name, out var n)) target.Numbers[name] = n;
            }
        }
    }
}
