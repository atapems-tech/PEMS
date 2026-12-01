# Private rebaselining audit environments

This developer-only launcher runs the immutable reference and the current code side by side for a browser audit. It binds both sites to the host's private Tailscale address, so a colleague on another network can reach them without publishing PEMS on the open Internet.

The reference is `wt-old` at commit `1cb3670a8d9f48ef40f68bbd988eaf87aa20f510`. The latest rebaselined version is normally the exact commit checked out in the primary `PEMS` worktree on `main`; the launcher does not guess whether a remote branch is newer. It records and prints both commit identities. The launcher uses separate databases and disables creation and migration for both processes:

- reference: `PEMS_AUDIT_OLD`, port `5102`;
- current: `PEMS_AUDIT_REBASE`, port `5103`.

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

## What the two environments mean

| Environment | Source/build | Database | Default route |
|---|---|---|---|
| Baseline/reference | Immutable `../wt-old` Release build at `1cb3670a8d9f48ef40f68bbd988eaf87aa20f510` | `PEMS_AUDIT_OLD` | `/LetterCompose/Compose` on port `5102` |
| Latest rebaselined/current | Fresh Debug build of the exact commit checked out where the command is run, normally primary `PEMS` on `main` | `PEMS_AUDIT_REBASE` | `/f/letter-compose` on port `5103` |

Do not rebuild the baseline for each audit. Rebuild the current side for every relevant comparison. Reuse a database only while its schema version and fixture integrity are known and recorded; recreate it from the documented seed when uncertain.

## Remote auditor instructions

1. Install Tailscale and sign in to the tailnet invited by the host.
2. Confirm the host appears connected in Tailscale.
3. Open the exact baseline and current URLs printed by the host. `localhost` will not work from the auditor's computer.
4. Use the same browser, viewport, language, role, test record, and action sequence on both sites.
5. Complete the checklist with screenshots and one disposition per difference. Do not edit product data except the dedicated audit records.

If a URL does not load, the host checks that both processes are running, the Windows network is Private, and Tailscale access controls allow the auditor. The auditor checks that Tailscale is connected to the correct tailnet.
