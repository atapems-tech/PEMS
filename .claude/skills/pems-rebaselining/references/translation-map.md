# Translation map: baseline construct to current pattern

The baseline (reference commit `1cb3670a8d9f48ef40f68bbd988eaf87aa20f510`) is an MVC application: controllers, Razor views, inline scripts, ViewBag lists, TempData messages. The current product serves the same behaviour through generic hosts (`/p` page, `/f` form, `/a` action, `/d` data, `/x` file), registered components and their inputs. Rebaselining reads a baseline screen construct by construct and writes each one with the row below. A row that has no current pattern is a **foundation gap**: it becomes (or extends) a foundation issue, never a screen exception.

Open the baseline source in `../wt-old` (or `git show 1cb3670a:<path>`) beside the current definition. Read the controller action and its view together: the view shows what the user sees, the action shows what the server checks and returns.

## 1. Server side

| Baseline construct | Current pattern | Where to look | Notes |
|---|---|---|---|
| POST action that changes data (`[HttpPost]`, `TempData["Message"]`, `RedirectToAction`) | Action definition `action/core/<key>.json`, handler `operation.invoke`, over a service method marked `[PemsOperation(Model, Action, Permission)]` | `IxxxOperations` interfaces in `PEMS.Application/Interfaces`, `OperationDefinitions.cs` | Keep every rule and message of the old action; the message becomes `success` or the `Error` text of `(bool Success, string? Error)`. |
| `_permissionService.HasPermissionAsync(roles, "M", "A")` at the top of an action | The third argument of `[PemsOperation]` (`"M.A"`): a floor the definition can only raise | catalog test `OperationCatalog.Scan(...).Get(model, action).Permission` | Add a catalog floor test for every converted permission check. |
| A check inside the body (row visibility, current approver, own record) | Inside the operation: `throw new UnauthorizedAccessException()` (403) or a refusal | `LetterOperations.AccessAsync` is the example | Never move a body check into the definition only. |
| `[RequirePermission("M","A")]` attribute | Same floor on the operation | | |
| Separation-of-duties / access-control call (`IAccessControlService`) | `guard { resource, action, resourceId, mode }` on the action | chapter 04 section 7 | |
| Work-order section/phase check | a named gate of the model with `refused`, asked by `record.read` with `gate` in the steps; `record.create` of the change log | | |
| Current employee, user, roles, IP, culture | args `context:employeeId|userId|roles|userName|culture|ip|userAgent|disciplineId` | | Never post them from the form. |
| `RedirectToAction(nameof(Details), new { id })` | `redirect: "/X/Details/{id}"` (placeholders from posted values) | | |
| Redirect to a record the action created | The operation returns `int` (or a value the action returns); `redirect: "/X/Details/{result}"` | `int created =>` branch in `OperationDefinitions.cs` | |
| Redirect back to the page the user came from (`returnUrl`) | `"redirectBack": true` plus a hidden `returnUrl` input | letter bulk, saved filters | |
| `RedirectToAction("Index")` after an error with `TempData["Error"]` | Refusal: the host returns to the action's resolvable `redirect` with the message | | |
| Model binding of an entity (`Create(EngineeringDocument doc)`) | Form definition `/f/<key>` + action whose operation takes the fields (or an options object / input record) | `FormDefinition`, `field()` kinds | Field kinds: Text, TextArea, Number, Date, Select, Checkbox, File, RichText, Password, Money, Time, Radio, Switch, Tags, CheckboxMatrix. |
| GET Edit that loads the record into the view | Form `load: { model, action }` on `/f/<key>/{id}` | `FormLoad` | |
| `ViewBag.Projects = context.Projects...` (dropdown) | Select field with `optionsFrom: "<data-source key>"`; data source provider `operation-options` (a read operation returning `{value,label}`) or `entity-options` | `MdbOptionsOperations` | Keep the same filter (active only, order). |
| `IFormFile file` (one, required) | Operation parameter `byte[]` or `OperationFile`, arg `file:<field>`, action `upload { profile, maxFileMb }` | `OperationFileTests` | Optional file: `OperationFile?`; many files: `IReadOnlyList<OperationFile>`. |
| `List<int> ids` from checkboxes | Parameter `List<int>`/`int[]`, arg `field:ids` (repeated field) | `OperationIdListTests` | |
| `[FromBody]` JSON endpoint called by a page script, answering `{ok, error}` | Action definition posted with `Content-Type: application/json` and `Accept: application/json`; the host answers `{ok, message}` or 400 `{ok:false, error, errors}`; JSON arrays of plain values arrive as one comma separated text | `FormHostController.Run`, `ActionValues.FromJson` | The page script must read a 400 as `{ok:false}`, see `pems-cartable.js`. |
| GET JSON lookup (`Json(await service.SearchAsync(q))`) | Data source `/d/<key>` with provider `operation`, args `param:<name>`; answers `{items, total}` | `IDccOperations` | Do not name a parameter `q` (the grid query reserves it). A single object comes back as `items[0]`. |
| GET list page (`Index` with filters and paging) | Page definition with a grid region over a data source (`entity` or `operation` provider), filters, row actions | `pems-list-page` skill | Row actions: `url`, `method`, `showWhen`, `confirm`, `tone`. |
| GET details page | Page definition (record view, tabs, related grids) or a kept view while the page engine lacks the part (record the gap) | `PageRenderer`, record-view | |
| Excel/PDF export (`File(bytes, ...)`) | Operation returning a result with `Bytes`, `FileName`, `ContentType` | `FileOf` in `OperationDefinitions.cs` | |
| Background job enqueue | Step `action.queue` of an action: another action after the commit, in the background | `ActionQueueStep.cs` | Its failure runs the action named by `failed`; it is not tried again. |
| Role gate that is not a module permission (`ImportCatalog.CanUse`) | Inside the operation with `List<string> userRoles` (`context:roles`) | | |

## 2. Screen side

| Baseline construct | Current pattern | Notes |
|---|---|---|
| `<form asp-action="X">` on a kept Razor view | `<pems-form action="/a/<key>" method="post">` plus hidden inputs for what `asp-route-*` carried | Use when the view is not yet replaced by a page definition. |
| Bootstrap markup, hand-written tables, badges, buttons | Registered `pems-*` components (guideline 02); never new hand-written markup | |
| Tabs on a details page | Page regions/tabs of the page engine (`hideWhenEmpty`, icons) | SCRUM-857 is the loss when tabs were flattened. |
| KPI tiles above a list | `kpi-tile` with a record binding to `/d/<key>` | SCRUM-825 gap for counts from a data source. |
| Charts | Registered chart component over a data source | |
| Inline script that builds markup | Registered component or script template (`pems-*` scripts, `Tpl.fill`) | |
| Modal with a form | Shared form dialog (`/f/<key>` in a dialog) | SCRUM-895, 896 are open losses of the dialog. |
| Screen-specific layout or look (CSS in the view, a different stepper, a strip that starts hidden, a wider column, a smaller toolbar) | The component's default restored to its baseline look; a screen that differed sets the component's `variant` (general look name: `minimal`, `outline`, `toolbar`, `icons`, ...; `default` or none is the baseline) and `size` (`sm`, `md`, `lg`) in its definition; the variant table and `[data-pems-variant]`/`[data-pems-size]` CSS hold the look; no variant fits: add a general-named one to the component | Typed Baseline, owner decisions 2026-12-02 and 2026-12-03 (SCRUM-1024: `type` renamed `variant`). Never a screen name; check the other consumers after the slice. |
| Localized text in the view (`@Localizer["Key"]`) | `TranslatableText` `{en, fa}` in the definition | |

## 3. When no row fits

1. Search the registry, the catalog and the existing definitions for the closest capability (guideline 04 section 7: use, then modify, then create).
2. If an existing capability almost fits, it gets a new **optional input** with a backward-compatible default. That change is a foundation slice (shared code, its own tests, all known consumers).
3. Only when nothing coherent exists, create a new registered generic capability.
4. Record the gap as a foundation issue that blocks the screen issue; the screen issue continues with the rows that do fit.

Known open foundation gaps (check Jira before reusing this list): a data source answering one nested object (cartable reads); an action answering structured field errors plus extra data (DCC incoming registration); request-dependent form options (SCRUM-820); multi-select field (821); page filters from a data source (822); KPI counts from a data source (825); details pages with guarded commands (817).
