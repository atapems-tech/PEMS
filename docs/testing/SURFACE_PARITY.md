# Surface parity: "nothing lost" as a test (SCRUM-1283)

The redesign (SCRUM-1250) moves every module from the old kinds to modules, models, screens and workflows. The rule is that nothing a user can reach is lost. This test checks that rule
on every pull request, through the product's own engine.

## What the test reads

`PEMS.Tests/Surface/SurfaceWorld.cs` builds the product's runtime without SQL Server and without a web host, composed the way `Program.cs` composes it:

- the file store of the shipped package, the routed store, the module switch, the derived data sources and the derived model store;
- an in-memory database, filled by the product's start-up steps in `Program.cs` order (`SurfaceWorld.Startup`): the system roles, `ModelPermissions`, `PermissionSetApplier`,
  `WorkflowDefinitionApplier`, `HelpArticleApplier`, the legacy permission seeds, `RoleCatalogSeeder`, `ProcurementReadViewSeeder`, `AccessControlSeeder`, the part catalogue,
  work request and work order seeders, run twice (the steady state is the second start), then `SidebarMenuSync`;
- `PermissionDefinitionAccess` over the permission service and the definition grants of that database (`EfDefinitionGrantStore`), as in `Program.cs`;
- the real `DefinitionPipeline` (with the render plan cache), `PageRenderer`, `ActionExecutor`, `DataSourceExecutor`, `FormOptionsHydrator`, `RouteTable`, `ModelAddresses` and
  `DynamicSidebarBuilder`, and every registered action handler and data provider built over a service scope of the world.

Steps of `Program.cs` that cannot run here, and why (`SurfaceParityTests.The_world_runs_the_start_up_of_program_that_needs_no_sql_server` pins this list; a step that starts failing in
memory fails it, and a new seeder that writes roles or grants must be added):

| Step | Why it does not run |
|---|---|
| `IdentitySeeder` | it needs the Identity role manager; the world writes the same `SystemRoles.All` role rows directly |
| `SystemDefinitionSeeder` | the world reads the shipped files directly; the database owner serves the same rows (`DefinitionCutoverTests`) |
| `RecordSchemaApplier`, `ModelSchemaApplier` | they create record and model tables: SQL Server |
| `AdminDefinitionSync` | it writes the `[admin]` tables: SQL Server |
| `ModelLegacyViews`, `RecordRollups` | they move saved views and update model rows: SQL Server |
| `RecordReferenceDataApplier` | it writes rows into record tables: SQL Server |

### Access is the engine's own decision

A handler or provider that decides access in its run does it in one gate method (`IAccessGate<TRequest>.MayAsync`, or a shared static such as `RecordAccess.ReadGateAsync`,
`OperationReader.MayRunAsync`, `StagedImportGate.MayWriteAsync`, `ModelFlows.RefusalAsync`) that its run calls first. The executors ask it without running anything:
`ActionExecutor.AccessAsync` (`Allowed`, `NotFound`, `Forbidden` by the executor, `Denied` by the handler's gate), `DataSourceExecutor.AccessAsync` and
`FormOptionsHydrator.AccessAsync` (a typed `OptionsAccess`). The surface uses those, so a role's access in a golden is the access the run gives.
`SurfaceParityTests.Every_handler_and_provider_that_decides_access_in_its_run_has_an_access_gate` scans `PEMS.Web` and fails for a handler or provider that checks access in its run without
a gate. Four are row dependent and listed there (`ChangeSetAction`: the owner of the change set; `ChangeSetsGridProvider` and `DefinitionSodGridProvider`: they mark or report, they decide
nothing; `WorkflowExecuteAction`: what the current stage of the instance allows).

A module the package ships switched off (today `supply`) is read switched on, as publishing `enabled: true` would do; its surface says `"shippedOff": true`.

## Groups

Every shipped definition is in exactly one golden. A **group** is a shipped module (the module rule `ModuleSwitch.Owns`: the key is the module or starts with it and `-` or `.`), or,
for a definition no module owns, `platform/<first key segment>` (`platform/pc`, `platform/letter`, `platform/work` ...). A link belongs to the group of the key it names, or the module of its
slug address (`ModuleSwitch.KeyOfPath`). `SurfaceParityTests.Every_shipped_definition_and_every_address_is_in_exactly_one_golden` checks that every shipped definition is listed in exactly
one golden's `definitions`, that no address is in two goldens, and that every shipped page, form, action and data source is an address of its group's golden.

`PEMS.Tests/Surface/SurfaceExtractor.cs` writes the **surface** of one group. Nothing in it knows a module. The surface is JSON with sorted keys and no hashes, timestamps or ids:

| Section | What it holds |
|---|---|
| `definitions` | The shipped definitions of the group, by kind (the coverage list). |
| `addresses` | Every address of the group: `/p/k`, `/f/k` (create), `/f/k/{id}` (edit), `/a/k`, `/d/k`, slug addresses `/m/x...`, `GET /api/m/x...`, `redirect /Old/Path`. Each entry has its kind, key, title (fa/en) and permission, the handler or provider, its roles and whether it has an access gate. A page lists its parts and their whole grid columns (every public property of `GridColumn`, row actions included) and links. A form lists its whole fields (every public property of `FieldDescriptor`, the columns of repeating rows included, nulls left out) and the action it submits to. |
| `workflows` | Statuses and transitions: roles and permission for a model flow, stages and transitions for a platform workflow. |
| `menus` | The sidebar items of the group (by where they lead, else by their key), with their visibility rules. |
| `appliers` | What the product's appliers reported about the group when the world was built, such as a grant to a role that does not exist. A fix shows as a change. |
| `roles` | For every role the system knows that reaches anything of the group: the addresses it may open or run (`may`), the parts and row actions the renderer shows it (`shows`), the sidebar items it sees (`menu`) and the model workflow steps it may take (`steps`). |
| `facts` | SCRUM-1303 (C1): the conversion parity facts (`SurfaceFacts.cs`), in one form for both kinds and keyed by the legacy key, so an old module and its converted module land on the same pointers. `records`: per record type, or model by its `legacy.recordType`: each field by its old name (unique, numbering, choices as codes, default with the record type's `defaults` folded in, formula, rollup, field roles), the unique rules, rules, row access, reminders, search, the read and write permissions and roles, and where a save goes (`afterSave`). `flows`: per platform workflow, or model flow by its `legacy.workflow`: each stage or status by its old stage key with its `actors` (roles, or a responsibility: candidates only, no role bypass, an employee required, the initiator refused, where a skip goes, a failure refuses) and `sla`, and each transition `from > to` with its roles, `permission` and `forbidInitiator`. The ends are `(completed)`, `(rejected)` and `(cancelled)`; the start and the returned end are one point, `(start)`. |

The roles are every role the system knows after start-up (`SurfaceExtractor.KnownRolesAsync`, compared without case): the identity roles, the roles the permission sets name, the
legacy grant tables, the roles of the workflow transitions and stages, the roles the handlers and providers allow, the read and write roles of the record types and entities, the
roles of the definition grants, `SystemAdmin`, and `(nothing)` for a user with no role. A role that reaches nothing of a group is left out of that group's `roles`.

SQL Server compares role and permission names without case; the in-memory database compares them exactly. They give the same answers while every name has one spelling, so
`SurfaceParityTests.Every_role_and_permission_name_has_one_spelling_so_the_world_answers_as_sql_server` fails when a second spelling of a role or permission name appears.

A group's addresses are its own definitions, the addresses the model store derives for its models (`DerivedModelStore.DerivedKeys`), their slug addresses (`ModelAddresses.OfModel`,
`ModelAddresses.OfScreen`, the table the rewrite itself reads; the rewrite of each sample must agree, else the entry shows `rewrite`), the API routes of `ModelApiController` with what each
runs (`ModelApiController.Runners`, which the controller's methods read), the rows of the route table with the sample request the table builds for each (`RouteTable.RowsAsync`), and every
address of the group that a resolved page, form or action names. A derived address that resolves to nothing is left out. A named address that resolves to nothing is kept as
`"found": false`: it is a broken link or a slug whose form has no such mode.

### Not covered, and why

- **Addresses made by a route convention** (`RouteConvention`): the input is open-ended, so the set cannot be listed.
- **Code controllers under `/api/v1`, MVC areas and Razor pages**: these are not definitions and have no resolution path to read.
- **Parts hidden by their data** (an empty record, a missing row) and **row-level scopes** (entity row scopes, grid view scopes, the owner of a change set, the stage of a workflow
  instance, the access-control guard of an operation): the world has no rows.
- **Edit-form row loaders** (`EntityRecordLoader`, `RecordFormLoader`): they are hydrators that read a row, not handlers.
- **What a handler does** (rows written, mail sent) and the save-exposure refusal at run time: these need SQL Server and real rows. That belongs to T3.

## Files

- `PEMS.Tests/Surface/Goldens/<group>.json` (`Goldens/platform/<segment>.json` for a platform group): the surface as recorded.
- `PEMS.Tests/Surface/Accepted/<group>.json`: the changes accepted since then, as a JSON array (`[]` when there are none).

The test `SurfaceParityTests.The_surface_of_the_group_is_its_golden_with_the_accepted_changes(group)` applies the accepted changes to the golden and compares the result with the surface now.
It prints every applied removal and widening, also when it passes.

## Reading a failure

The message lists one block per thing that changed, then one line per difference:

```
The surface of survey differs from its golden and its accepted changes: 3 thing(s) changed.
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
- `role R`: what role `R` may open, sees, finds in the menu or may step changed, while the address itself did not. This is usually a grant.
- `WIDENS`: a role gains access. That is a loss by the owner rule (a role that gains access is not an improvement): fix it, or accept it with its SCRUM key.
- `stale accepted change`: an accepted entry whose `old` is not what the golden holds. Fix the entry or re-record.

Pointers are JSON pointers: `~1` is `/` and `~0` is `~`. An order list (`fieldOrder`, `columnOrder`, `partOrder`) only differs when the entries on both sides change their order. An
added or removed entry is reported where it is described.

## Accepting a change

When a difference is intended, for example a field renamed by a decision or an address moved with a redirect kept, add one entry per difference to
`PEMS.Tests/Surface/Accepted/<group>.json`:

```json
[
  {
    "pointer": "/addresses/~1p~1survey.campaign/permission",
    "old": "survey.campaign.read",
    "new": "survey.campaign.view",
    "reason": "Permission renamed in the conversion; the role grants moved with it.",
    "jira": "SCRUM-1234",
    "kind": "change"
  }
]
```

- `old` is the golden value. Leave it out (or set it to `null`) for an addition. `new` is the value now. Leave it out for a removal.
- `reason` must not be empty, `jira` must be `SCRUM-<n>`, the issue where the change was decided, and `kind` is `improvement`, `change` or `removal`.
- An entry that takes away a whole address (`/addresses/a`), a whole role (`/roles/r`) or a whole top-level collection (`/addresses`, `/roles` ...) is refused unless its kind is
  `removal`; it then shows as a stale accepted change. An entry that replaces `/addresses` or `/roles` with fewer addresses or roles (or empties one) takes those away as a whole too
  (SCRUM-1301), and anything it adds under `/roles`, at any depth (a role, an address a role may open, false turned true), is a widening.
- A loss (`new` missing) needs a decision. Do not accept a loss to make the test pass. Restore the capability instead (see "Make it fit"). A role that gains access is a loss too.

## Re-recording

Re-record only on purpose: after a conversion is done and reviewed, the accepted changes are folded into the golden.

```powershell
dotnet build PEMS.slnx -c Release -v q -m:2 -nodeReuse:false
$env:PEMS_GOLDEN_RECORD = '1'; $env:PEMS_SURFACE_MODULES = 'survey,platform/pc'   # leave PEMS_SURFACE_MODULES out to record every group
dotnet test PEMS.Tests -c Release --no-build --filter "FullyQualifiedName~PEMS.Tests.Surface.SurfaceParityTests.The_surface_of_the_group"
Remove-Item Env:PEMS_GOLDEN_RECORD, Env:PEMS_SURFACE_MODULES
```

Recording writes `Goldens/<group>.json`, clears `Accepted/<group>.json` to `[]` and **fails** with "goldens re-recorded; run again without PEMS_GOLDEN_RECORD", so a recording never
passes as a check. `tools/tests/Run-OptimisedTests.ps1` refuses to run while `PEMS_GOLDEN_RECORD` is set. Review the golden diff in the pull request: every line removed there is a loss.

A new group gets its golden the same way. A golden or accepted file whose group no longer exists fails `Every_golden_and_accepted_file_belongs_to_a_group`.

## The proof

`SurfaceProofTests.Removing_a_field_a_button_permission_and_a_role_grant_is_reported_as_exactly_those_three` (a model module) builds a second world over a copy of the survey
definitions with three losses: the field `text-fa` removed from the question form, the permission removed from `survey.campaign.create`, and `Survey.Respondent` removed from the
`survey.question.read` grant. The check reports exactly `address /a/survey.campaign.create`, `field text-fa` and `role Survey.Respondent`.

`SurfaceProofTests.Five_losses_and_a_widening_in_a_record_type_module_are_each_reported_as_their_own_change` (a record-type module, corp-strategy) builds a base world where
corp-strategy has a permission on a page part (the record part of the cost details), a permission on a row action (the toggle of the actions grid) and a repeating-row field on the cost
form, then a second world with:

1. `CorpStrategy.UnitRep` removed from the `CorpStrategy.UnitEdit` grant;
2. the part's permission removed (the part is then shown to roles without `CorpStrategy.Edit`);
3. the row action's permission removed (the renderer's `KeepPermittedActionsAsync` then keeps it for every role);
4. the `min` rule removed from the `amount` field;
5. a column removed from the repeating rows of `costLines`;
6. a widening: `CorpStrategy.Viewer` added to the `CorpStrategy.Edit` grant.

Each is reported as its own change and nothing else; the widening is marked `WIDENS` and listed as applied when it is accepted.
