# Surface parity: "nothing lost" as a test (SCRUM-1283)

The redesign (SCRUM-1250) moves every module from the old kinds to modules, models, screens and workflows. The rule is that nothing a user can reach is lost. This test checks that rule
on every pull request, through the product's own engine.

## What the test reads

`PEMS.Tests/Surface/SurfaceWorld.cs` builds the product's runtime without SQL Server and without a web host:

- the file store of the shipped package, the routed store, the module switch, the derived data sources and the derived model store, composed the way `Program.cs` composes them;
- an in-memory database, filled by the product's seeders and appliers in start-up order: system roles, `ModelPermissions`, `PermissionSetApplier`, the legacy permission seeds,
  the role catalogue, `AccessControlSeeder`, then the appliers again (the steady state is the second start), and `SidebarMenuSync`;
- the real `DefinitionPipeline`, `PageRenderer`, `ActionExecutor`, `DataSourceExecutor`, `FormOptionsHydrator`, `RouteTable`, `ModelAddresses` and `DynamicSidebarBuilder`.

Handlers and providers are the real ones, but they do not run: the executor makes its own decision first, then a stub returns an empty result. A module the package ships switched
off (today `supply`) is read switched on, as publishing `enabled: true` would do; its surface says `"shippedOff": true`.

`PEMS.Tests/Surface/SurfaceExtractor.cs` writes the **surface** of one module. Nothing in it knows a module. The surface is JSON with sorted keys and no hashes, timestamps or ids:

| Section | What it holds |
|---|---|
| `addresses` | Every address of the module: `/p/k`, `/f/k` (create), `/f/k/{id}` (edit), `/a/k`, `/d/k`, slug addresses `/m/x...`, `GET /api/m/x...`, `redirect /Old/Path`. Each entry has its kind, key, title (fa/en) and permission, plus the handler or provider and its roles. A page lists its parts, grid columns (fa/en headers), row actions, buttons and links. A form lists its fields (type, label, required, read-only, hidden, options source) and the action it submits to. |
| `workflows` | Statuses and transitions: roles and permission for a model flow, stages and transitions for a platform workflow. |
| `menus` | The sidebar items of the module, with their visibility rules. |
| `appliers` | What the product's appliers reported about the module when the world was built, such as a grant to a role that does not exist. A fix shows as a change. |
| `roles` | For each role the module's permission sets name, and `(nothing)` for a user with no role: the addresses it may open or run (`may`), the parts and row actions the renderer shows it (`shows`), and the sidebar items it sees (`menu`). |

A module's addresses are its own definitions (the module key rule of `ModuleSwitch`), the addresses the model store derives, the API routes of `ModelApiController`, the redirects of the
route table, and every address of the module that a resolved page, form or action names. A derived address that resolves to nothing is left out. A named address that resolves to
nothing is kept as `"found": false`: it is a broken link or a slug whose form has no such mode.

### Not covered, and why

- **Addresses made by a route convention** (`RouteConvention`): the input is open-ended, so the set cannot be listed.
- **Code controllers under `/api/v1`, MVC areas and Razor pages**: these are not definitions and have no resolution path to read.
- **Parts hidden by their data** (an empty record, a missing row): the world has no rows. Reading the data is covered by the access check on `/d/`.
- **What a handler does** (rows written, mail sent) and the save-exposure refusal at run time: these need SQL Server and real rows. That belongs to T3.

## Files

- `PEMS.Tests/Surface/Goldens/<module>.json`: the surface as recorded.
- `PEMS.Tests/Surface/Accepted/<module>.json`: the changes accepted since then, as a JSON array (`[]` when there are none).

The test `SurfaceParityTests.The_surface_of_the_module_is_its_golden_with_the_accepted_changes(module)` applies the accepted changes to the golden and compares the result with the surface now.

## Reading a failure

The message lists one block per thing that changed, then one line per difference:

```
The surface of the module survey differs from its golden and its accepted changes: 3 thing(s) changed.
- address /a/survey.campaign.create (4 difference(s))
    removed /addresses/~1a~1survey.campaign.create/permission: "survey.campaign.write" -> (nothing)
    added   /roles/Survey.Respondent/may/~1a~1survey.campaign.create: (nothing) -> true
- field text-fa (2 difference(s))
    removed /addresses/~1f~1survey.question/fields/text-fa: {...} -> (nothing)
- role Survey.Respondent (5 difference(s))
    removed /roles/Survey.Respondent/may/~1p~1survey.question: true -> (nothing)
```

- `address X`: the address itself changed, and the roles' access to it is listed with it.
- `field F`: a form field or a grid column named `F` changed, on any page or form.
- `workflow W` or `menu M`: a workflow or a sidebar item changed.
- `role R`: what role `R` may open, sees or finds in the menu changed, while the address itself did not. This is usually a grant.
- `stale accepted change`: an accepted entry whose `old` is not what the golden holds. Fix the entry or re-record.

Pointers are JSON pointers: `~1` is `/` and `~0` is `~`. An order list (`fieldOrder`, `columnOrder`, `partOrder`) only differs when the entries on both sides change their order. An
added or removed entry is reported where it is described.

## Accepting a change

When a difference is intended, for example a field renamed by a decision or an address moved with a redirect kept, add one entry per difference to
`PEMS.Tests/Surface/Accepted/<module>.json`:

```json
[
  {
    "pointer": "/addresses/~1p~1survey.campaign/permission",
    "old": "survey.campaign.read",
    "new": "survey.campaign.view",
    "reason": "Permission renamed in the conversion; the role grants moved with it.",
    "jira": "SCRUM-1234"
  }
]
```

- `old` is the golden value. Leave it out (or set it to `null`) for an addition. `new` is the value now. Leave it out for a removal.
- `reason` must not be empty, and `jira` must be `SCRUM-<n>`, the issue where the change was decided.
- A loss (`new` missing) needs a decision. Do not accept a loss to make the test pass. Restore the capability instead (see "Make it fit").

## Re-recording

Re-record only on purpose: after a conversion is done and reviewed, the accepted changes are folded into the golden.

```powershell
dotnet build PEMS.slnx -c Release -v q -m:2 -nodeReuse:false
$env:PEMS_GOLDEN_RECORD = '1'; $env:PEMS_SURFACE_MODULES = 'survey'   # leave PEMS_SURFACE_MODULES out to record every module
dotnet test PEMS.Tests -c Release --no-build --filter "FullyQualifiedName~PEMS.Tests.Surface.SurfaceParityTests."
Remove-Item Env:PEMS_GOLDEN_RECORD, Env:PEMS_SURFACE_MODULES
```

Recording writes `Goldens/<module>.json` and clears `Accepted/<module>.json` to `[]`. Review the golden diff in the pull request: every line removed there is a loss.

A new module gets its golden the same way. A golden or accepted file whose module is no longer shipped fails `Every_golden_and_accepted_file_belongs_to_a_shipped_module`.

## The proof

`SurfaceProofTests.Removing_a_field_a_button_permission_and_a_role_grant_is_reported_as_exactly_those_three` builds a second world over a copy of the survey definitions with three losses:

- the field `text-fa` is removed from the question form;
- the permission is removed from `survey.campaign.create`, the action the new-campaign form's save button posts to (survey has no part-level button permission);
- `Survey.Respondent` is removed from the `survey.question.read` grant.

The check reports exactly `address /a/survey.campaign.create`, `field text-fa` and `role Survey.Respondent`, and nothing else.
