"""Civil exchange, voluntary migration and fiscal carriage at one monthly cutoff.

The planner reads settled local accounts, received mail and existing bookings.
It returns proposals only. All quantities, reserve periods, commercial terms
and notice windows are synthetic. The runtime owns every reservation and posting.
"""
from collections import defaultdict
from heapq import heappop, heappush

from .livelihood import migration_size


def _routes(content):
    routes = content["routes"]
    return routes if isinstance(routes, dict) else {edge["id"]: edge for edge in routes}


class _Roads:
    def __init__(self, edges, room):
        self.edges = edges
        self.room = dict(room)
        self.outgoing = defaultdict(list)
        self.between = defaultdict(list)
        for key, edge in sorted(edges.items()):
            self.outgoing[edge["origin"]].append(key)
            self.between[edge["origin"], edge["destination"]].append(key)

    def return_edge(self, edge):
        options = self.between[edge["destination"], edge["origin"]]
        return min((key for key in options if self.room.get(key, 0) > 0),
                   key=lambda key: (self.edges[key]["travel_days"], key), default=None)

    def path(self, origin, destination, *, with_return=False):
        """Earliest currently usable itinerary, with a stable tie-break on edge IDs."""
        queue = [(0, (), origin)]
        visited = set()
        while queue:
            days, path, region = heappop(queue)
            if region == destination:
                return days, path
            if region in visited:
                continue
            visited.add(region)
            for key in self.outgoing[region]:
                edge = self.edges[key]
                if self.room.get(key, 0) > 0 and edge["destination"] not in visited:
                    if with_return and self.return_edge(edge) is None:
                        continue
                    heappush(queue, (days + edge["travel_days"], path + (key,), edge["destination"]))
        return None

    def limit(self, path, wanted):
        return min([wanted, *(self.room[key] for key in path)])

    def occupy(self, path, amount):
        for key in path:
            self.room[key] -= amount


def _latest(messages, topic, day, counterparty):
    known = {}
    for msg in messages:
        if msg["topic"] != topic or type(msg.get("received")) is not int or msg["received"] > day:
            continue
        if topic in ("trade_paid", "trade_received"):
            holder = "origin" if topic == "trade_paid" else "destination"
            if (msg["sender"] != msg["recipient"] or msg["payload"].get(holder) != msg["recipient"]
                    or not msg["payload"].get("order_key") or not msg["payload"].get("transfer_id")):
                continue
        party = msg["payload"][counterparty]
        order = (msg["payload"]["as_of"], msg["received"], msg["id"])
        previous = known.get(party)
        if previous is None or order > previous[0]:
            known[party] = (order, msg)
    return {party: pair[1] for party, pair in known.items()}


def _sale_assessments(messages, region, day, already_booked):
    """One synthetic silver due per distinct outside sale settled for at least four."""
    cleared = set(already_booked)
    sales = {}
    received = (m for m in messages if m["sender"] == m["recipient"] == region
                and type(m.get("received")) is int and m["received"] <= day)
    for message in sorted(received, key=lambda m: (m["received"], m["id"])):
        data = message["payload"]
        if (message["topic"] == "tax_remitted" and data.get("region") == region
                and data.get("asset") == "silver"):
            cleared.update(data.get("sale_receipts", ()))
        elif (message["topic"] == "trade_paid" and data.get("origin") == region
                and data.get("destination") != region and data.get("order_key") and data.get("transfer_id")
                and type(data.get("silver")) is int and data["silver"] >= 4
                and type(data.get("grain")) is int and data["grain"] > 0):
            sales.setdefault(data["transfer_id"], message["id"])
    return [key for key in sales.values() if key not in cleared]


class _Plan:
    def __init__(self, month, day, content, accounts, route_room, reservations, inboxes, jurisdictions, options):
        self.month = month
        self.day = day
        self.regions = content["regions"]
        self.polities = content["polities"]
        self.accounts = accounts
        self.inboxes = inboxes
        self.jurisdictions = jurisdictions
        self.options = options
        self.roads = _Roads(_routes(content), route_room)
        self.orders = []
        self.deferred_orders = []
        self.reports = []
        self.facts = []
        self.room_for_people = {}
        self.sale = {}
        self.want = {}
        self.cash = {holder: data["silver"] for holder, data in accounts.items()}
        self.contracted = defaultdict(int)
        self.releasing = defaultdict(int)
        self.available_people = {rid: accounts[rid]["people"] for rid in self.regions}
        expected = defaultdict(int)
        occupied_beds = defaultdict(int)
        booked_sales = defaultdict(set)
        for item in reservations:
            if item["kind"] == "tax":
                booked_sales[item["origin"]].update(item.get("sale_receipts", ()))
            if item["status"] not in ("reserved", "in_transit"):
                continue
            if self.day < item.get("due", self.day) <= self.day + 29:
                for edge in item["route"]:
                    self.releasing[edge] += item.get("load", max(1, item["grain"] + item["people"]))
            destination = item["destination"]
            if item["kind"] == "trade" and item.get("due", self.day + 30) <= self.day + 30:
                expected[destination] += item["grain"]
            elif item["kind"] == "migration":
                occupied_beds[destination] += item["people"]
        self.household_levy = {}
        self.sale_dues = {}
        for rid, profile in self.regions.items():
            account = accounts[rid]
            need = account["need"]
            # Inbound goods can cover a prospective purchase. They cannot be
            # sold by the buyer until its real inventory has been credited.
            self.want[rid] = max(0, 2 * need - account["grain"] - expected[rid])
            ration = self.ration(rid)
            surplus = max(0, account["grain"] - need * profile.get("sale_reserve_months", 1)
                          - ration * occupied_beds[rid])
            self.sale[rid] = surplus
            self.room_for_people[rid] = surplus // ration
            household_cash = max(0, self.cash[rid] - max(2, need // 3))
            self.household_levy[rid] = min(household_cash // 4, max(1, account["people"] // 12))
            self.sale_dues[rid] = (_sale_assessments(inboxes.get("region:" + rid, ()), rid, day, booked_sales[rid])
                                   if options.get("sale_levy_enabled", True) else [])

    def ration(self, rid):
        profile = self.regions[rid]
        people = max(1, profile["people"])
        return max(1, (profile["need_per_month"] + people - 1) // people)

    def commercial_history(self, rid, topic, other):
        if not self.options.get("trade_feedback_enabled", True):
            return {}
        return _latest(self.inboxes.get("region:" + rid, ()), topic, self.day, other)

    def collector(self, rid):
        return self.jurisdictions[rid]["collector"]

    def tax_capacity(self, rid):
        account = self.accounts[rid]
        if account["people"] < 1:
            return 0
        # Existing household dues and assessed commercial settlements still
        # compete for the same spendable silver above the local ration floor.
        floor = max(2, account["need"] // 3)
        return min(max(0, self.cash[rid] - floor), self.household_levy[rid] + len(self.sale_dues[rid]))

    def send(self, sender, recipient, topic, payload, delay):
        self.reports.append(dict(key=f"{topic}/{self.month}/{sender}/{recipient}",
                                 sender=sender, recipient=recipient, topic=topic, payload=payload,
                                 delay=max(1, delay)))

    def market_contacts(self, rid):
        listed = self.regions[rid].get("market_contacts")
        if listed is None:
            listed = [self.roads.edges[key]["destination"] for key in self.roads.outgoing[rid]]
        return sorted(set(listed) & (self.regions.keys() - {rid}))

    def letters(self):
        for rid in sorted(self.regions):
            region = self.regions[rid]
            if self.options.get("fiscal_reports_enabled", True):
                authorities = set(region.get("authority_contacts", ()))
                authorities.update(region.get("claimants", ()))
                authorities.add(self.collector(rid))
                for polity in sorted(authorities & self.polities.keys()):
                    route = self.roads.path(rid, self.polities[polity]["seat"])
                    if route is not None:
                        self.send(rid, polity, "regional_return", dict(region=rid, as_of=self.month,
                                  food_need=self.want[rid], available_silver=self.tax_capacity(rid),
                                  sale_levy_due=len(self.sale_dues[rid])), route[0])
            if not self.options.get("market_reports_enabled", True):
                continue
            paid = self.commercial_history(rid, "trade_paid", "destination")
            # An individual buyer earns larger consignments and a lower quote
            # only after this seller has received its own return-payment notice.
            for buyer in self.market_contacts(rid):
                path = self.roads.path(rid, buyer)
                if path is None:
                    continue
                receipt = paid.get(buyer)
                need = self.accounts[rid]["need"]
                trial = max(1, (need + 2) // 3)
                quantity = self.sale[rid] if receipt else min(self.sale[rid], trial)
                price = 1 if receipt or self.sale[rid] > 2 * need else 2
                self.send(rid, buyer, "market_offer", dict(seller=rid, as_of=self.month, grain=quantity,
                          valid_until=self.day + 120,
                          unit_price=price, host_places=self.room_for_people[rid],
                          previous_payment=receipt["id"] if receipt else None), path[0])
        if self.options.get("fiscal_reports_enabled", True):
            for polity in sorted(self.polities):
                treasury = "treasury:" + polity
                self.send(treasury, polity, "treasury_statement", dict(polity=polity, as_of=self.month,
                          available_silver=self.cash[treasury]), 1)

    def order(self, key, kind, origin, destination, route, basis, *, grain=0, silver=0, people=0, priority):
        proposal = dict(key=key, kind=kind, origin=origin, destination=destination, grain=grain, silver=silver,
                        people=people, route=list(route), basis=basis, priority=priority)
        self.orders.append(proposal)
        # Silver mail takes one courier place. The disbursing bank is the
        # destination for a prepaid trade and the source for other movements.
        days = sum(self.roads.edges[key]["travel_days"] for key in route)
        if kind == "trade":
            self.contracted[origin, destination] += grain
            back = [self.roads.return_edge(self.roads.edges[key]) for key in reversed(route)]
            self.roads.occupy(back, 1)
            if 2 + days + sum(self.roads.edges[key]["travel_days"] for key in back) <= 29:
                for edge in back:
                    self.releasing[edge] += 1
        load = max(grain, people, 1)
        self.roads.occupy(route, load)
        if 1 + days <= 29:
            for edge in route:
                self.releasing[edge] += load
        if silver:
            self.cash[destination if kind == "trade" else origin] -= silver
        return proposal

    def fiscal(self, mandates):
        used = set()
        for mandate in sorted(mandates, key=lambda m: (m.get("priority", 10), m["key"])):
            mid = mandate["key"]
            if mid in used or not mandate["start_month"] <= self.month <= mandate["end_month"]:
                continue
            used.add(mid)
            rid, polity = mandate["region"], mandate["polity"]
            if rid not in self.regions or polity not in self.polities:
                continue
            kind = mandate["kind"]
            treasury = "treasury:" + polity
            if kind == "tax_mandate" and mandate["purpose"] == "civil_levy":
                origin, destination, action = rid, treasury, "tax"
                limit = self.tax_capacity(rid) if self.collector(rid) == polity else 0
            elif kind == "relief_mandate" and mandate["purpose"] == "food_relief":
                origin, destination, action = treasury, rid, "relief"
                limit = self.cash[treasury] if self.options.get("relief", True) else 0
            else:
                continue
            amount = min(mandate["limit"], limit)
            src = self.accounts[origin]["location"]
            dst = self.accounts[destination]["location"]
            path = self.roads.path(src, dst)
            if amount > 0 and path is not None:
                proposal = self.order("fiscal/" + mid, action, origin, destination, path[1], mid,
                                      silver=amount, priority=10)
                if action == "tax":
                    # Each genuine silver of collection clears at most one
                    # returned-sale receipt, oldest first, then household dues.
                    sources = self.sale_dues[rid][:amount]
                    proposal.update(sale_receipts=sources, sale_levy=len(sources))
                    del self.sale_dues[rid][:len(sources)]
                    self.household_levy[rid] -= amount - len(sources)
            self.facts.append(dict(topic="fiscal_carriage_reviewed", mandate=mid, region=rid, polity=polity,
                                   kind=action, requested=mandate["limit"], proposed=amount if path else 0,
                                   source=mandate["basis"], route_available=path is not None))

    def offers(self, recipient):
        messages = _latest(self.inboxes.get("region:" + recipient, ()), "market_offer", self.day, "seller")
        return [msg for seller, msg in sorted(messages.items())
                if seller in self.regions and seller != recipient and msg["sender"] == seller
                and self.month - 3 <= msg["payload"]["as_of"] < self.month]

    def migration(self):
        for origin in sorted(self.regions, key=lambda r: (-self.accounts[r]["migration_pressure"], r)):
            account = self.accounts[origin]
            pressure = account["migration_pressure"]
            if pressure <= 0:
                continue
            candidates = []
            for notice in self.offers(origin):
                offer = notice["payload"]
                dest = offer["seller"]
                places = min(offer["host_places"], self.room_for_people[dest])
                if places:
                    path = self.roads.path(origin, dest)
                    if path:
                        candidates.append((path[0], -places, dest, path[1], notice))
            if not candidates:
                continue
            days, spare, dest, route, notice = min(candidates)
            amount = migration_size(self.available_people[origin], pressure, -spare,
                                    self.roads.limit(route, -spare))
            if amount:
                self.order(f"migration/{self.month}/{origin}/{dest}", "migration", origin, dest,
                           route, notice["id"], people=amount, priority=20)
                self.available_people[origin] -= amount
                self.room_for_people[dest] -= amount
                self.sale[dest] -= amount * self.ration(dest)

    def trade(self):
        # The clearing order adjudicates local bids for scarce stock and
        # capacity. Buyers compare delivered quotes without seeing foreign ledgers.
        buyers = sorted(self.regions, key=lambda r: (-(100 * self.want[r] // max(1, self.accounts[r]["need"])), r))
        for buyer in buyers:
            if self.want[buyer] <= 0 or self.cash[buyer] <= 0:
                continue
            received = self.commercial_history(buyer, "trade_received", "origin")
            bids = []
            for msg in self.offers(buyer):
                offer = msg["payload"]
                seller = offer["seller"]
                route = self.roads.path(seller, buyer, with_return=True)
                if offer["grain"] > 0 and offer["unit_price"] > 0 and route:
                    bids.append((offer["unit_price"], route[0], seller not in received, seller, msg))
            alternatives = [item[3] for item in sorted(bids)]
            for price, _, _, seller, msg in sorted(bids):
                if self.want[buyer] <= 0:
                    break
                # Earlier allocations can fill a shared trunk; search again for
                # an alternate open path before releasing this seller's stock.
                path = self.roads.path(seller, buyer, with_return=True)
                if path is None:
                    continue
                grain = self.roads.limit(path[1], min(self.want[buyer], self.cash[buyer] // price,
                                                    self.sale[seller], msg["payload"]["grain"]))
                if grain <= 0:
                    continue
                key = f"trade/{self.month}/{seller}/{buyer}"
                self.order(key, "trade", seller, buyer, path[1], msg["id"], grain=grain,
                           silver=grain * price, priority=30)
                self.want[buyer] -= grain
                self.sale[seller] -= grain
                self.facts.append(dict(topic="market_source_selected", buyer=buyer, seller=seller, order=key,
                                       unit_price=price, grain=grain, offer=msg["id"], alternatives=alternatives,
                                       previous_payment=msg["payload"].get("previous_payment"),
                                       previous_delivery=received[seller]["id"] if seller in received else None))

    def standby(self):
        # Only space on an actually usable corridor whose earlier consignment
        # can clear this month may be offered for a later, independent review.
        blocked = {tuple(pair) for pair in self.options.get("blocked_routes", ())}
        future_room = {}
        for key, edge in self.roads.edges.items():
            available = self.roads.room.get(key, 0) + self.releasing[key]
            future_room[key] = (0 if (edge["origin"], edge["destination"]) in blocked
                                else min(edge["capacity"], available))
        future = _Roads(self.roads.edges, future_room)
        for buyer in sorted(self.regions):
            if self.want[buyer] < 1 or self.cash[buyer] < 1:
                continue
            candidates = []
            for msg in self.offers(buyer):
                offer = msg["payload"]
                seller, price = offer["seller"], offer["unit_price"]
                remaining_offer = offer["grain"] - self.contracted[seller, buyer]
                if price < 1 or remaining_offer < 1 or self.sale[seller] < 1:
                    continue
                path = future.path(seller, buyer, with_return=True)
                if path is None:
                    continue
                quantity = future.limit(path[1], min(remaining_offer, self.want[buyer],
                                        self.sale[seller], self.cash[buyer] // price))
                available_now = self.roads.limit(path[1], quantity)
                if any(self.roads.return_edge(self.roads.edges[key]) is None for key in path[1]):
                    available_now = 0
                if quantity > available_now:
                    candidates.append((price, path[0], seller, path[1], quantity, msg))
            if not candidates:
                continue
            price, _, seller, route, grain, msg = min(candidates)
            # A waiting bid does not take grain or money from either account.
            # The sole writer rechecks actual room, balances, need and expiry.
            key = f"standby/{self.month}/{seller}/{buyer}"
            self.deferred_orders.append(dict(key=key, kind="trade", origin=seller, destination=buyer,
                grain=grain, silver=grain * price, people=0, route=list(route), priority=30,
                basis=msg["id"], valid_until=min(self.day + 29, msg["payload"]["valid_until"])))
            self.facts.append(dict(topic="market_standby_requested", order=key, buyer=buyer,
                                   seller=seller, offer=msg["id"], quantity=grain, route=list(route)))


def plan_month(*, month, day, content, accounts, route_room, reservations, policy_orders, options,
               inboxes, jurisdictions):
    plan = _Plan(month, day, content, accounts, route_room, reservations, inboxes, jurisdictions, options)
    plan.letters()
    plan.fiscal(policy_orders)
    if options.get("migration_enabled", True):
        plan.migration()
    if options.get("trade_enabled", True):
        plan.trade()
        plan.standby()
    return {"orders": plan.orders, "deferred_orders": plan.deferred_orders,
            "reports": plan.reports, "facts": plan.facts}
