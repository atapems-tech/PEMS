# 05 - Environment and commands

The section "Tests" is the one home of all rules about tests and builds.

## Prerequisites

.NET 10 SDK, a local SQL Server Express, Python 3 (standard library only) for the tools, Node only for `tools/UiAudit`, `tools/api-lint` and the script tests, the `gh` CLI. A cloud session: see below.

## Run

```bash
cp env/local.secrets.env.example env/local.secrets.env   # connection string and administrator password
dotnet run --project PEMS.Web                            # http://localhost:5089
```

- The first start on an empty database creates it, installs the schema and everything the definitions bring (a few minutes).
- `PEMS_ENV` selects `local`, `docker`, `demo`, `uat` or `production-<customer>`; a real environment variable wins over the file ([env/README.md](../../env/README.md)).
- **Old and new version side by side:** `npm run rebaseline:start` and `rebaseline:stop`, by [tools/rebaseline](../../tools/rebaseline/README.md). Such an instance is never open to the internet and never stands on a working database.

## Tests

### What a test is for (2026-12-29)

- **It runs something and checks the outcome:** an engine, a rule, a formula, a step of a workflow, an import, a query. A test that reads a definition and compares it with the same words finds no fault and breaks at every right edit.
- **One check for all definitions, not one class for each module.** A rule every definition keeps (a list has a right, a link has a target, a text has two languages, a must-fill column has a value) is one test over the package, like `DefinitionGuardTests`, `StartRowsTests` or `ShippedSearchSqlTests`. Engines are tested with small made-up definitions, not with the shipped ones.
- **A module gets a test only for a rule of its own:** money, stock, a number, a calculation, a step nobody else has. The test gives values and checks the result. One quantity has one rule, and its invariant (ordered = received + outstanding) is the test.
- **Always keep** tests of access rights and refusals, separation of duties, secrets and uploads, stored data and its conversion, money and stock, numbering, and the upgrade of an installed database.
- **Do not test the past:** no test that a class, a page or an operation is gone, and no name that speaks of an old service. `module_code.py` and `DefinitionGuardTests` hold that for the whole program.
- **The content of the definitions** is held by the surface snapshots (`SurfaceParityTests`). A changed snapshot is read line by line in the pull request: each changed line is meant, or it is a fault.
- **Every fixed bug has a check that would have found it**, over all definitions when the fault can occur in each.
- **A guard test is trusted only after it was seen red** with its guard switched off.
- **A test or script that scans source files** covers every root and both line endings, tests its own pattern on a hit and a near miss, and is compared once with a simple count.
- **A stand-in in memory has no must-fill columns, unique keys, filtered indexes, foreign keys, row versions, retry or SQL errors.** What depends on them has a test on SQL Server; for a conflict it changes the row between the read and the save.
- **A test is deleted** only when it checks the past, repeats a definition's words, or another kept test proves the same; the pull request names which. A test of rights, stored data, money, stock or upgrade is never deleted without a replacement. A kept assertion is never loosened.
- **Names** say the behaviour in a sentence. A summary has at most two lines, with the issue key when it helps.

### When tests run

Which check a task needs before its start and after its end: [chapter 16](16-criteria-and-checks.md) section 4.

- **Light, once per batch, before the merge:** one build, the checks over all definitions, the guards of each kind of changed file, and the classes that name a changed file or definition. Nobody asks before the light run. A job itself builds nothing.
- **Heavy, once, at the end of the whole work or before a release:** on a quiet machine and a clean checkout, with the counts in one comment. It needs the owner's go once for the work, not per batch.
- **A red test** is read before anything else runs: a fault in the product, a fault in the test, or an intended change. The fault is repaired at its cause; the test is never loosened to become green. Then only the failed classes run again.
- **A build break on `main`** is repaired at once, in its own commit, before other work.
- **What did not run** stands as an open line with its command on the QA checklist ([chapter 07](07-qa-check-in-the-ui.md) section 1b). A merge never waits for a test this machine cannot run, and a stopped run is never reported as a result.

### How to run them

`tools/test-gates/gates.py` is the one tool, for both runs. It holds the build lock of the machine, builds once, and runs the tests in two lanes, each with its own test host and its own regression database.

```bash
python tools/test-gates/gates.py                 # prints what the light run would run: every change since origin/main
python tools/test-gates/gates.py --run           # the light run
python tools/test-gates/gates.py --all --run     # the heavy run: every test
python tools/test-gates/gates.py --files <paths> --run     # only for these files; --base <revision> for another start
python tools/test-gates/gates.py --learn <trx files>       # keeps the seconds of each class
```

- **One build at a time on the machine:** the tool waits for its lock, so start it in the background and no other build beside it. Never edit a compiled file while it runs; one worktree per batch.
- **Join `main` before the run.** Results and logs lie in `TestResults/gates`.
- **Read `ShippedContainerDraftsTests` first** (the shipped definitions load): while it is red, the other red tests say little.
- **A new or changed test counts only when its name is in the run.** A run with no more tests than before did not run it.
- The list comes from the changed files each time; it never grows by hand. A new guard for a kind of file goes into `GUARDS` or `PATTERNS` of the tool.
- **SQL classes** run when the tool finds the local SQLEXPRESS; otherwise it prints them as open lines. Stop a run when free memory falls under 1.5 GB or a lane of the light run passes 20 minutes. A run that was cut proves nothing: split it with `--files`.
- **One class again,** after a build that holds your last edit: `dotnet test PEMS.Tests --no-build --filter "FullyQualifiedName~.DefinitionGuardTests."`. Exact class names, several in one filter; no word filters such as `~Letter`.
- **Snapshots:** the tool never records. Record only after the difference was read and is meant: run the class alone with `PEMS_GOLDEN_RECORD=1` (`PEMS_RATCHET_RECORD=1` for the ratchet of `PEMS.UI.Tests`), then again without the variable, and commit only the files that really changed. After joining `main`, record the ratchet again and keep both sides of a conflict in `CHANGELOG.md` and the registries.
- **Start each batch once** on a copy of an older, converted database, read the log and use the new part once: tests in memory do not see old data.
- A failure from a missing server or a busy machine is no result; run a test that depends on load again alone. A failure from the code is repaired, never listed away.

### Keep them light

- Read the package through `ShippedDefinitions` (worked out once for a run); take a database from `DisposableSqlDatabase` (a copy of one migrated database).
- A class that needs more than a minute gets a cheaper way, or a reason in its summary. `gates.py --learn` keeps the times in `tools/test-gates/seconds.json`; no document repeats them.
- No test depends on time, load, the order of attributes, or another test.
- Dated test rows are saved, then their created date is set and saved again, because the context stamps every new row with today.
- At the end of a batch, near copies become one test with several cases.

### SQL tests need a local SQLEXPRESS

- The guard in `DisposableSqlDatabase` accepts only a local instance named `SQLEXPRESS`, Express edition, Windows sign-in, and databases with a throw-away name. **It is never loosened.** Other instances and LocalDB are refused.
- `PEMS_TEST_CONNECTION` may only name such an instance, and always with a `Database=` (default `PEMSDB_RegressionTest`). Never a working database or the converted test database.
- Set-up, once per machine, in an elevated PowerShell: `winget install Microsoft.SQLServer.2022.Express --custom "/ACTION=Install /INSTANCENAME=SQLEXPRESS /FEATURES=SQLENGINE /IACCEPTSQLSERVERLICENSETERMS /QS /SQLSYSADMINACCOUNTS=<DOMAIN\user> /TCPENABLED=0"`. Check: `sqlcmd -S .\SQLEXPRESS -E -Q "SELECT @@VERSION"`.

### Migration gate

```bash
export ConnectionStrings__PEMSConnection='Server=localhost;Database=PEMS_ModelCheck;Trusted_Connection=True;TrustServerCertificate=True'   # a dummy, the gate does not connect
dotnet ef migrations has-pending-model-changes --project PEMS.Migrations --startup-project PEMS.Web --no-build   # "No changes have been made to the model"
```

Rules for migrations: [chapter 01](01-engineering-standards.md) section 3.

## A restart applies everything

**Starting the program once after a pull or deploy is all a database needs** (2026-12-23): no SQL file, no "run this once", no second restart. A job that cannot meet this says so in its report.

| What changes | Where it goes | Never |
|---|---|---|
| table or column of an EF entity, a data move, a drop | a migration in `PEMS.Migrations` | a script, `EnsureCreated` |
| table or column of a model | the definition; the program adds it | a migration |
| column of a table a model adopted | a guarded migration (`IF COL_LENGTH(...) IS NULL ALTER TABLE ... ADD`) | a field without its column |
| definitions, rights, value lists, starting rows, menu | the shipped definition files | a C# seeder |
| a retired screen or model | it is no longer shipped | a delete script |

### Seeds and migrations (owner 2027-01-01, SCRUM-1562)

The files in `PEMS.Persistence/Definitions/System` are **seeds**: the starting state the installer writes into an empty database. The running program reads only the database.

1. **Nothing changes a database directly:** no agent, no SQL by hand, no script, a test copy included. Reading is free.
2. **Once the seeds are final** (after the three batches of SCRUM-1560) they are not changed any more. Every later change is a migration: a table, a column, a definition, a row.
3. **Migrations run at every restart of the server, by themselves.** The check is one look at the names that are applied already; a request never checks. No new build and no new database is needed.
4. **A migration in main is never edited, renamed or removed.** A correction is a new migration. The database keeps the name of each one that ran; only names it does not have run.
5. **Same result:** the seeds with all migrations give the same tables and definitions as a database that got the migrations one by one.

| Change | Migration |
|---|---|
| a table, column or row of the platform | EF migration in `PEMS.Migrations` |
| what stored definitions hold: a name, a form, a version | `ConversionStep` in `PEMS.Persistence/Definitions/Conversion`, recorded once per database, with its way back |
| a definition itself, as a file without code | `PEMS.Persistence/Definitions/Migrations/<yyyyMMddHHmmss>_<name>.json`; until the seeds are final a change of the seed is brought in by the next start |

**What nothing reads any more goes into the archive**, the schema `[archive]`, never a delete (`Archive.cs`, SCRUM-1566):

- once per database `LeftoversStep` moves the definitions of earlier versions that are served no more and the own tables of their models; a later clean-up is the same step with a new name;
- after a module is converted, the rights its permission set `replaces` move with their grants once every role has the new ones and no definition names the old one;
- never moved: what a person made, changed or published, a table something else reads, a definition this version ships.

The way back is `tools/definitions/archive-undo.sql`.

**Whose row is it** (SCRUM-1565):

| The product's | The customer's |
|---|---|
| the rows of a list with `"owner": "platform"`; the grants of the roles we ship (`grants` of a permission set) | the rows of a list with `"owner": "application"` or `addMissing` after the first day; settings, people, own roles, every row typed in |

- An update adds the new rows, changes the ones nobody touched, switches off those we no longer ship, and takes back a right we no longer give.
- What the customer changed or took away stays so: `ReferenceDataRowStates` remembers each row and right the product wrote. A row that is gone is not added again.
- **Change a product row in its definition** (the lists of the module in the editor, or its seed file), never on the page of its rows: there it is the customer's change. A publish writes it
  to the table, and on the machine of a developer to a migration file (`Definitions__MigrationsFolder`).

**A migration file of the definitions** (`DefinitionMigration.cs`):

```json
{
  "title": { "en": "Tasks have a due date", "fa": "کارها سررسید دارند" },
  "back": "versions",
  "changes": [
    { "kind": "model", "key": "desk.task", "at": "/payload/fields/due", "add": { "slug": "due", "type": "date" }, "after": "name" },
    { "kind": "model", "key": "desk.task", "at": "/payload/fields/name/title/en", "change": "Subject" },
    { "kind": "model", "key": "desk.task", "at": "/payload/list/old", "remove": true }
  ]
}
```

- `at` is a place in the file of the definition; an item of a list stands by its slug, key or name. Without `at` a whole definition is added (title and payload) or removed.
- `back`: `versions` (the version before stays in the history) or `backup only`.
- **Order of a start:** the migrations of the tables, the steps in code, the files of the definitions, each by name. So a definition may need a table of the same version; a table or a step that needs a definition comes one version later.
- The package of a version is its seeds with these files. A change that does not fit stops the start with the name of the file, before a definition is written, and nothing after it runs.
- Each file is recorded with its checksum (`AppliedPackages`, kind `migration`). One that is changed afterwards is told in the log and never runs again.
- What the customer changed stays, part by part. Admin > Database Update lists it; the editor shows both and takes the product's.
- `python tools/definitions/migrations.py` (in `score.py --ready`) refuses a change that edits, renames or removes a migration of main or of the last release.
- Once the seeds are final, `Definitions__MigrationsFolder` in `env/local.env` names that folder on the machine of a developer: a publish then writes its change there as such a file. Read it, name it well, commit it.

**Order of a start** (`PEMS.Web/Program.cs`), under one lock for each database (`StartLock`):

1. The definition files are read and checked; a bad file stops the start before the database is touched.
2. `database`: the database when missing, a backup when set, the pending migrations, then the install.
3. `models`: the tables of adopted models are resolved in memory, at every start.
4. `accounts`: the first administrator, only on an empty user table.
5. When the host starts: one-time moves of running approvals of older installations, and in the background the rows that follow what people write (`RowCatchUp`).

The log ends with `Start finished in N s ...`, or `Start stopped in step '...'` with the steps before it (`StartReport`). A first start after a big pull takes minutes: the site answers when it ends.

### The install

`DefinitionInstall` runs the parts of `InstallParts`: definitions (converted once when they are of an earlier version, a copy is kept), module data, access, reference lists, sidebar, and `base`, which checks that the first install is complete. The start, the page Admin > Database Update and a package all run this one step.

- **It runs once per content** (hash of the files, the build and the settings it reads; recorded in `AppliedPackages`). A run that stopped, or a part that told a problem, is taken up at the next start. A change of the customer that stays is told in the log and is no problem.
- A hook after a publish (`IDefinitionPublished`) returns its problems; they open the record again.
- A row that someone deleted comes back only by the button **Install the definitions again**. A row whose values were changed belongs to the customer and stays.
- **A new part goes into `InstallParts.All`, never into `Program.cs`.** What lives in memory goes into the step `models`, because it is lost at the next start.
- A tool that writes rights or roles past the services calls `AccessControlSeeder.SeedFromLegacyAsync` itself.

**Rules for a start step**

- It can run again without harm: it adds what is missing and compares before it writes.
- A migration never throws on data it does not like, and never needs a table that the install makes later (`OBJECT_ID(...) IS NOT NULL`).
- A one-time move records itself, in one transaction with the move.
- **On a database without accounts a problem stops the start** with its message; an update names it, goes on, and tries again at the next start.
- Known limits, not to be added to: a changed workflow of the old engine becomes a draft; a field that changes its type needs the safe type change or a migration; a login without `CREATE SCHEMA` needs that right once.

## Verification pointers

Refer to checks, do not copy them. Screens: [README.md](../../README.md) "Manual checks in the UI". Settings: [env/README.md](../../env/README.md) "Verifying settings". A deployed site: [DEPLOYMENT_README.md](../deployment/DEPLOYMENT_README.md) section 8. QA: [chapter 07](07-qa-check-in-the-ui.md).

- A changed static file (also of `PEMS.UI`) is served only after a build and a restart; check it by a request before you judge it in the browser.

## Licensing settings and the vendor tool

- `Licensing__*` stands in every `env/*.env`; `Licensing__Enforce` stays `false` until the rollout ([chapter 04](04-platform-direction.md) section 5).
- `tools/PemsVendorTool` runs on an owner's computer only, on the loopback address, with its own `vendor.env` (from `vendor.env.example`, named by `VENDOR_ENV_FILE`).
- **Try the licence on your own computer** (SCRUM-399). You use a key of your own, never the key of the owner:
  1. Start the vendor tool with a folder of your own. On the page **Keys** make a key named `dev-<your name>`.
  2. Save the text under "For the program" as `PEMS.Licensing/Crypto/development-keys.json`. Git ignores the file.
  3. Build PEMS and start it with the variable `Licensing__Enforce=true`, in PowerShell as an administrator: Windows lets nobody else make the key of an installation. Change no file in `env/`.
  4. Sign in as system administrator, copy the key of the page **Licence**, make the licence in the vendor tool and upload the file.
  5. Without the variable nothing is checked again.
- A release always checks and knows no `dev-` key: `Release.ps1` builds it without the file and the code that reads it, and `scan.py` stops a program that has one.

## The test environment of updates

One real installation on the computer of the owner, to see that an update by one file is safe before a client gets it (SCRUM-1589). **It stays**: no clean-up takes any part of it.

| Part | Where |
|---|---|
| Branch | `update-test`: `main` and one commit with the next version and a migration of its own. It is never merged into `main`. |
| Folder | `C:\titan-wt\update-test`: `source` (the checkout of the branch), `versions` (with their installers), `files` (the update files), `program`, `data` (with the backups), `origin` (to start again), `vendor` (the vendor tool of this environment with its key) |
| Databases on `localhost` | `PEMS_NEW_TRY` and `PEMS_NEW_TRY_update_trial`. Every name that starts with `PEMS_NEW_TRY` belongs to it, and nothing else does. |
| Services | `PEMS-UpdateTest` and `PEMS-UpdateTest-Updater`, `https://localhost:8449` |

Everything goes through `tools/release/UpdateTest.ps1`. Everything but *Build* and *Look* works on services of Windows, so it needs PowerShell as an administrator. The window says which step it is at, what is expected and what goes on; the closing report is also in `report.txt` of the folder.

1. **Build it**, or after a change in `main`: a checkout of `origin/main`, `UpdateTest.ps1 Build`; then the branch, `git merge origin/main`, `UpdateTest.ps1 Build`.
2. **Install it:** `UpdateTest.ps1 Prove`, about 8 minutes: it removes the test installation of before and installs the first version as a customer does. It checks its licence like a real one, because *Build* turns the check on in the programs it makes.
3. **Give it its licence**, in the browser: the setup page shows the licence key; `UpdateTest.ps1 Vendor` opens the vendor tool with the key of this environment; the page *Issue* makes the licence file, and the setup page takes it with the first administrator. Before that nothing else opens, and no update is taken.
4. **Prove the updates:** `UpdateTest.ps1 Updates`, about 15 minutes: it keeps the installation as it is now, with its users and their work, gives it the three files and brings back what was kept.
5. **Run one update:** on the page of PEMS with a file of `files`, or `UpdateTest.ps1 Update -File good`, `damaged` or `broken`. `damaged` has to be refused, `broken` has to go back.
6. **Look at the result:** the script says each stage with its time and compares the rows of every table and every file before and after (not what an update or a start writes itself). After `damaged` and `broken` nothing may be changed. `UpdateTest.ps1 Look` shows what is installed.
7. **Start again from what was kept:** `UpdateTest.ps1 Again`.

It is signed with a key of its own, `dev-test`, which the script makes in `vendor\keys` with its passphrase beside it. Only a development build trusts such a key; a release knows none. The real key is never used here. The library of the vendor tool takes no version without a tag, so the page *Updates* makes no file here; the files are those of `files`.

## Cloud sessions

- `apt-get update && apt-get install -y dotnet-sdk-10.0` works through the proxy (the `dot.net` install script does not). For `dotnet ef`: `dotnet tool install dotnet-ef --tool-path <folder> --version 10.0.*`.
- A cloud session can run everything except the tests that need SQL Server; those are open lines.

## Branch audit (start of a session, and once a week)

```bash
git fetch --prune origin
for b in $(git for-each-ref --format='%(refname:short)' refs/remotes/origin | sed 's#origin/##' | grep -v -e '^HEAD$' -e '^main$'); do
  echo "$b | ahead $(git rev-list --count origin/main..origin/$b) behind $(git rev-list --count origin/$b..origin/main) | $(git log -1 --format='%ad %an' --date=short origin/$b)"; done
```

What to do with the result: [chapter 00](00-task-lifecycle.md) section 4a.

## Docker, pipelines and deploy

- `docker compose --env-file env/docker.secrets.env up --build`. A new project that `PEMS.Web` reaches gets its line in the restore layer of the `Dockerfile` in the same pull request. The image runs without root: volumes an older one filled are given over once with `docker compose --env-file env/docker.secrets.env run --rm --user root --entrypoint chown pems-web -R app /app/logs /app/wwwroot/uploads`.
- The kit of a client is `deploy/docker/production` ([DOCKER_INSTALL.md](../deployment/DOCKER_INSTALL.md)). After a change of a Docker file run `python tools/release/docker_rules.py`.
- **On pull requests to `main`:** `commit-key-check.yml` (the Jira key in title, branch and every commit) and `module-guard.yml` (guard and module code lock; also in the merge queue and on `main`). They build nothing.
- **Manual:** `build.yml`, `migration-chain.yml`, `deploy-uat.yml`. `plan-sync.yml` runs by schedule and by hand.
- **Only a push to `demo` or `staging` deploys** (`deploy-demo.yml`, `deploy-staging.yml`, both through `deploy-site.yml`). No deploy, no push to these branches and no change of pipeline secrets without the owner's word.
- A workflow file is parsed before it is pushed (YAML, and `bash -n` for each `run:`). A new step that can block a deploy first runs by hand, once green and once deliberately red.
- Guides: [docs/deployment](../deployment/DEPLOYMENT_README.md).

## Letting an agent merge its own pull request

- Who merges: [chapter 00](00-task-lifecycle.md). When the permission check of an agent refuses the merge, the person who runs the agent allows it in their own settings. **An agent never edits its own permissions.**
- By hand: `gh pr merge <number> --squash`. After a timeout read the state of the pull request before you repeat the call.

## Windows notes

Quote paths with spaces. Line ends follow `.gitattributes`. In Git Bash, `MSYS_NO_PATHCONV=1` keeps arguments such as `/api` as they are.

## Atlassian and Slack

- Jira: site `atapems.atlassian.net`, project `SCRUM`, through the Atlassian MCP tools. Slim large answers with `responseFields`.
- Slack: `#pems-jira` has every event of the project, `#pems-github` those of the repository; new members join both. Change what is sent with `/github subscribe` in the channel, and in Jira under the Slack integration of the space.
