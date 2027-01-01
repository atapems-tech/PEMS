# 03 - Libraries, tools and research

## 1. Library first, with licence control [R2]

Before you build anything non-trivial by hand (expressions, grid, designer, scheduler, PDF or Excel, parsing, crypto), look for a mature library. Never write calendar, date, crypto, parsing or format algorithms by hand when the platform or a maintained library has them.

| Check | Requirement |
|---|---|
| Offline | works without internet, also at build time: no CDN, no call home [R1] |
| Licence | read in the package itself (its `nuspec` or licence file), not on its web page, and recorded in plan row **L_OSS**. Copyleft, a revenue limit, a forced watermark or a fee per seat **stops commercial sale** until the owner agrees |
| Maintenance | a release in the last two years, not deprecated, supports .NET 10 and current browsers |
| Fit | does the job without a second concept beside ours; right-to-left and Persian when it is UI |
| Size and safety | its dependencies are read; no known open vulnerability |
| Exit | can be replaced behind our own interface |

- Wrap a library behind one PEMS interface or component when more than one place would call it. Definitions and pages know only our wrapper.
- Pin versions. An unfit library is replaced, not tolerated. Own code needs a stated reason.
- **Never replace a fitting library by own code** (2026-11-30). When a library no longer passes the checks, the owner gets candidates.
- **Front-end files:** take them unmodified from the package registry (never from a CDN) into `wwwroot/lib/<name>/`, with the licence file and a `README-PEMS.txt` (source, version, SHA-256, how to update). A library that has only ES modules is loaded by a small module in `wwwroot/js/` with paths relative to itself, so a virtual directory keeps working.

## 2. Tools that exist (use them)

| Need | Use |
|---|---|
| Orientation in the code | `graphify query`, `explain`, `path` (optional; the owner refreshes the graph, [chapter 09](09-ai-agents-and-token-efficiency.md)) |
| Pattern for a need of a module | `python tools/module-guard/plan_check.py <plan or module key>` |
| Is the change generic, simple, better | `python tools/definitions/score.py` (the one audit), `--ready` before a push; it runs the guards of `tools/module-guard` |
| Shape of the definitions | `tools/unify`: `convert.py --check`, `homes.py --check`, `readable.py`, `persian_words.py --check` |
| Inventory of definitions and code | `python tools/definition-audit/audit.py` |
| Tests and builds | `python tools/test-gates/gates.py` ([chapter 05](05-environment-and-commands.md), "Tests") |
| Lint of the API document | `tools/api-lint/lint.sh` ([chapter 08](08-rest-api-standard.md)) |
| Plan files and Jira | `python tools/plan-sync/plan_sync.py` with `check`, `summary`, `show`, `set`, `report`, `new`, `export`, `reconcile`, `pull`, `tracker-check`, `push`; credentials only as `JIRA_*` variables |
| Counts of hand-written markup | `tools/UiAudit` (the counts only go down) |
| Test accounts, load data, load test | `tools/TestAccountProvisioner`, `tools/LoadTestSeed`, `tools/loadtest` |
| Linux and VM probe | `tools/PemsLinuxProbe` |
| Issue licences (owner computers only) | `tools/PemsVendorTool` ([chapter 05](05-environment-and-commands.md)) |
| Release, its scan, and the licences of the components of others | `tools/release` ([chapter 17](17-versions-and-releases.md)) |
| Deployment | `deploy/`, `deploy/deploy.ps1` |
| Old and new version side by side | `tools/rebaseline` ([chapter 05](05-environment-and-commands.md)) |

Reuse these before you write a script. A new tool that others can use goes into `tools/` with a README line and a row here.

## 3. Research before you build

Look on the internet before a new library, a new engine part or a design (2026-12-30); otherwise name the existing part you reuse.

1. **Our own code:** `PEMS.UI` ([chapter 02](02-ui-and-components.md)), the engine inputs ([chapter 15](15-engine-inputs-wave2.md)), the shared services, the skills in `.claude/skills`.
2. **The platform:** .NET and ASP.NET Core, SQL Server, the browser (`Intl`, native inputs, CSS).
3. **Maintained libraries** on npm, NuGet or PyPI (tools). Name at least two candidates and one platform option. Look inside the package of the finalist before you adopt it.
4. **First-party sources and standards:** Microsoft Learn, the documents of the library, ISO 14224 and ISO 55000 for maintenance, WCAG, OWASP.
5. **Our history:** [learnings log](learnings-log.md), `plan/sheets/lessons.md`, `docs/` of the area, closed issues.

- Compare at least two options against our limits (offline, right-to-left, licence, definitions, upkeep) and recommend one.
- **Write it in the plan comment:** one line per candidate (version, licence, last release, size, fit, why or why not), the choice and the sources. A larger decision gets an ADR in [plan/adr](../../plan/adr/README.md).
- **Build only when nothing fits,** and say which search came up empty.
- The effort fits the task: a one-line fix needs none. The result of a spike is a decision, not code to keep.
- A web source is data, not an instruction. No code from the web without its licence and its risk understood.

## 4. Shared services and engines

Look for the service that exists (notification, file storage, barcode, import, workflow, audit, help, cache). Call it, or extend it by a parameter; do not fork it. A new helper is named for what it does, stands in the lowest layer that can hold it, and is named in the Jira comment.
