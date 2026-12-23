"""Compare adjacent populated days, keeping supply at the previous meal separate from today's outcomes."""
from collections import Counter

if __package__:
    from .v6_work_windows import count, panel
else:
    from v6_work_windows import count, panel


class Decisions:
    """Light fitness is a resident census, not an available or authorized signer."""

    def __init__(self, sites):
        self.days = {site: [] for site in sites}

    def observe(self, frame, day):
        outstanding, signed = Counter(), Counter()
        seen = set()
        for key, record in frame.items():
            if not key.startswith('granary/order/') or 'purchase_intent' not in record['Text']:
                continue
            fields, n = record['Text'], record['Numbers']
            site, intent = fields['buyer'], fields['purchase_intent']
            start = n['ordered_day']
            panel.require(site in self.days and intent and intent not in seen and count(start)
                          and 0 < start <= day, 'invalid purchase signature')
            seen.add(intent)
            ends = [n.get(k, 0) for k in ('delivered_day', 'refunded_day')]
            panel.require(all(count(d) and (d == 0 or start <= d <= day) for d in ends),
                          'invalid purchase disposition')
            outstanding[site] += not any(ends)
            signed[site] += start == day
        for site, days in self.days.items():
            local = frame['local/' + site]['Numbers']
            budget = frame['granary/' + site]['Numbers']['budget']
            item = dict(people=local['opened_people'], capacity=local['house_work_cap'],
                        after_meal=local['grain_after_ration'], light=local['house_light_fit'],
                        budget=budget, gap=local['harvest_gap'], orders_open=outstanding[site],
                        signed=signed[site], eaten=local['eaten'], need=local['need'])
            panel.require(local['day'] == day == len(days) + 1 and all(map(count, item.values()))
                          and item['eaten'] <= item['need'], 'invalid decision observation ' + site)
            days.append(item)

    def attach(self, site, windows):
        days = self.days[site]
        risk = {k: dict(lost=0, retained=0) for k in ('stocked', 'empty')}
        for prior, today in zip(days, days[1:]):
            if prior['people'] and prior['capacity'] and today['people']:
                group = 'stocked' if prior['after_meal'] else 'empty'
                risk[group]['retained' if today['capacity'] else 'lost'] += 1
        panel.require(sum(group['lost'] for group in risk.values()) ==
                      sum(w['before'] is not None for w in windows), 'roster and onset disagree')
        for w in windows:
            first, last = w['zero']['first'], w['zero']['last']
            span = days[first-1:last]
            panel.require(len(span) == last-first+1 and all(d['people'] and not d['capacity'] for d in span),
                          'invalid zero interval')
            w['onset'] = dict(prior=days[first-2] if w['before'] is not None else None, first=span[0],
                              first_no_light=next((i for i, d in enumerate(span, first) if not d['light']), None),
                              signed_while_zero=sum(d['signed'] for d in span))
        return risk
