#!/usr/bin/env python3
"""Compile the real C# Game and independent checks, or inspect actual baseline imports.

This tool contains no cabinet score, resource allocator, or world simulator.
"""
import argparse
from collections import Counter
import gzip
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile


def load(path):
    with (gzip.open(path, 'rt', encoding='utf-8') if str(path).endswith('.gz') else path.open(encoding='utf-8')) as f:
        return json.load(f)


def inspect(args):
    doc = load(args.audit)
    pack = load(args.opening)
    op, audit = pack['opening'], doc['audit']
    flows, batches, signals = audit['FlowPools'], audit['Batches'], audit['SignalPools']
    control = {rid: r['Controller'] for rid, r in op['Regions'].items()}
    before = {}
    for month in sorted(map(int, batches)):
        before[month] = dict(control)
        for fact in batches[str(month)]['Facts']['polities']:
            if fact['Topic'] in ('aggregate_contested_control', 'aggregate_administration_changed'):
                assert control[fact['Subject']] == fact['Text']['former']
                control[fact['Subject']] = fact['Text']['polity']
    relations, totals = [], Counter()
    for notice in sorted(signals.values(), key=lambda n: (n['SourceMonth'], n['Id'])):
        if notice['Topic'] != 'trade_received' or notice['Status'] != 'received':
            continue
        destination = notice['Recipient'].removeprefix('region:')
        if destination not in op['Regions']:
            continue
        physical = [flows[key] for key in notice['Values']['Refs'] if key in flows]
        if not physical:
            continue
        assert all(f['Kind'] == 'trade' and f['Status'] == 'settled' and
                   f['Destination'] == destination and f['SettledMonth'] == notice['SourceMonth'] for f in physical)
        grain = sum(f['Grain'] for f in physical)
        assert grain == notice['Values']['Numbers'].get('grain', 0)
        if grain <= 0:
            continue
        origins = {f['Origin'] for f in physical}
        # Private counterparties stay private. Location is explicit opening metadata, never parsed from an ID.
        locations = {o if o in op['Regions'] else op['PrivateHolders'][o]['Region'] for o in origins}
        assert len(locations) == 1
        origin = next(iter(locations))
        receipt_month = notice['SourceMonth']
        next_batch = batches.get(str(receipt_month + 1))
        after = next_batch['OpeningBalances'][destination] if next_batch else None
        own_need = [s for s in signals.values() if s['Topic'] == 'regional_return' and
                    s['Source'] == 'region:' + destination and s['Recipient'] == 'region:' + destination and
                    s['Status'] == 'received' and s['ReceivedMonth'] <= notice['ReceivedMonth'] and
                    0 <= notice['ReceivedMonth'] - s['SourceMonth'] <= 3 and
                    s['Values']['Numbers'].get('food_need', 0) > 0]
        own_need.sort(key=lambda s: (s['SourceMonth'], s['Id']))
        need = own_need[-1] if own_need else None
        row = {'receipt_id': notice['Id'], 'source_month': receipt_month,
               'received_month': notice['ReceivedMonth'], 'physical_pool_ids': [f['Id'] for f in physical],
               'actual_counterparties': sorted(origins), 'supplier_region': origin,
               'buyer_region': destination, 'grain': grain,
               'buyer_controller_at_receipt': before[receipt_month][destination],
               'supplier_controller_at_receipt': before[receipt_month][origin],
               'buyer_next_opening_grain': None if after is None else after['Grain'],
               'buyer_next_opening_shortfall': None if after is None else after['Shortfall'],
               'received_local_need_id': None if need is None else need['Id'],
               'received_local_food_need': None if need is None else need['Values']['Numbers']['food_need']}
        relations.append(row)
        totals[origin, destination] += grain
    out = {'scope': 'Actual baseline imports and already-local needs; not proof of upper-polity knowledge or interest.',
           'baseline': '700c87952428d14a7afbb5f4fed356ba4b37f63d',
           'audit_sha256': hashlib.sha256(args.audit.read_bytes()).hexdigest(),
           'opening_sha256': hashlib.sha256(args.opening.read_bytes()).hexdigest(),
           'rules': pack['rules_source'], 'day': doc['day'], 'seed': doc['seed'], 'start_year': doc['start_year'],
           'import_receipts': len(relations), 'supply_totals': [{'origin': a, 'destination': b, 'grain': n} for (a, b), n in totals.most_common()],
           'relations': relations}
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps(out, ensure_ascii=False, sort_keys=True, indent=2) + '\n', encoding='utf-8')
    print(json.dumps({'out': str(args.out), 'actual_received_imports': len(relations), 'pairs': len(totals)}))


def compare_baseline(args):
    old, new = load(args.baseline), load(args.candidate)
    a, b = old['audit'], new['world']
    end = min(max(map(int, a['Batches'])), max(map(int, b['Batches'])))
    checked = 0
    for month in range(1, end + 1):
        left, right = a['Batches'][str(month)], b['Batches'][str(month)]
        for key in ('OpeningBalances', 'Regions', 'Industry', 'Land', 'Policies', 'Provisions', 'OfficeHoursUsed', 'EconomyOfficeHoursUsed'):
            assert left[key] == right[key], ('disabled candidate differs from 700c879 physical/authority prefix', month, key)
        checked += len(left['OpeningBalances'])
    def physical_flows(data):
        result = Counter()
        for f in data['FlowPools'].values():
            if f['StartMonth'] > end:
                continue
            settled = f['SettledMonth'] if 0 < f['SettledMonth'] <= end else 0
            key = tuple(f[k] for k in ('Kind', 'Origin', 'Destination', 'Purpose', 'StartMonth', 'DueMonth', 'Grain', 'Silver', 'People', 'Fiber', 'Load', 'UnderlyingGrain', 'UnderlyingFiber'))
            key += (settled, tuple(f['Route']), tuple(f['ReturnRoute']))
            result[key] += 1
        return result
    assert physical_flows(a) == physical_flows(b), 'disabled candidate changed actual physical handovers or escrow'
    report = {'scope': 'Exact actual accounts, output, land, authority, provisions and physical pools; ID/configuration hash differences excluded',
              'baseline_file_sha256': hashlib.sha256(args.baseline.read_bytes()).hexdigest(),
              'candidate_file_sha256': hashlib.sha256(args.candidate.read_bytes()).hexdigest(),
              'candidate_rules': new['source'], 'seed': new['seed'], 'enabled': new['enabled'],
              'through_month': end, 'opening_holder_months': checked, 'actual_prefix_equal': True}
    assert not new['enabled'] and new['seed'] == old['seed']
    args.out.write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    print(json.dumps(report))


def run(args):
    tree = args.source_tree.resolve()
    def git(*words):
        return subprocess.check_output(['git', '-C', str(tree), *words])
    commit = git('rev-parse', args.revision + '^{commit}').decode().strip()
    names = [p for p in git('ls-tree', '-r', '--name-only', commit, 'src/MingMo.Core').decode().splitlines()
             if p.endswith('.cs') and '/obj/' not in p and '/bin/' not in p]
    if args.working_tree:
        names = [str(p.relative_to(tree)).replace(os.sep, '/') for p in (tree / 'src/MingMo.Core').glob('*.cs')]
        sources = {name: (tree / name).read_bytes() for name in names}
        if any((tree / name).read_bytes() != data for name, data in sources.items()):
            raise ValueError('Working candidate changed while taking the source snapshot')
    else:
        sources = {name: git('show', commit + ':' + name) for name in names}
    assert sources, 'No real C# core at the chosen revision'
    canonical = hashlib.sha256()
    for name, data in sorted(sources.items(), key=lambda item: Path(item[0]).name):
        if Path(name).name != 'SourceIdentity.cs':
            canonical.update(Path(name).name.encode() + b'\0' + data.replace(b'\r\n', b'\n') + b'\0')
    declared = re.search(rb'Sha256\s*=\s*"([0-9a-f]{64})"', sources['src/MingMo.Core/SourceIdentity.cs']).group(1).decode()
    if canonical.hexdigest() != declared:
        raise ValueError('Frozen source identity mismatch; ask the rule owner to publish a coherent candidate')
    sdk = args.sdk.resolve(); dotnet = sdk / 'dotnet'
    csc = sorted((sdk / 'sdk').glob('8.*/Roslyn/bincore/csc.dll'))[-1]
    refs = sorted((sdk / 'packs/Microsoft.NETCore.App.Ref').glob('8.*/ref/net8.0'))[-1]
    out = args.out.resolve(); out.mkdir(parents=True, exist_ok=False)
    test = Path(__file__).resolve().parents[1] / 'tests/MingMo.Tests/CabinetOpportunityChecks.cs'
    with tempfile.TemporaryDirectory(prefix='mingmo-cabinet-qa-') as temp:
        temp = Path(temp); files = []
        for path, data in sources.items():
            copy = temp / Path(path).name; copy.write_bytes(data); files.append(copy)
        test_bytes = test.read_bytes()
        copy = temp / test.name; copy.write_bytes(test_bytes); files.append(copy)
        (out / 'source-manifest.json').write_text(json.dumps({'revision': commit, 'mode': 'working-tree-snapshot' if args.working_tree else 'git-commit', 'rules': declared, 'files': {name: hashlib.sha256(data).hexdigest() for name, data in sources.items()}, 'test_sha256': hashlib.sha256(test_bytes).hexdigest()}, sort_keys=True, indent=2) + '\n', encoding='utf-8')
        runner = temp / 'Runner.cs'
        runner.write_text('class IndependentRunner { static int Main(string[] args) { return MingMo.Tests.CabinetOpportunityChecks.Execute(args); } }', encoding='utf-8')
        files.append(runner)
        dll = temp / 'checks.dll'
        cmd = [str(dotnet), str(csc), '-nologo', '-langversion:8.0', '-target:exe', '-main:IndependentRunner', '-out:' + str(dll)]
        cmd += ['-reference:' + str(p) for p in sorted(refs.glob('*.dll'))] + [str(p) for p in files]
        build = subprocess.run(cmd, capture_output=True)
        (out / 'build.stdout').write_bytes(build.stdout); (out / 'build.stderr').write_bytes(build.stderr)
        meta = {'revision': commit, 'canonical_core_sha256': declared,
                'source_mode': 'working-tree-snapshot' if args.working_tree else 'git-commit',
                'source_files': {name: hashlib.sha256(data).hexdigest() for name, data in sources.items()},
                'test_sha256': hashlib.sha256(test.read_bytes()).hexdigest(), 'mode': args.mode,
                'months': args.months, 'seeds': args.seeds, 'build_exit': build.returncode}
        if build.returncode == 0:
            (temp / 'checks.runtimeconfig.json').write_text(json.dumps({'runtimeOptions': {'tfm': 'net8.0', 'framework': {'name': 'Microsoft.NETCore.App', 'version': refs.parents[1].name}}}))
            command = [str(dotnet), str(dll), '--mode', args.mode, '--months', str(args.months), '--seeds', args.seeds, '--out', str(out)]
            if args.inputs:
                command += ['--inputs', str(args.inputs.resolve())]
                meta['observation_inputs'] = {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in args.inputs.glob('seed-*.json')}
            with (out / 'run.stdout').open('wb') as stdout, (out / 'run.stderr').open('wb') as stderr:
                result = subprocess.run(command, stdout=stdout, stderr=stderr, env=dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT='1'))
            meta['exit_code'] = result.returncode
            meta['checks'] = load(out / 'checks.json') if (out / 'checks.json').exists() else None
        (out / 'run.json').write_text(json.dumps(meta, sort_keys=True, indent=2) + '\n', encoding='utf-8')
        print(json.dumps(meta, ensure_ascii=False))
        return meta.get('exit_code', build.returncode)


def main():
    here = Path(__file__).resolve()
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest='command', required=True)
    p = commands.add_parser('inspect'); p.add_argument('--audit', type=Path, required=True); p.add_argument('--opening', type=Path, required=True); p.add_argument('--out', type=Path, required=True)
    p = commands.add_parser('compare-baseline'); p.add_argument('--baseline', type=Path, required=True); p.add_argument('--candidate', type=Path, required=True); p.add_argument('--out', type=Path, required=True)
    p = commands.add_parser('run'); p.add_argument('--source-tree', type=Path, required=True); p.add_argument('--revision', default='HEAD'); p.add_argument('--working-tree', action='store_true', help='Freeze and explicitly label an uncommitted candidate source snapshot'); p.add_argument('--sdk', type=Path, default=here.parents[2] / 'dotnet-sdk'); p.add_argument('--out', type=Path, required=True); p.add_argument('--mode', choices=('baseline', 'quick', 'candidate', 'resume'), default='candidate'); p.add_argument('--months', type=int, default=72); p.add_argument('--seeds', default='0,7,29'); p.add_argument('--inputs', type=Path, help='Recheck same-source observations and run feedback forks without repeating the ordinary multi-seed simulations')
    args = parser.parse_args()
    return inspect(args) if args.command == 'inspect' else compare_baseline(args) if args.command == 'compare-baseline' else run(args)


if __name__ == '__main__':
    raise SystemExit(main())
