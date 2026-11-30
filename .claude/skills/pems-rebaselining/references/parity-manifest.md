# Rebaselining evidence templates

Use these shapes in the issue comment or the repository audit evidence named by the issue. Keep secrets out.

## Environment ledger

| Side | SHA | Worktree/build | Port | Database | Schema/migration | Seed/fixture version | Role/user | Language | Viewport |
|---|---|---|---:|---|---|---|---|---|---|
| Reference |  |  |  |  | immutable |  |  |  |  |
| Current |  | rebuilt for slice |  |  |  |  |  |  |  |

Record how the reference build is reused and how the current database is validated or recreated. Database names and fixture identifiers are allowed; credentials are not.

## Parity manifest

### Gate 1: difference/challenge register

| Difference ID | Screen/scenario | Baseline item and contract | Old evidence | Current evidence | Challenge/impact | Confidence or missing evidence | Owner disposition | Reason/date |
|---|---|---|---|---|---|---|---|---|
| D-001 |  |  |  |  |  |  | Parity required / Approved improvement / Owner-approved exception / Not a difference / Evidence missing-recheck |  |

Every row needs an explicit owner disposition before the solution gate. Silence is not approval.

### Gate 2: solution and priority proposal

| Difference ID | Existing candidates | External-library finding | Proposed solution and controlling inputs/settings | Use/modify/create | Affected consumers and default | Dependencies/side effects | Tests and after evidence | Effort | Owner priority/approval |
|---|---|---|---|---|---|---|---|---|---|
| D-001 |  |  |  |  |  |  |  |  |  |

The owner completes and prioritizes this table before implementation. A new finding returns to Gate 1; a materially changed solution returns to Gate 2.

### Integrated parity result

| Difference ID | Screen/scenario | Baseline item | Layer and capability mapping | Approved solution/priority | Verdict | Issue/PR | After evidence |
|---|---|---|---|---|---|---|---|
| D-001 |  |  | engine/component/input/setting |  | Equivalent / Approved improvement / Owner-approved exception / Loss / Not comparable |  |  |

`Loss` blocks handoff. `Not comparable` requires matching data/environment and another run. A material improvement needs owner approval and must preserve every baseline capability. An owner-approved exception records its reason and approval date.

## Corner learning note

- Corner and why it was representative:
- Setup reused:
- Time spent on setup / inventory / implementation / comparison:
- Existing capabilities reused:
- Capabilities modified:
- Capabilities created and why no existing home was coherent:
- Repeated deterministic work worth automating:
- Guideline or skill correction supported by evidence:
