#!/usr/bin/env python3
"""Inspect actual Game exports by actor, source period and physical pool. No policy scoring."""
import argparse
from collections import Counter, defaultdict
import csv
import gzip
import hashlib
import json
from pathlib import Path


def numbers(record):
    return record.get('Numbers', {})


def facts(batch, topic=None):
    for domain, rows in batch['Facts'].items():
        for f in rows:
            if topic is None or f['Topic'] == topic:
                yield domain, f


def inspect(path, out, late):
    raw = path.read_bytes()
    d = json.loads(gzip.decompress(raw))
    s, opening = d['world'], d['opening']
    periods, pools, signals = s['Batches'], s['FlowPools'], s['SignalPools']
    control = {rid: spec['Controller'] for rid, spec in opening['Regions'].items()}
    before, after = {}, {}
    for m in sorted(map(int, periods)):
        before[m] = dict(control)
        for _, f in facts(periods[str(m)]):
            if f['Topic'] in ('aggregate_contested_control', 'aggregate_administration_changed'):
                assert control[f['Subject']] == f['Text']['former']
                control[f['Subject']] = f['Text']['polity']
        after[m] = dict(control)

    def seen(recipient, topic, month, age=None):
        records = [o for o in signals.values() if o['Recipient'] == recipient and o['Topic'] == topic
                   and o['Status'] == 'received' and 0 < o['SourceMonth'] < o['ReceivedMonth'] < month
                   and (age is None or month - o['SourceMonth'] <= age)]
        last = {}
        for o in sorted(records, key=lambda o: (o['SourceMonth'], o['ReceivedMonth'], o['Id'])):
            last[o['Source']] = o
        return list(last.values())

    def actual_aid(m, pid, rid):
        return [p for p in pools.values() if p['Kind'] == 'relief' and p['StartMonth'] == m
                and p['Origin'] == 'treasury:' + pid and p['Destination'] == rid]

    rank_rows, empty, region_rows, housing, grant_paths = [], [], [], [], []
    for key, b in periods.items():
        m = int(key)
        closed = periods[str(m + 1)]['OpeningBalances'] if str(m + 1) in periods else s['Accounts']
        rank = {(f['Subject'], f['Text']['region']): f for _, f in facts(b, 'cabinet_opportunity_rank')}
        active = sorted({f['Subject'] for _, f in facts(b, 'aggregate_cabinet_plan')})
        if m >= late:
            for (pid, rid), f in rank.items():
                n = numbers(f)
                ps = actual_aid(m, pid, rid)
                rank_rows.append({'month': m, 'polity': pid, 'region': rid, 'fact': f,
                                  'actual_departed_silver': sum(p['Silver'] for p in ps),
                                  'actual_settled_silver': sum(p['Silver'] for p in ps if p['Status'] == 'settled'),
                                  'pool_ids': [p['Id'] for p in ps],
                                  'actual_controller_at_opening': before[m][rid],
                                  'actual_controller_after_policy': after[m][rid],
                                  'received_basis': [signals[x] for x in f['Refs'] if x in signals]})
            for pid in active:
                known = {o['Values']['Text'].get('region', o['Source'].removeprefix('region:')): o
                         for o in seen('polity:' + pid, 'regional_return', m, 3)}
                for rid in opening['Regions']:
                    if (pid, rid) in rank or before[m][rid] == pid:
                        continue
                    notice = known.get(rid)
                    empty.append({'month': m, 'polity': pid, 'region': rid,
                                  'classification': 'fresh_food_need_but_absent_from_recorded_rank' if notice and numbers(notice['Values']).get('food_need', 0) > 0 else 'no_fresh_received_positive_food_need',
                                  'need_basis': notice})
        for rid in opening['Regions']:
            a = closed[rid]
            shelter = next((f for _, f in facts(b, 'regional_shelter_balance') if f['Subject'] == rid), None)
            labor = next((f for _, f in facts(b, 'housing_labor_settled') if f['Subject'] == rid), None)
            social = next((f for _, f in facts(b, 'region_social_settled') if f['Subject'] == rid), None)
            row = {'month': m, 'region': rid, 'controller_opening': before[m][rid],
                   'people': a['People'], 'grain': a['Grain'], 'silver': a['Silver'],
                   'actual_production': b['Regions'][rid]['Produced'], 'actual_workers': b['Regions'][rid]['AbleWorkers'],
                   'cumulative_tax_remitted': a['TaxRemitted'], 'cumulative_migration_in': a['MigrationIn'],
                   'cumulative_migration_out': a['MigrationOut'], 'unsheltered': numbers(shelter or {}).get('unsheltered', 0),
                   'service_hosted': numbers(shelter or {}).get('service_hosted', 0),
                   'housing_workers_lost': numbers(labor or {}).get('workers_lost', 0)}
            region_rows.append(row)
            if shelter and numbers(shelter).get('displaced', 0) > 0:
                contacts = opening['Regions'][rid]['MarketContacts']
                offers = [o for o in seen('region:' + rid, 'regional_offer', m, 3)
                          if o['Values']['Text'].get('region') in contacts]
                moving = [p for p in pools.values() if p['Kind'] == 'migration' and p['Origin'] == rid and p['StartMonth'] == m]
                housing.append({'month': m, 'region': rid, 'shelter': shelter,
                                'known_contact_offers': offers, 'actual_departures': moving,
                                'next_housing_labor': [f for _, f in facts(periods.get(str(m + 1), {'Facts': {}}), 'housing_labor_settled') if f['Subject'] == rid],
                                'social': social})

    for p in pools.values():
        if p['Kind'] != 'relief' or p['Status'] != 'settled' or not p['Origin'].startswith('treasury:'):
            continue
        pid, rid = p['Origin'].removeprefix('treasury:'), p['Destination']
        if before[p['StartMonth']][rid] == pid:
            continue
        receipts = [o for o in signals.values() if o['Topic'] == 'relief_arrived' and p['Id'] in o['Values']['Refs']]
        later_tax = [q for q in pools.values() if q['Kind'] == 'tax' and q['Origin'] == rid
                     and q['StartMonth'] > p['SettledMonth'] and q['Status'] == 'settled']
        grant_paths.append({'actual_external_at_dispatch_opening': p, 'actual_local_receipts': receipts,
                            'later_same_region_production': [r for r in region_rows if r['region'] == rid and p['SettledMonth'] < r['month'] <= p['SettledMonth'] + 6],
                            'later_actual_tax_pools': later_tax,
                            'causal_status': 'temporal_same_recipient_only; no benefit inferred without counterfactual or explicit purpose/source link'})
    late_flows = [p for p in pools.values() if p['Kind'] == 'relief' and p['StartMonth'] >= late
                  and p['Origin'].removeprefix('treasury:') != before[p['StartMonth']][p['Destination']]]
    reasons = Counter((r['polity'], r['fact']['Text'].get('reason', ''), str(numbers(r['fact']).get('external', 0))) for r in rank_rows)
    actual_housing = [p for p in pools.values() if p['Kind'] == 'migration' and p['Purpose'] in ('housing_displacement', 'housing_return')]
    summary = {'scenario': d['scenario'], 'source': d['source'], 'seed': d['seed'], 'months': d['months'],
               'input_sha256': hashlib.sha256(raw).hexdigest(), 'late_start_month': late,
               'late_recorded_candidates': len(rank_rows),
               'late_recorded_external_candidates': sum(numbers(r['fact']).get('external') == 1 for r in rank_rows),
               'late_recorded_external_authorized_silver': sum(numbers(r['fact']).get('authorized', 0) for r in rank_rows if numbers(r['fact']).get('external') == 1),
               'late_actual_external_dispatch_silver': sum(p['Silver'] for p in late_flows),
               'late_actual_external_settled_silver': sum(p['Silver'] for p in late_flows if p['Status'] == 'settled'),
               'rank_reason_counts': [{'polity': k[0], 'reason': k[1], 'external': int(k[2]), 'count': v} for k, v in sorted(reasons.items())],
               'absent_rank_counts': dict(Counter(r['classification'] for r in empty)),
               'actual_early_external_aid_paths': len(grant_paths),
               'displaced_region_months': len(housing), 'housing_outbound_people': sum(p['People'] for p in actual_housing if p['Purpose'] == 'housing_displacement'),
               'housing_arrived_people': sum(p['People'] for p in actual_housing if p['Purpose'] == 'housing_displacement' and p['Status'] == 'settled'),
               'housing_return_arrived_people': sum(p['People'] for p in actual_housing if p['Purpose'] == 'housing_return' and p['Status'] == 'settled'),
               'actual_late_cross_polity_aid_gate': 'witness_present' if any(p['Status'] == 'settled' and p['Silver'] > 0 for p in late_flows) else 'NOT_DEMONSTRATED_IN_THIS_TRAJECTORY',
               'full_housing_migration_labor_loop': 'NOT_SIGNED; inspect same-pool arrival, addressed evidence and later labor counterfactual',
               'scope': 'Counts distinguish actor-declared external candidates from objective dispatch-opening control. Later tax/production rows alone do not prove aid caused them.'}
    out.mkdir(parents=True, exist_ok=False)
    for name, value in [('summary', summary), ('late-ranks', rank_rows), ('late-absent-ranks', empty),
                        ('housing-paths', housing), ('actual-external-aid-paths', grant_paths)]:
        (out / (name + '.json')).write_text(json.dumps(value, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    with (out / 'region-months.csv').open('w', encoding='utf-8', newline='') as f:
        writer = csv.DictWriter(f, fieldnames=list(region_rows[0]));writer.writeheader();writer.writerows(region_rows)
    return summary, region_rows


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--input-root', type=Path, required=True);p.add_argument('--out', type=Path, required=True)
    p.add_argument('--cases', nargs='+', default=['ordinary', 'pressure', 'buffer']);p.add_argument('--late-start', type=int, default=49)
    a = p.parse_args();a.out.mkdir(parents=True, exist_ok=False)
    results, rows = {}, {}
    for name in a.cases:
        summary, monthly = inspect(a.input_root / name / 'world.json.gz', a.out / name, a.late_start)
        results[name] = summary;rows[name] = monthly
        print(json.dumps({'case': name, 'late_actual_external_settled_silver': summary['late_actual_external_settled_silver'],
                          'housing_arrived_people': summary['housing_arrived_people']}), flush=True)
    comparisons = {}
    if 'pressure' in rows and 'buffer' in rows:
        left = {(r['month'], r['region']): r for r in rows['pressure']};right = {(r['month'], r['region']): r for r in rows['buffer']}
        fields = ['people', 'grain', 'silver', 'actual_production', 'actual_workers', 'cumulative_tax_remitted', 'cumulative_migration_in', 'cumulative_migration_out']
        comparisons['pressure_vs_buffer'] = {'changed': [{'month': k[0], 'region': k[1], 'fields': {f: [left[k][f], right[k][f]] for f in fields if left[k][f] != right[k][f]}}
                                                          for k in sorted(left) if any(left[k][f] != right[k][f] for f in fields)],
                                                 'scope': 'Single opening-profile contrast; same seed/history/optional features. No claim every later difference is directly caused by one aid payment.'}
    (a.out / 'index.json').write_text(json.dumps({'cases': results, 'comparisons': comparisons}, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')


if __name__ == '__main__':
    main()
