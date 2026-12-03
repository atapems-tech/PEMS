# 10. Module development pattern - a module is data

Status: v1.0 - 2026-12-03 (owner decision, [ADR-0017](../../plan/adr/0017-module-as-data.md), SCRUM-997). Read it **before any work on a new module or a new process**, and before any change to an engine or the component library.

## 1. The rule in one paragraph

A new PEMS module is **only definitions**: JSON files under `PEMS.Persistence/Definitions/System/{kind}/core/{module}-{name}.json`: `appKey` stays `core` (the page, form, action, data and file hosts resolve `core`) and the **module key** (lowercase letters, digits and `-`, for example `strategy`) is the prefix of every key, so `{module}-` names the module's files, addresses (`/p/{module}-...`) and record types that the system seeder ships into the database tables at every start (and the migrator package ships to a customer). Its records, value lists, sample records, forms, pages, reads, writes, routes, menu, process, permissions and help are all definitions. **Code changes are allowed only in the component library and the engines**, and only when no existing capability can express the need; every such change is generic and serves every module. Edits and creations for a module are limited to the **inputs** of components and engines that come from those definitions.

## 2. What a module is made of

| You need | Write this definition | Notes |
|---|---|---|
| A table of records | `record-type` | real table `mod.{Module}_{Key}`, additive schema, field types in ADR-0017 point 4 |
| A value list (status, category, type) | `reference-data` with `recordType` or a platform list | rows with stable `key`; customer rows are never touched |
| Demo rows | `reference-data` with `sample: true` | synthetic only, applied when `Definitions:Samples:Apply` is on |
| A list, detail, dashboard or text page | `page` (+ `layout`) | page templates are components (ListPage, DetailPage, DashboardPage, content blocks) |
| A form | `form` | fields, validation, messages, conditions, steps |
| A read (grid, options, aggregate) | `data-source` (`record`, `record-options`, `record-aggregate`) | rights of the user, paging, search, sort |
| A write | `action` (`record.create`, `record.update`, `record.delete`, `record.createFrom`, `action.steps`, `file.upload`, `file.export`, `pdf`) | `unique`, `deny`, `required`, `defaults` rules; one action for several writes; child rows from a template list with `record.createFrom` |
| An address | `route` | `/p/{page}`, `/f/{form}`, `/a/{action}`, `/d/{data-source}` |
| A menu entry | `menu` | visibility by the permission rule language |
| A process (states, approvals) | `workflow` + steps `workflow.start` / `workflow.execute` | stages with keys, transitions, roles; the record's `status` field follows the stage |
| Permissions and roles | `permission-set` | `Module.Action` permissions, roles, default grants; `DefinitionGrants` for per-definition access |
| Save rules over thresholds the customer keeps and counts of other records | record-type `rules` (`when`, `message`, `field`, `settings`, `counts`) | checked by the engine on every create and update after the computed fields; thresholds live in a settings record type the customer edits |
| Which rows a role may see (confidentiality level, own rows) | record-type `rowAccess`: `[ { "roles": [...], "where": { field: value, "$user" or { "in": [...] } } } ]` | the engine applies it to every read and every write by id, so no data source or action can bypass it; a role with no rule sees nothing; a row the user may not see is "not found" |
| Help and reference procedures | `help-article` | neutral text in fa and en, category, related articles, standard reference |
| Reports and KPIs | `data-source` `record-aggregate` + dashboard `page`, `file.export`, `pdf` | no report code |
| Attachments | `file.upload` step writing a `file` field | upload guard and storage provider are the engine's |

The how-to with a worked example: [docs/how-to/build-a-module-as-data.md](../how-to/build-a-module-as-data.md).

## 3. What a module must never contain

A controller, a Razor view or page, a static script or style, a domain entity class or DbSet, an EF migration for a module table, a C# seeder, a module service, handler or provider, a resx key for a definition text, a hard-coded menu item, a key-based branch inside an engine (`if (key == "my-module")`), or a copy of a component. The CI guard (section 6) refuses these files.

## 4. When the engines or the library cannot express what you need

1. **Inventory first**: the kinds above, `python tools/definition-audit/audit.py`, the component registry (`PEMS.UI`, `UiKeys`), the handler and provider keys (`DefinitionKinds`, `DefinitionActions`), chapter 4 section 7.
2. **Use** an existing capability; **modify** the closest one with an optional, backwards-compatible input; **create** a new generic capability only when nothing fits (chapter 2 section 1, chapter 4 section 7).
3. **Ask** with a Jira issue under the engine epic (SCRUM-7), worded generically ("a grid column that shows a progress bar", never "the strategy page needs ..."), listing the consumers. Search first; add yourself as a consumer of an existing issue (rule 28).
4. **Continue** with everything that can already be expressed; never wait idle and never work around the gap with module code (chapter 0, dependency rule).
5. The engine or library change is its own branch and pull request, declared with `engine-change: SCRUM-n` in the description, with tests (run at the owner's go) and a registry/manifest row where the library requires one.

## 5. How a definition reaches the database

- **Product release**: the file under `PEMS.Persistence/Definitions/System` is copied as `definitions-system`; at start the `SystemDefinitionSeeder` ships it (create new, upgrade unchanged, keep customised); the appliers then create tables and columns, permissions, lists and samples, workflows and help (ADR-0017 point 2). A broken file stops the start, so the startup check is the first test.
- **Customer without a new release**: the same files go into a signed migrator package (`feed`), applied by the migrator (chapter 4 section 7, "The migration package").
- **Administrator change**: through the definition workbench and designers (draft, impact, publish, roll back); a customised definition is never overwritten by a later ship.
- Pull request description: `definitions:` lists the shipped files, `migration: none` for a module, `feed:` the package if any (change manifest, SCRUM-585).

## 5a. Switching a module off (SCRUM-1023)

- Every module can be switched off per installation; all others stay on. The switch is data of the module, never a setting in env (SCRUM-1030): the definition `module/core/{module}.json` (key = the module key, payload `{ "enabled": true | false }`, title and description in fa and en). A new module ships one with `enabled: true`. Switched off, every definition whose key is the module key or starts with `{module}-` is hidden (pages, forms, actions, data sources answer 404; menu, help, reference data, permissions, workflows and record types are not applied); nothing is deleted. An administrator publishes `enabled: true` to switch it on again; it takes effect within 30 seconds.
- A switched-off module is hidden by its key prefix: every definition whose key is the module key or starts with `{module}-` is "not found" for the runtime (pages, forms, actions and data sources answer 404) and is not shipped by the menu, help, reference-data, permission-set, workflow and record-type appliers. The sidebar also hides an item whose key, or whose `/p/`, `/f/`, `/a/` or `/d/` link, belongs to the module, so items synced before the switch disappear too.
- Nothing is deleted. Remove the key and restart to switch the module on again; its definitions ship as before.
- Limits: rows a module added to another module's list (for example indicators in the indicator bank), tables and permissions created before the switch stay in the database; they are not shown by the module's pages, because those pages are gone. A module whose data must not survive is retired by a migration, not by the switch.
- Do not switch a module off by deleting or renaming its files: the switch is the only supported way.

## 6. Guardrails (SCRUM-998)

- `python tools/module-guard/guard.py --base origin/main` runs on every pull request (`.github/workflows/module-guard.yml`): it fails on a new module-code file (section 3), asks for `engine-change: SCRUM-n` when engine or library code is added, and checks every definition (envelope, path = `kind/appKey/key.json`, known kind, both `fa` and `en` in every translatable text and the bilingual rule of section 7a, no script, inline style or external address). Run it locally before you push; `--self-test` checks the guard itself.
- The ratchet test (SCRUM-611) still fails a new view or controller action when the build runs.
- Reviewers refuse a module pull request that changes anything outside `PEMS.Persistence/Definitions/System/*/core/{module}-*.json`, the plan, docs and tests.

## 7. Data and content rules

- Sample data is synthetic: invented names, codes and numbers; never data of a customer, partner or real person; no logo or organisation identity. Mark it `sample: true`.
- Reference procedures are neutral and bilingual (fa and en); a source document is read only, never copied with its identity.
- Texts live in the definition as `{ "fa": ..., "en": ... }`; never a resx key for a definition text.

## 7a. Bilingual rule (owner 2026-12-03, SCRUM-1003)

**Every text a module produces or accepts exists in Persian and English**: definition titles and labels, messages, validation and error texts, menus, process states and button labels, permission and role names, help and reference procedures, seed and sample data. A definition with a missing language **stops the application start** (with the pointer of the text) and is **refused by the module guard** in CI.

- A text in a definition is `{ "fa": "...", "en": "..." }`, both filled; the envelope `title` is always such a text, never a plain string.
- A text kept in a **record** (a value list's name, a record's title) is a **Persian twin**: an English text field `x` and a Persian text field `xFa` (as the platform lists already use `name`/`nameFa`). A `xFa` without `x` is refused; a shipped row (value list or sample) that fills one fills both. The record engines (`record`, `record-options`, grid lookups) show `xFa` to a Persian reader when it is not empty, so a list or a select shows `x` only and each reader sees their language.
- A workflow stage has `name` and `nameFa`; a transition `label` comes with `labelFa`.
- A permission set's permission and role titles, and a help article's title, summary and body, are fa/en texts.
- Engine messages (refusals, errors) are written with both languages in the code (`TranslatableText.Of(("en", ...), ("fa", ...))`), never one.
- A text is an object whose keys are language codes and whose values are strings, and it must hold both fa and en. Name maps are never texts even when a key looks like a language code (`"map": { "id": "itemId" }`): the objects under `args`, `optionsArgs`, `options`, `map`, `match`, `values`, `defaults`, `where` and `tones` are skipped by the start check and by `tools/module-guard/guard.py` (SCRUM-1026). Any other name map with two-letter keys needs its property added to both lists.

## 8. Roles

- **Module builder** (developer or agent): writes definitions only, runs the guard, opens the module pull request, asks for engine/library changes.
- **Definition engineer / engine owner**: extends engines and the library generically, keeps kinds, schemas, samples and tests, answers engine requests.
- **Product manager**: words module stories as definitions and engine requests as generic capabilities.
- **QA**: checks a module in the browser from its definitions (chapter 7), and that no module code was added.
- **Owner**: approves exceptions (none expected) and architecture changes.
