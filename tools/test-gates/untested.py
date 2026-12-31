#!/usr/bin/env python3
"""The methods no test ran, from the coverage files of a run (gates.py --all --run --coverage): where a test is missing, without a reading of the code.

    python tools/test-gates/untested.py                    # the count of each project, then the methods with the most branches that nothing ran
    python tools/test-gates/untested.py --top 80 PEMS.Web/Definitions

A method that ran in one lane has run. Standard library only."""
import argparse, glob, os, sys
import xml.etree.ElementTree as ElementTree
from collections import defaultdict

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
RESULTS = os.path.join(ROOT, 'TestResults', 'gates')
PROJECTS = ('PEMS.Web/', 'PEMS.Application/', 'PEMS.Persistence/', 'PEMS.Infrastructure/', 'PEMS.Domain/', 'PEMS.UI/', 'PEMS.Shared/')
NOT_OURS = ('/Migrations/', '/obj/')


def read(files):
    """{(file, line of the method): [name, branches, {line: hits}]} over all coverage files."""
    methods = {}
    for file in files:
        for _, item in ElementTree.iterparse(file):
            if item.tag != 'class':
                continue
            path = item.get('filename', '').replace('\\', '/')
            path = path.split(os.path.basename(ROOT) + '/')[-1]
            if path.startswith(PROJECTS) and not any(n in path for n in NOT_OURS):
                for method in item.iter('method'):
                    lines = {int(l.get('number')): int(l.get('hits')) for l in method.iter('line')}
                    if lines:
                        name = item.get('name').split('.')[-1] + ' ' + method.get('name')
                        known = methods.setdefault((path, min(lines)), [name, 0, defaultdict(int)])
                        known[1] = max(known[1], int(float(method.get('complexity') or 0)))
                        for line, hits in lines.items():
                            known[2][line] += hits
            item.clear()
    return methods


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('folder', nargs='?', default='')
    ap.add_argument('--top', type=int, default=40)
    args = ap.parse_args()
    files = glob.glob(os.path.join(RESULTS, '**', '*.cobertura.xml'), recursive=True)
    if not files:
        print('No coverage file: run gates.py with --coverage first.')
        return 1
    methods = {k: v for k, v in read(files).items() if k[0].startswith(args.folder)}
    count = defaultdict(lambda: [0, 0, 0, 0])
    for (path, _), (_, _, lines) in methods.items():
        row = count[path.split('/')[0]]
        ran = sum(1 for h in lines.values() if h)
        row[0] += len(lines); row[1] += ran; row[2] += 1; row[3] += not ran
    for project, (lines, ran, all_, never) in sorted(count.items()):
        print(f'{project:22} {ran * 100 // max(lines, 1):3}% of {lines} lines ran, {never} of {all_} methods never')
    never = sorted(((branches, path, line, name) for (path, line), (name, branches, lines) in methods.items() if not any(lines.values())), reverse=True)
    print()
    for branches, path, line, name in never[:args.top]:
        print(f'{branches:4}  {path}:{line}  {name}')
    return 0


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    sys.exit(main())
