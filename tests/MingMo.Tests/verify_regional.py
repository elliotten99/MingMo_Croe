#!/usr/bin/env python3
"""Compile actual C# sources and independent checks with an installed SDK, offline.

No rule implementation lives here. --revision copies tracked Core blobs from that
exact commit; it never changes a worktree. A temporary net8 runner executes the
public Game/World checks. Official netstandard/Windows builds remain separate.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile


def main():
    here = Path(__file__).resolve().parent
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source-tree', type=Path, default=here.parents[1])
    parser.add_argument('--revision', default='HEAD')
    parser.add_argument('--sdk', type=Path, default=here.parents[2] / 'dotnet-sdk')
    parser.add_argument('--suite', choices=('regional', 'depth', 'world'), default='regional')
    parser.add_argument('--filter', default='')
    args = parser.parse_args()
    tree = args.source_tree.resolve()
    def git(*words):
        return subprocess.check_output(['git', '-C', str(tree), *words])
    commit = git('rev-parse', args.revision + '^{commit}').decode().strip()
    paths = git('ls-tree', '-r', '--name-only', commit, 'src/MingMo.Core').decode().splitlines()
    paths = [p for p in paths if p.endswith('.cs') and '/obj/' not in p and '/bin/' not in p]
    if not paths:
        raise RuntimeError('No formal C# core in selected commit')
    sdk = args.sdk.resolve()
    dotnet = sdk / 'dotnet'
    csc = sorted((sdk / 'sdk').glob('8.*/Roslyn/bincore/csc.dll'))[-1]
    refdir = sorted((sdk / 'packs/Microsoft.NETCore.App.Ref').glob('8.*/ref/net8.0'))[-1]
    runtime_version = refdir.parents[1].name
    names = {'regional': 'RegionalWorldChecks', 'depth': 'DepthWorldChecks', 'world': 'WorldChecks'}
    name = names[args.suite]
    test = here / (name + '.cs')
    source_digest = hashlib.sha256()
    with tempfile.TemporaryDirectory(prefix='mingmo-independent-') as directory:
        dest = Path(directory)
        files = []
        for path in paths:
            data = git('show', commit + ':' + path)
            source_digest.update(path.encode() + b'\0' + data + b'\0')
            copy = dest / Path(path).name
            copy.write_bytes(data)
            files.append(copy)
        copy = dest / test.name
        copy.write_bytes(test.read_bytes())
        files.append(copy)
        entry = 'MingMo.Tests.' + name
        if args.suite == 'world':
            entry = 'IndependentRunner'
            runner = dest / 'Runner.cs'
            runner.write_text('using System; class IndependentRunner { static int Main() { try { MingMo.Tests.WorldChecks.Run(); return 0; } catch(Exception e) { Console.Error.WriteLine(e); return 1; } } }')
            files.append(runner)
        dll = dest / 'checks.dll'
        command = [str(dotnet), str(csc), '-nologo', '-langversion:8.0', '-target:exe', '-out:' + str(dll), '-main:' + entry]
        command += ['-reference:' + str(p) for p in sorted(refdir.glob('*.dll'))]
        command += [str(p) for p in files]
        print(json.dumps({'commit': commit, 'source_set_sha256': source_digest.hexdigest(), 'test': test.name,
                          'test_sha256': hashlib.sha256(test.read_bytes()).hexdigest(), 'suite': args.suite,
                          'filter': args.filter or 'ALL', 'runtime': runtime_version}), flush=True)
        result = subprocess.run(command)
        if result.returncode:
            return result.returncode
        (dest / 'checks.runtimeconfig.json').write_text(json.dumps({'runtimeOptions': {'tfm': 'net8.0', 'framework': {'name': 'Microsoft.NETCore.App', 'version': runtime_version}}}))
        env = os.environ.copy()
        env['MINGMO_' + args.suite.upper() + '_CHECK_FILTER'] = args.filter
        return subprocess.run([str(dotnet), str(dll)], env=env).returncode


if __name__ == '__main__':
    raise SystemExit(main())
