#!/usr/bin/env python3
"""The tests of a batch, and the heavy run (guideline 05 "Tests").

    python tools/test-gates/gates.py                 # what the light run of this batch would run: every change since origin/main
    python tools/test-gates/gates.py --run           # builds once and runs it, in two lanes beside each other
    python tools/test-gates/gates.py --all --run     # the heavy run: every test there is; once, at the end or before a release
    python tools/test-gates/gates.py --all --run --coverage      # the same, and untested.py tells afterwards which methods no test ran
    python tools/test-gates/gates.py --files PEMS.UI/Tables/PemsTable.cs    # for these files; --base <revision> for another start
    python tools/test-gates/gates.py --learn a.trx   # keeps the seconds of each class from the result files of a run in seconds.json

The light run takes the checks over all definitions (PATTERNS; with PEMS_TEST_CHANGED they take the changed definitions and a fixed sample of the others, TestSupport/Batch.cs),
the guards of the kind of file, and the classes that name a changed file or definition. A definition of which only texts changed brings no test of its own.
Classes that need SQL Server run when the preflight finds the local SQLEXPRESS (nothing else is accepted, DisposableSqlDatabase); else they are printed as open lines.
One run at a time on the machine: the next one waits for the lock. A lane is stopped when a test hangs; results lie in TestResults/gates (trx). It never records a snapshot. Standard library only.
"""
import argparse, contextlib, functools, glob, json, os, re, subprocess, sys, tempfile, time
import xml.etree.ElementTree as ElementTree
from collections import defaultdict

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..', '..'))
TESTS = os.path.join(ROOT, 'PEMS.Tests')
RESULTS = os.path.join(ROOT, 'TestResults', 'gates')
SECONDS = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'seconds.json')
SQL = re.compile(r'DisposableSqlDatabase|MigratedDatabaseCopy|CreateSqlServerOrThrow|EnsureRegressionDatabase|ThrowawaySqlServer')
DEFINITION = re.compile(r'PEMS\.Persistence/Definitions/System/\w+/core/(.+)\.json$')
ENGINE = re.compile(r'PEMS\.(Web|Application|Persistence)/Definitions/')
UI = re.compile(r'PEMS\.UI/|PEMS\.UI\.Tests/|\.cshtml$|wwwroot/|\.resx$|docs/guidelines')
CODE = re.compile(r'\.(cs|cshtml|csproj|resx|props)$')

# one check for every definition in place of one class for each module: they run whenever a definition or its engine changed
PATTERNS = ['ShippedContainerDraftsTests', 'DefinitionGuardTests', 'EveryTextEditedTests', 'SurfaceParityTests', 'RecordReadPermissionTests', 'PipelinePermissionTests', 'AskedRightsTests', 'ShownColumnsTests', 'StartRowsTests', 'NavigationBadgesShippedTests']
# (path, test classes that guard this kind of file); a folder of PEMS.Tests stands for its classes
GUARDS = [
    (r'\.cshtml$|SharedResource.*\.resx$|Localizer', ['LocalizationKeyCoverageTests', 'ShellAccessibilityTests']),
    (r'wwwroot/css/.*\.css$|tokens\.css$|pems-themes|pems-glass', ['ThemeContrastTests', 'ThemeSystemTests', 'PremiumGlassSystemTests']),
    (r'PEMS\.Web/Api/|PEMS\.Web/(Program|Configuration/.*)\.cs$', ['Api/']),
    (r'PEMS\.Application/Validation/|ValidationMessages|FIELD_VALIDATION_CATALOG', ['Validation/']),
    (r'PEMS\.Web/Diagnostics/|PemsExceptions|StatusPage', ['TraceIdTests', 'ErrorMapperTests']),
]


def sql_preflight():
    """(doable, reason): can the SQL Server tests run here? They need the local SQLEXPRESS instance (see DisposableSqlDatabase) or PEMS_TEST_CONNECTION pointing at it."""
    conn = os.environ.get('PEMS_TEST_CONNECTION')
    server = '.\\SQLEXPRESS'
    if conn:
        m = re.search(r'(?:Server|Data Source)=([^;]+)', conn, re.I)
        server = m.group(1) if m else server
    try:
        r = subprocess.run(['sqlcmd', '-S', server, '-E', '-C', '-l', '4', '-Q', "SELECT CAST(SERVERPROPERTY('Edition') AS nvarchar(100))", '-h', '-1'], capture_output=True, text=True, timeout=15)
    except FileNotFoundError:
        return False, 'sqlcmd is not installed, so SQL Server cannot be checked'
    except subprocess.TimeoutExpired:
        return False, f'SQL Server instance {server} did not answer in 15 s'
    if r.returncode != 0:
        return False, f'no SQL Server instance {server} (the disposable-database guard accepts only the local SQLEXPRESS)'
    if 'express' not in r.stdout.lower():
        return False, f'{server} is not an Express edition (the guard refuses it)'
    return True, f'{server} answers'


def git(*args):
    return subprocess.run(['git', *args], cwd=ROOT, capture_output=True, text=True, encoding='utf-8', errors='replace').stdout.splitlines()


def changed_files(base):
    files = set(git('diff', '--name-only', f'{base}...HEAD')) | set(git('diff', '--name-only', 'HEAD')) | set(git('ls-files', '--others', '--exclude-standard'))
    return sorted(f for f in files if f and '/bin/' not in f and '/obj/' not in f)


def parts_of(text):
    """The definitions of a file: the model or module itself (under '') and each workflow or screen it holds, by key."""
    payload = json.loads(text)['payload'] if text.strip() else {}
    held = {key: entry for section in ('workflows', 'screens') for key, entry in payload.get(section, {}).items()}
    return held | {'': {name: part for name, part in payload.items() if name not in ('workflows', 'screens')}}


@functools.lru_cache(None)
def changed_definitions(file, base):
    """The keys of the definitions that changed in a definition file: a changed screen names itself, not its whole module."""
    path = os.path.join(ROOT, file)
    now = parts_of(open(path, encoding='utf-8-sig').read() if os.path.exists(path) else '')
    was = parts_of(subprocess.run(['git', 'show', f'{base}:{file}'], cwd=ROOT, capture_output=True, encoding='utf-8-sig').stdout or '')
    return {key or DEFINITION.search(file)[1] for key in now.keys() | was.keys() if now.get(key) != was.get(key)}


def test_classes():
    """{class name: (file, source text)} for every test class of PEMS.Tests."""
    found = {}
    for dirpath, dirs, names in os.walk(TESTS):
        dirs[:] = [d for d in dirs if d not in ('bin', 'obj')]
        for n in names:
            if not n.endswith('.cs'):
                continue
            path = os.path.join(dirpath, n)
            text = open(path, encoding='utf-8-sig', errors='ignore').read()
            for m in re.finditer(r'public\s+(?:sealed\s+|static\s+|partial\s+)*class\s+(\w+)', text):
                if re.search(r'\[(Fact|Theory)', text):
                    found[m.group(1)] = (os.path.relpath(path, TESTS).replace('\\', '/'), text)
    return found


def texts_only(base):
    """The changed definitions of which nothing but lines of texts changed."""
    changed = defaultdict(list)
    for line in git('diff', '-U0', base, '--', 'PEMS.Persistence/Definitions/System'):
        if line.startswith('+++ '): lines = changed[line[6:]]
        elif changed and re.match(r'[+-](?!-- )', line): lines.append(line[1:].strip())
    text = re.compile(r'("[\w-]+"\s*:\s*)?(\{\s*)?"(fa|en)"\s*:.*')
    return {file for file, lines in changed.items() if lines and all(text.fullmatch(l) for l in lines)}


def seconds():
    return json.load(open(SECONDS, encoding='utf-8')) if os.path.exists(SECONDS) else {}


def learn(files):
    """Keeps the seconds of each class from the result files (trx) of a run."""
    ns, found = '{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}', defaultdict(float)
    for file in files:
        for result in ElementTree.parse(file).getroot().iter(ns + 'UnitTestResult'):
            h, m, s = (result.get('duration') or '0:0:0').split(':')
            found[result.get('testName').split('(')[0].split('.')[-2]] += int(h) * 3600 + int(m) * 60 + float(s)
    known = seconds() | {name: round(value, 1) for name, value in found.items()}
    with open(SECONDS, 'w', encoding='utf-8', newline='\n') as out:
        out.write('{\n' + ',\n'.join(f'  "{k}": {v}' for k, v in sorted(known.items())) + '\n}\n')
    print(f'{len(found)} class(es) learned, {len(known)} known.')


def lanes(classes, count):
    """The classes in lanes of about equal length: the longest first, each to the lane with the least to do."""
    known, out = seconds(), [[0.0, []] for _ in range(count)]
    for name in sorted(classes, key=lambda c: (-known.get(c, 2.0), c)):
        lane = min(out, key=lambda l: l[0])
        lane[0] += known.get(name, 2.0)
        lane[1].append(name)
    return out


def names_for(file, base):
    """The strings a test would use to refer to a changed file."""
    if DEFINITION.search(file):
        return {f'"{key}"' for key in changed_definitions(file, base)}
    out = {file.replace('\\', '/')}
    parts = file.replace('\\', '/').split('/')
    if 'Views' in parts:                                  # Views/Task/Index.cshtml, Areas/Warehouse/Views/X/Y.cshtml
        out.add('/'.join(parts[parts.index('Views'):]))
    stem = os.path.splitext(parts[-1])[0]
    if file.endswith('Controller.cs'):
        out.add(stem)
    if file.endswith('.cs') and stem not in ('Program',):
        out.add(stem)
    return {o for o in out if len(o) > 6}


def choose(files, base):
    """The classes the light run takes for the changed files, each with its reason."""
    classes, chosen, only_texts = test_classes(), {}, texts_only(base)
    for pattern, guards in GUARDS:
        if any(re.search(pattern, f) for f in files):
            for guard in guards:
                chosen |= {c: 'guard' for c, (path, _) in classes.items() if c == guard or guard.endswith('/') and path.startswith(guard)}
    if any(DEFINITION.search(f) or ENGINE.search(f) for f in files):
        chosen |= {c: 'every definition' for c in PATTERNS}
    for file in files:
        for name in () if file in only_texts else names_for(file, base):
            chosen |= {c: f'names {os.path.basename(file)}' for c, (_, text) in classes.items() if c not in chosen and name in text}
    return chosen


@contextlib.contextmanager
def one_at_a_time():
    """Holds the lock of the machine: two builds beside each other take all its memory. It ends with the process, also when that is stopped."""
    with open(os.path.join(tempfile.gettempdir(), 'pems-build.lock'), 'a+b') as file:
        while True:
            try:
                file.seek(0)
                if os.name == 'nt':
                    import msvcrt
                    msvcrt.locking(file.fileno(), msvcrt.LK_NBLCK, 1)
                else:
                    import fcntl
                    fcntl.flock(file, fcntl.LOCK_EX | fcntl.LOCK_NB)
                break
            except OSError:
                time.sleep(5)
        yield


def run_lane(number, criterion, env, minutes, coverage=False):
    """Starts one lane: its own test host and its own regression database, so two lanes do not meet."""
    settings = os.path.join(RESULTS, f'lane{number}.runsettings')
    with open(settings, 'w', encoding='utf-8') as out:      # a long filter does not fit on a command line
        out.write('<RunSettings><RunConfiguration><TestCaseFilter>' + criterion.replace('&', '&amp;') + '</TestCaseFilter></RunConfiguration>'
                  '<xUnit><MaxParallelThreads>2</MaxParallelThreads></xUnit></RunSettings>')
    if number > 1 and 'PEMS_TEST_CONNECTION' not in env:
        env = env | {'PEMS_TEST_CONNECTION': f'Server=localhost\\SQLEXPRESS;Database=PEMSDB_RegressionTest{number};Trusted_Connection=True;TrustServerCertificate=True'}
    log = open(os.path.join(RESULTS, f'lane{number}.txt'), 'w', encoding='utf-8')
    return subprocess.Popen(['dotnet', 'test', 'PEMS.Tests', '--no-build', '--nologo', '--settings', settings, '--logger', f'trx;LogFileName=lane{number}.trx', '--results-directory', RESULTS,
                             '--blame-hang', '--blame-hang-timeout', f'{minutes}m', '--blame-hang-dump-type', 'none', *(['--collect', 'Code Coverage;Format=cobertura'] if coverage else [])], cwd=ROOT, env=env, stdout=log, stderr=subprocess.STDOUT)


def results(count):
    """The counts of the lanes and the names of the failed tests, read from the result files."""
    ns, total, failed = '{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}', 0, []
    for number in range(1, count + 1):
        for result in ElementTree.parse(os.path.join(RESULTS, f'lane{number}.trx')).getroot().iter(ns + 'UnitTestResult'):
            total += 1
            if result.get('outcome') == 'Failed':
                failed.append(result.get('testName'))
    return total, failed


def run(shares, ui, changed, everything, coverage=False):
    os.makedirs(RESULTS, exist_ok=True)
    for old in glob.glob(os.path.join(RESULTS, '**', '*.cobertura.xml'), recursive=True) if coverage else ():
        os.remove(old)      # what an earlier run reached says nothing about this one
    env = {k: v for k, v in os.environ.items() if k not in ('PEMS_GOLDEN_RECORD', 'PEMS_TEST_CHANGED')} | ({} if everything else {'PEMS_TEST_CHANGED': changed})
    env |= {'UseSharedCompilation': 'false', 'MSBUILDDISABLENODEREUSE': '1', 'DOTNET_gcServer': '0', 'DOTNET_CLI_TELEMETRY_OPTOUT': '1'}   # the compiler gives its memory back
    criteria = ['|'.join(f'FullyQualifiedName~.{c}.' for c in names) for _, names in shares]
    if everything and len(shares) > 1:      # the last lane takes what no other one names, so no test is left out
        criteria[-1] = '&'.join(f'FullyQualifiedName!~.{c}.' for _, names in shares[:-1] for c in names)
    if subprocess.run(['dotnet', 'build', 'PEMS.slnx' if everything or ui else 'PEMS.Tests', '--nologo', '-v', 'q', '-clp:ErrorsOnly', '-m:2', '-nodeReuse:false'], cwd=ROOT, env=env).returncode:
        print('The build is red; no test ran.')
        return 1
    started = [run_lane(i, criterion, env, 30 if everything else 15, coverage) for i, criterion in enumerate(criteria, 1)]
    codes = [lane.wait() for lane in started]
    total, failed = results(len(shares)) if shares else (0, [])
    print(f'PEMS.Tests: {total} tests, {len(failed)} failed' + ''.join('\n  ' + name for name in sorted(failed)))
    if ui:
        codes.append(subprocess.run(['dotnet', 'test', 'PEMS.UI.Tests', '--no-build', '--nologo', '--results-directory', RESULTS, *(['--collect', 'Code Coverage;Format=cobertura'] if coverage else [])], cwd=ROOT, env=env).returncode)
    print('Green.' if not any(codes) else f'RED. Logs: {RESULTS}')
    return 1 if any(codes) else 0


def main():
    sys.stdout.reconfigure(encoding='utf-8', errors='replace')    # a failed test may print Persian, also into a file
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('--base', default='origin/main')
    ap.add_argument('--files', nargs='*')
    ap.add_argument('--run', action='store_true', help='build once and run what is chosen')
    ap.add_argument('--all', action='store_true', help='the heavy run: every test')
    ap.add_argument('--coverage', action='store_true', help='measure which code runs; untested.py tells what no test reached')
    ap.add_argument('--lanes', type=int, default=2)
    ap.add_argument('--learn', nargs='+', metavar='TRX', help='keep the seconds of each class from result files')
    args = ap.parse_args()
    if args.learn:
        learn(args.learn)
        return 0
    files = [f.replace('\\', '/') for f in (args.files if args.files is not None else changed_files(args.base))]
    classes = test_classes()
    chosen = dict.fromkeys(classes, 'all') if args.all else choose(files, args.base)
    ui = args.all or any(UI.search(f) for f in files)
    if not chosen and not ui and not any(CODE.search(f) for f in files):
        print('Documents or tools only: no .NET test applies.')
        return 0
    can, reason = sql_preflight()
    open_lines = [] if can else sorted(c for c in chosen if SQL.search(classes[c][1]))
    changed = ','.join(sorted({key for f in files if DEFINITION.search(f) for key in changed_definitions(f, args.base)}))
    shares = [share for share in lanes([c for c in chosen if c not in open_lines], args.lanes) if share[1]]
    print(f'{len(files)} changed files, {len(chosen)} test classes' + (', the UI tests' if ui else '') + f'. SQL Server: {reason}.')
    for length, names in shares:
        print(f'{length / 60:.0f} min\t' + (f'{len(names)} classes' if args.all else '|'.join(names)))
    if open_lines:
        print('Open lines for the QA checklist (not run here): ' + ', '.join(open_lines))
    if not args.run:
        return 0
    with one_at_a_time():
        return run(shares, ui, changed, args.all, args.coverage)


if __name__ == '__main__':
    sys.exit(main())
