---
name: pems-definition-engineer
description: How to add or change a PEMS page, form, action, data source, menu or permission as DEFINITIONS (JSON in the data layer) with no code: file layout, operation.invoke settings (args sources, guard, phaseGuard, options objects), redirects, messages, tests and migrator feed. Use for any "convert controller X" issue and for any new screen.
---

# PEMS definition engineer

**Model first (owner 2026-12-16, [chapter 10 section 0.2a](../../../docs/guidelines/10-module-development-pattern.md)). Read this before the rest; it wins.**
- Put forms, lists, detail page, actions, rules, access, print layout, import and texts **inside the model definition**, and the life cycle into its **flow**. A screen definition is only for a page that joins several models or none. Sections: [chapter 14](../../../docs/guidelines/14-four-kinds-structure.md).
- Write **no new** `[PemsOperation]`, named function, service, entity class or `DbSet` (the model names its table in `storage.adopt.table`), and do not move old module code to another folder. A missing capability is an engine input; a special behaviour of one definition is an optional engine input that only that definition sets; an engine or component never names a module, a slug, a table or a module entity (the lock refuses it: `engine-names`).
- Before the first edit run `python tools/module-guard/plan_check.py <plan or module key>`; before pushing `python tools/module-guard/module_code.py --explain`.
- A module is finished completely before the next one starts. Moved code is not progress.
- The `operation.invoke` text below explains the old code that is still running.

Files: `PEMS.Persistence/Definitions/System/{action,form,page,data-source,layout}/<app>/<key>.json` (fed to the database by the migrator; hot reload in dev). Hosts: `/a/{key}` action, `/f/{key}` form, `/p/{key}` page, `/d/{key}` data.

**Action** = `{kind:"action", key, appKey, version, title, payload:{kind:"handler", handler:"operation.invoke", parameters:{model, action, args, guard?, phaseGuard?}, success:{en,fa}, redirect:"/X/Details/{id}"}}`.
- `model` + `action` select a service method marked `[PemsOperation(Model, Action, Permission?)]` on its interface; the permission is a floor a definition can only add to. Run `OperationCatalog.Scan`; add a catalog permission assertion.
- `args` sources: `field:name`, `literal:text`, `context:employeeId|roles|userName|culture|ip|userAgent|userId|disciplineId`. Options objects bind from same-named fields; text lists only for parameters whose name ends in `Roles`; omitted = null; actor records are built from context by constructor parameter names.
- Answers: `(bool, string?, ...)`, bool, void, int; business exceptions (InvalidOperation, UnauthorizedAccess, DbUpdateConcurrency, Exception) become messages.
- `guard {resource, action, resourceId, mode:"sod"|"strict", message?}` = access control plus denial record; the part of a record in a stage = a named gate of the model: `record.read {recordType, gate, deny, flowStep}` before the writes, `record.create` of the change log after them, `refused` of the gate for the row a refusal writes (guideline 15).
- Redirect placeholders `{name}` come from posted values; a new id from a result needs the result-binding step (SCRUM-594).

**Procedure for a controller issue**: inventory its actions (`plan/sheets/definition-inventory.md`); read every message, rule and access check; write them into the model and its flow (do not extract a new service); point the view forms at `/a/<key>`; delete the controller action, view and inline script; test through the real handler; add the feed; list browser QA lines. Never add a handler per entity: if the generic one cannot express it, the issue is an engine issue (guideline 04 section 7), not a special case.

UI uses `pems-*` components only (guideline 02); text is `TranslatableText` fa and en.

- **Robust Flexible DEC (owner 2026-12-03, guideline 10 section 0):** the one development pattern. Data -> Engines -> Components: the database holds every definition and record (JSON files are the install package; reading files is development-only hot reload), engines read only the database and know no module, engines build screens by choosing registered components. Ladder for every need: Use -> Extend (a `variant`/`size` or a named input, default unchanged) -> Create (last, candidates recorded). Nothing hard-coded, code only in engines and the library, every text fa and en. The bullets below are its parts. Develop with `Definitions__Files__Serve=true` locally, then prove the database path before the PR.
- **Robust flexibility (owner 2026-11-29):** all product work stays in reusable engines, registered components and their controlled inputs/settings. Inventory, use an existing capability, safely modify the closest one, then create a new registered generic capability only when the need has no coherent existing home; never add a per-screen fallback. Name the layer and reuse/modify/create decision in the issue, fix it once for every screen, and regression-test that layer ([chapter 0 section 3a point 2a](../../../docs/guidelines/00-task-lifecycle.md), [chapter 4 section 7](../../../docs/guidelines/04-platform-direction.md)).

- **A module is data (owner 2026-12-03):** there are four kinds, model, module, flow and screen, and no other; pages, forms, sources, actions, menu entries, permissions, starting rows and help are parts of them, each with one home (chapter 10 section 0.2a); files `Definitions/System/{model|module|flow|screen}/core/{key}.json` (`appKey` core, the key starts with the module); providers `record`, `record-options`, `record-aggregate` and handlers `record.create|update|delete`, `workflow.start` replace an entity class. A gap is an engine request under SCRUM-7, never module code ([chapter 10](../../../docs/guidelines/10-module-development-pattern.md), [how-to](../../../docs/how-to/build-a-module-as-data.md), [ADR-0017](../../../plan/adr/0017-module-as-data.md)).
