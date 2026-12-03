# Private rebaselining audit environments

This developer-only launcher runs the immutable reference and the current code side by side for a browser audit. It binds both sites to the host's private Tailscale address, so a colleague on another network can reach them without publishing PEMS on the open Internet.

The reference is `wt-old` at commit `1cb3670a8d9f48ef40f68bbd988eaf87aa20f510`. The latest rebaselined version is normally the exact commit checked out in the primary `PEMS` worktree on `main`; the launcher does not guess whether a remote branch is newer. It records and prints both commit identities. The launcher uses separate databases and disables creation and migration for both processes:

- reference: `PEMS_AUDIT_OLD`, shared and only read by the reference build;
- current: the session's own copy `PEMS_AUDIT_REBASE_<SESSION>` of `PEMS_AUDIT_REBASE` (see [One environment per session](#one-environment-per-session)).

The ports are the first free pair from `5102`/`5103` upward, unless `-BaselinePort` and `-CurrentPort` are given.

## Host instructions

1. Install [Tailscale for Windows](https://tailscale.com/download/windows), sign in, and invite the auditor to the same private tailnet. Tailscale is a developer transport only; it is not a PEMS product dependency. Licence: [BSD-3-Clause](https://github.com/tailscale/tailscale/blob/main/LICENSE).
2. Keep `../wt-old` checked out at the exact reference commit and keep its existing Release build at `PEMS.Web/bin/Release/net10.0/PEMS.Web.dll`.
3. In the primary `PEMS` worktree, select and update the latest locally available `main`, then confirm the identity that will be audited:

   ```powershell
   git switch main
   git pull --ff-only origin main
   git status --short --branch
   git rev-parse HEAD
   ```

   If GitHub is unavailable, stop after the failed pull and record that the comparison uses the latest locally fetched `origin/main`; never describe it as the latest remote build. An issue may deliberately name a task branch instead of `main`; in that case, check out that branch and record its commit in the audit checklist.
4. Copy `env/local.secrets.env.example` to `env/local.secrets.env` and set the local SQL connection and test credentials. Never commit this file.
5. Prepare `PEMS_AUDIT_OLD` from the reference schema/data and `PEMS_AUDIT_REBASE` from the current schema/data. Do not point either process at a development or production database. The launcher deliberately refuses to create or migrate databases.
6. From the selected current worktree root, run:

   ```powershell
   npm run rebaseline:start
   ```

   This rebuilds only `PEMS.Web`, starts both hidden processes, waits until both answer, and prints two private URLs. If the current Debug build is already known to match the checkout, use `npm run rebaseline:start -- -SkipBuild`. If npm is not available, run `powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\rebaseline\start-audit.ps1` directly.
7. Verify the printed reference and current commits, then send the two printed URLs and [browser-audit-checklist.md](browser-audit-checklist.md) to the auditor through a private channel.
8. When the audit ends, run:

   ```powershell
   npm run rebaseline:stop
   ```

   Without npm, run `powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\rebaseline\stop-audit.ps1`.

Logs and the temporary process record are under `%TEMP%\pems-rebaseline`. If Windows Firewall prompts, allow `dotnet` only on **Private networks**. Do not add a public port-forward, anonymous tunnel, or public firewall rule.

## Local audit for an agent or developer (no Tailscale)

`npm run rebaseline:local` (or `powershell -NoProfile -ExecutionPolicy Bypass -File .	ools
ebaseline\start-audit.ps1 -Local -Seed`) runs the same two sites bound to `127.0.0.1` after applying the shared fixture to the reference database and to the session's current database. It prints the two addresses, `http://<session>-old.localhost:<port>` and `http://<session>-new.localhost:<port>`. Pass `-SecretsFile <path>` when the worktree has no `env/local.secrets.env` (for example a task worktree using the primary checkout's file). Stop with `npm run rebaseline:stop`.

- **Open the printed host names, not `127.0.0.1`.** A browser keeps one cookie per host, not per port: two sites on `127.0.0.1` sign each other out. Each site of each session has its own `*.localhost` name, which Chromium browsers resolve to the loopback address. A tool that cannot resolve `*.localhost` may use `127.0.0.1:<port>`, but then only one site can stay signed in.
- **The audit admin** of both databases signs in as `admin` with `Rebaseline__AuditPassword` of `env/local.secrets.env` (the seed applies it as an Identity v3 hash, only when it changed, so re-seeding keeps the sessions; it also clears the forced password change of the current schema). Never commit or paste it.
- **Run the launcher without a pipe** (`... start-audit.ps1 -Local > start.log 2>&1`): the two site processes inherit its output handles, so `| tail` or `| Select-Object` waits until the sites stop.
- **A definition change needs a restart of the current site** (`npm run rebaseline:stop`, then start with `-SkipBuild`): the site loads its definitions into its database at start. It loads them into this session's copy only, so other sessions keep their own definitions.
- **Baseline defect, not a parity target:** the reference letters list crashes on a letter whose confidentiality is neither Public nor Internal (its badge tone `ct-chip ct-chip--vconf` is not a valid tone), so the fixture keeps letters Public or Internal.

## One environment per session

Several agents or developers may compare at the same time, each in its own worktree (SCRUM-931). Before this, one session's start-up wrote its definitions into everyone's current database, one stop script stopped every audit app, and sign-ins on `127.0.0.1` pushed each other out. Each session now has:

| What | Per session | Notes |
|---|---|---|
| Name | `-Session <name>`; default: the worktree folder name, lower case, e.g. `wt-r1-hamid` | Two worktrees never share one. |
| State and logs | `%TEMP%\pems-rebaseline\<session>\` | The state file records the session, ports, PIDs, database and URLs. |
| Ports | First free pair from `5102`/`5103` upward, or `-BaselinePort`/`-CurrentPort` | A port in use is refused, never taken over. |
| Current database | `PEMS_AUDIT_REBASE_<SESSION>`, a copy-only backup and restore of `PEMS_AUDIT_REBASE` on the same instance, made at the first start; `-FreshCopy` copies again | Needs SQL Server 2019 or later (default backup path). `-Seed` applies the fixture to the copy. |
| Host names (`-Local`) | `<session>-old.localhost`, `<session>-new.localhost` | Sign-ins of different sites and sessions no longer collide. |
| Stop | `npm run rebaseline:stop` stops only this worktree's session; `stop-audit.ps1 -Session <name>` names another; `-All` stops every recorded session | Only PIDs recorded in that session's state file are stopped, and only if still the same process. `-DropDatabase` also drops the session copy. |

The reference database `PEMS_AUDIT_OLD` stays shared: the reference build does not write definitions. Record the session name, ports and current database in the audit ledger with the commits.

## Shared fixture (the same records on both sides)

`tools/rebaseline/fixture/fixture.json` holds one fixture for every rebaselining scope: employees (the `admin` audit user is linked to employee 9001), vendors, functional locations, equipment, instruments, purchase orders, a contract, a material requisition, engineering documents with revisions and comments, VDR items with submissions, transmittals with recipients, an MDB, correspondent parties, letters of every type and status with recipients and referrals, a maintenance strategy and plan, work requests, work orders and tasks. Fixture ids start at 9001 (codes `RB-...`) and never collide with seeded rows.

- `npm run rebaseline:seed` applies it to `PEMS_AUDIT_OLD` and `PEMS_AUDIT_REBASE` (the source of the session copies); a session copy gets it with `-Seed` at start; `python tools/rebaseline/seed-fixture.py --database <name> --dry-run` prints the SQL.
- Only columns that exist in each schema are written, so the reference schema (commit `1cb3670a`) and the current schema get equal data. Re-running is safe (existing keys are skipped). The version is stored as the database extended property `RebaselineFixture`; record it in the environment ledger.
- A scope that needs more data adds rows to the fixture (new ids, `RB-` codes) in its own slice, then re-runs the seed; never edit a fixture row another task relies on, add a new one.
- The tool refuses any other database than these two and the session copies `PEMS_AUDIT_REBASE_*` unless `--any-database` is given.

## What the two environments mean

| Environment | Source/build | Database | Default route |
|---|---|---|---|
| Baseline/reference | Immutable `../wt-old` Release build at `1cb3670a8d9f48ef40f68bbd988eaf87aa20f510` | `PEMS_AUDIT_OLD` | `/LetterCompose/Compose` on the session's reference port |
| Latest rebaselined/current | Fresh Debug build of the exact commit checked out where the command is run, normally primary `PEMS` on `main` | `PEMS_AUDIT_REBASE_<SESSION>` (copy of `PEMS_AUDIT_REBASE`) | `/f/letter-compose` on the session's current port |

Do not rebuild the baseline for each audit. Rebuild the current side for every relevant comparison. Reuse a database only while its schema version and fixture integrity are known and recorded; recreate it from the documented seed when uncertain.

## Remote auditor instructions

1. Install Tailscale and sign in to the tailnet invited by the host.
2. Confirm the host appears connected in Tailscale.
3. Open the exact baseline and current URLs printed by the host. `localhost` will not work from the auditor's computer.
4. Use the same browser, viewport, language, role, test record, and action sequence on both sites.
5. Complete the checklist with screenshots and one disposition per difference. Do not edit product data except the dedicated audit records.

If a URL does not load, the host checks that both processes are running, the Windows network is Private, and Tailscale access controls allow the auditor. The auditor checks that Tailscale is connected to the correct tailnet.
