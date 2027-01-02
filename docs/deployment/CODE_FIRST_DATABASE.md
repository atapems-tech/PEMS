# Code-first database

The database is built and upgraded entirely from code. An empty SQL Server login is enough to get a working PEMS:
no `InitialCreate.sql`, no `dotnet ef database update`, no SSMS script. The old hand-run SQL is kept for reference
in `legacy-trash/manual-sql/` (see its README); nothing there is executed.

Decision record: [ADR-0003](../../plan/adr/0003-code-first-database.md) (Instructions rule 23).

## First run vs update

`IDatabaseUpdateService` (`PEMS.Persistence/Servises/DatabaseUpdateService.cs`) looks at the migration history and
decides what the next run is:

| State | Meaning | Applied automatically? |
|---|---|---|
| `FirstRun` | no history, no tables: empty database | yes - installs the whole schema |
| `UpdateAvailable` | history exists, shipped migrations are missing | yes - applies only the missing ones |
| `UpToDate` | every shipped migration is applied | nothing to do |
| `UnmanagedSchema` | tables exist but there is no history (not created by this migrator) | **never** - reported, left untouched; an administrator can take it up (below) |
| `DatabaseNewerThanApplication` | history holds migrations this build does not know | **never** - deploy the matching/newer build |
| `Unreachable` | server or database cannot be reached | no |

Every attempt is written to `DatabaseUpdateRuns` (trigger, mode, from/to migration, result, error, who).

## Try an update on a copy

`PEMS.Web.exe trial --result file.json` of the **new** version, with the settings of the installation: it takes a backup and reads it back, restores it into
`<database>_update_trial`, runs its migrations and definitions there, compares rows and values (`TableFingerprints`) and empties that database again. The result says `passed`, or `refused` with
every fault and conflict it found, and whether the version before still opens that copy: an update that cannot be tried does not begin. `--report <folder>` writes the report for the supplier. The code of the end is 0 for passed, 1 for refused, 2 for a command it does not understand, 3 when nothing could be tried. The database in use is only read. The login must own both databases ([INSTALL_GUIDE.md](INSTALL_GUIDE.md), The database).

## Take up a database without history

A database restored without `__EFMigrationsHistory` is taken up by a confirmed action, never by itself:

1. Use the version of the program the database belongs to. Start it once with `Database__MigrateOnStartup=false`: then it opens and installs nothing.
2. Admin > Database Update > "Take up a restored database without history", confirm, press Take up.
3. The program compares: the last run in `DatabaseUpdateRuns` names the newest migration of this version, and every table and column of this version is there
   with its type. Then it writes the history and nothing else. If not, it says what differs, and a complete backup has to be restored.
4. Set `Database__MigrateOnStartup` back and start again; an update to a newer version follows as always.

## Before the first table

An install and an update first read what the server and the login say about themselves (`DatabaseFacts`) and judge it (`DatabaseChecks`): the version, the
collation, the compatibility level and each right. With a finding that stops, nothing is changed and the reason is told with what to do. What a client has to
prepare: [INSTALL_GUIDE.md](INSTALL_GUIDE.md), "The database".

## Rights of the database login

The login in the connection string must be allowed to create schemas and tables in its own database. The simplest way is to make it **db_owner** of that database, which is what Plesk does for a database user.

Why this is needed:
- At startup Hangfire creates the schema `HangFire`, and the record engine creates the schema `mod`.
- The model engine creates one schema per module, named by its slug (for example `[survey]`, and `[admin]` for the definitions), when the module is published (SCRUM-1256).

If a login may not create schemas:
- the model engine logs "the database login may not create schemas" for each missing module schema, and the change-set check shows it before publishing;
- that module's tables wait, and nothing else stops.

The fix, as a login that is allowed to grant rights:

```sql
ALTER ROLE db_owner ADD MEMBER [login-user];   -- or, narrower:
GRANT CREATE SCHEMA TO [login-user];
ALTER ROLE db_ddladmin ADD MEMBER [login-user];
```

## Where it runs

1. **Startup** (`PEMS.Web/Configuration`: `StartWork`, `DatabaseStart`, `StartGate`). The web server answers at once. Until
   the program is open every address gets one page with the progress (status 503, it loads itself again), and no
   background service runs.
   - The database does not answer: the start waits and tries again after 2, 4, 8, 16, 32 and then every 60 seconds.
   - It is missing: it is created, when `CreateIfMissing` is on and the login may do so; else the page waits for it.
   - It answers: `MigrateAsync` runs the service (`FirstRun` -> install, `UpdateAvailable` -> update), then the accounts,
     then the background services start and the program opens.
   - A step fails, or the database has tables of its own or belongs to a newer version: the page stays and says so, the
     log names the reason, the process keeps running and changes nothing more. Put the reason right and start it again.
2. **Admin > System Monitoring > Database Update** (`/Admin/DatabaseUpdate`, role `SystemAdmin`): shows the state,
   pending migrations and recent runs, and applies the install/update on demand (backup confirmation required).
3. **`GET /health/database`** (anonymous, no details): `200` + `UpToDate` when the tables and the definitions of this
   version are installed and the program is open, otherwise `503` + the state name (`DefinitionsNotComplete`: the last
   install told a problem; see the Database Update page). During a start it waits up to a minute for the end. Used by
   the demo pipeline to wait for the install/update to finish.
4. **`GET /health/ready`** (only from the server itself, not through a proxy): the state, the version and the reason as
   JSON; `200` when the program is open, else `503`.

## Settings (`Database__*` in `env/<name>.env`)

| Key | Default | Meaning |
|---|---|---|
| `CreateIfMissing` | `true` | create the database when absent |
| `MigrateOnStartup` | `true` | install/update automatically at startup |
| `MigrationCommandTimeoutMinutes` | `10` | timeout of one migration command (and of the pre-update backup) |
| `BackupBeforeUpdate` | `true` in production/uat, `false` elsewhere | take a COPY_ONLY backup before every update (startup and Admin page); the update is not started when the backup fails (SCRUM-280) |
| `BackupDirectory` | empty | folder **on the SQL Server machine** for that backup; empty = the instance's default backup folder |

Environment variable form: `Database__MigrateOnStartup=false`. With it off, the schema changes only from the
Admin page (or an external process); earlier docs describe the reviewed-script flow (`deploy.ps1 -Action
MigrationScript` / `Migrate`) which still works for such environments. With `BackupBeforeUpdate=false` take a backup
by hand before updating a database that holds real data; an application rollback does not undo a migration.

## Full-text search

It is the migration `FullTextSearch` (full-text objects cannot run in a transaction, so it is non-transactional).
When SQL Server Full-Text Search is not installed the statements do nothing and search falls back to `LIKE`.
Install the feature **before** the first run: an applied migration is not re-run.

## Demo pipeline

`.github/workflows/deploy-demo.yml` (push/merge to `demo`): build, model-drift gate, tests, publish, inject the demo
connection string and `Database` settings, FTP upload, then poll `/health/database` until `UpToDate`
(first deploy = install, later deploys = update).

## Migration chain gate (SCRUM-413)

The drift gate only proves that the model and the migrations agree; it opens no database. The **Migration Chain Gate**
(`.github/workflows/migration-chain.yml`, script `scripts/ci/test-migration-chain.sh`) applies the chain the way the
application does at start-up, on a throw-away SQL Server container (random password, no secrets, nothing deployed):

1. **Install** the whole chain on an empty database.
2. **Upgrade**: apply the chain up to the last migration of the base ref (default `origin/main`, the previous release), then the rest, so the migrations of the change run on a database that already has the old schema.
3. The model and the migrations still agree (no pending model changes).

`deploy-site.yml` (staging and demo) runs it as its first job, so a failing chain blocks the upload; the base is the commit the branch had before the push (`origin/main` when unknown). When the base's newest migration is not in the build's chain (a rollback deploy of older code) the upgrade step is skipped with a warning and the install step still applies.
A failure names the migration that was being applied. Run it from Actions > *PEMS Migration Chain Gate* > Run workflow (branch = the branch to
check, `base_ref` = the previous release). The same workflow then runs the data upgrade tests of the next section. The same script runs on a developer machine with a local SQL Server:
`PEMS_CHAIN_SERVER_CONNECTION="Server=...;User Id=...;Password=...;TrustServerCertificate=True" bash scripts/ci/test-migration-chain.sh origin/main`.

Migrations and pipelines never touch accounts or passwords; `AccountSafetyOfMigrationsAndPipelinesTests` fails if one does.

## Rules for developers

- Change the model, then add a migration:
  `dotnet ef migrations add <Name> --project PEMS.Migrations --startup-project PEMS.Web`
- A task that changes the model ships its migration in the same pull request, and the Migration Chain Gate is green before the change goes to `staging` or `demo`.
- Never edit an applied migration; always add a new one (also for data fixes and non-model DDL such as the
  full-text objects: use `migrationBuilder.Sql`). Never touch accounts or passwords in a migration.
- CI fails (`Model drift gate`) when an entity change has no migration, and EF Core refuses to migrate a drifted
  model at startup.
- Reference data belongs in the seeders (`PEMS.Persistence/Seed`), not in hand-run SQL.
- Read-only diagnostics and data-repair tools under `scripts/` are operator tools, not schema setup.

## Supported releases and upgrade tests (SCRUM-280)

A customer database can be several releases behind. `deploy/db/supported-releases.json` lists the releases PEMS must
upgrade from (keep at least the last three, N-2). A release is its **migration set**: every migration of the chain up to
`lastMigration`, minus `notIncluded` - migrations merged later with an older timestamp, which that release never had
(for example `20261021210353_IncomingCorrespondenceRegistry` was merged after the 2026-10-22 build had shipped
`20261022152254_FullTextSearch`). EF applies such a migration on the next update, so the test must start from the real set.

`DatabaseUpgradePathSqlTests` (category `DbUpgrade`, run by the Migration Chain Gate workflow and locally with
`PEMS_TEST_CONNECTION`), for every listed release:

1. brings a throw-away database to exactly that migration set;
2. fills every table it can with one representative row (generic, from the catalog: required columns, parents before
   children; a refused table is reported, at least 60 % must take a row);
3. updates it with the real `DatabaseUpdateService`;
4. checks that nothing is pending, no table lost rows, no column has other values unless a migration names it (`TableFingerprints`), and the schema (tables, columns, keys, indexes, foreign keys,
   checks, defaults, modules, full-text) equals a fresh install's.

It also proves the rollback point: a failed pre-update backup stops the update and leaves the database unchanged, and
restoring the backup returns the pre-update state.

**When you ship a release** (to a customer, UAT or the demo): add it to the manifest (`name`, short `commit`,
`lastMigration` = the newest migration of that commit, `notIncluded` = chain migrations older than that which the commit
lacks), then add the checksum lines `MigrationCompatibilityRulesTests` prints. To find `notIncluded`:

```bash
ids() { grep -E '/[0-9]{14}_[A-Za-z0-9_]+\.cs$' | grep -v '\.Designer\.cs$' | sed -E 's#.*/##; s/\.cs$//' | sort; }
comm -23 <(git ls-files PEMS.Migrations/Migrations | ids | awk -v l="<lastMigration>" '$0<=l') \
         <(git ls-tree -r --name-only <commit> | ids)
```

## Compatibility rules

- A migration in any supported release is never edited, renamed or removed: fix it with a new migration.
  `deploy/db/released-migrations.sha256` records them and `MigrationCompatibilityRulesTests` fails on a change.
- Migration ids are unique to the second and every migration keeps its Designer file.
- Expand, then contract: a change that would break the running code or old data is split. Add the new column/table
  (nullable or with a default) and copy the data in one release; stop using the old one in code; drop it in a later
  release. A NOT NULL column added to a filled table needs a default or a data step - the upgrade test fills tables, so
  it catches the omission.
- Data moves are written to be re-runnable and set-based (`UPDATE ... FROM`), wrapped in `EXEC(N'...')` when they use a
  column added in the same migration (see `deploy/Convert-EfScript.ps1`).
- A migration never touches accounts or passwords (`AccountSafetyOfMigrationsAndPipelinesTests`).

## Rollback

An update is rolled back by restoring the pre-update backup and deploying the previous application version.
With `BackupBeforeUpdate=true` the file is `<database>_preupdate_<yyyyMMdd_HHmmss>.bak` (UTC) in `BackupDirectory` or
the instance's default backup folder; Admin > Database Update shows it in the run history and the log names it.
With a data folder (`Data__Directory`) the backup holds the files too and stands on the page of the backups:
[BACKUP_AND_RESTORE.md](BACKUP_AND_RESTORE.md). The steps below are for an installation without one.

1. Stop the application (or the container) so nothing writes to the database.
2. On the SQL Server (sqlcmd or SSMS, as a login allowed to restore):

   ```sql
   ALTER DATABASE [PEMSDB] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
   RESTORE DATABASE [PEMSDB] FROM DISK = N'<path from the run history>' WITH REPLACE, CHECKSUM;
   ALTER DATABASE [PEMSDB] SET MULTI_USER;
   ```

3. Deploy the previous application version and start it. Its startup check sees an up-to-date database
   (`/health/database` = 200). Starting the new version again would simply re-apply the update.

Without a data folder the backups are not deleted automatically; remove old ones by hand once the update has been accepted. A login that may
not back up (shared hosting) keeps `BackupBeforeUpdate=false` and takes the host's backup before an update.
