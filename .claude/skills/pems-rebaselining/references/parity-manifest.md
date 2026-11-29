# Rebaselining evidence templates

Use these shapes in the issue comment or the repository audit evidence named by the issue. Keep secrets out.

## Environment ledger

| Side | SHA | Worktree/build | Port | Database | Schema/migration | Seed/fixture version | Role/user | Language | Viewport |
|---|---|---|---:|---|---|---|---|---|---|
| Reference |  |  |  |  | immutable |  |  |  |  |
| Current |  | rebuilt for slice |  |  |  |  |  |  |  |

Record how the reference build is reused and how the current database is validated or recreated. Database names and fixture identifiers are allowed; credentials are not.

## Parity manifest

| Screen/scenario | Baseline item | Semantic, functional and layout contract | Old evidence | Current evidence | Layer and capability mapping | Decision: use/modify/create | Verdict | Issue/PR | After evidence |
|---|---|---|---|---|---|---|---|---|---|
|  |  |  |  |  | engine/component/input/setting |  | Equivalent / Approved improvement / Loss / Not comparable |  |  |

`Loss` blocks handoff. `Not comparable` requires matching data/environment and another run. A material improvement needs owner approval and must preserve every baseline capability.

## Corner learning note

- Corner and why it was representative:
- Setup reused:
- Time spent on setup / inventory / implementation / comparison:
- Existing capabilities reused:
- Capabilities modified:
- Capabilities created and why no existing home was coherent:
- Repeated deterministic work worth automating:
- Guideline or skill correction supported by evidence:
