# 13 - Known pitfalls (check every line before you push; owner 2026-12-12, SCRUM-1250)

Known bugs and gaps from earlier rounds. Each line cost at least one fix round already. The numbers are stable: briefs cite "pitfall N". After every train failure or review finding the main session adds a line ([chapter 12 section 4](12-redesign-working-method.md)); it is not renumbered.

## Compile and merge

1. Code written without a build had compile errors (6 in 35 PRs). Before you use any type, method, property or constructor, `git grep` it and read its exact signature, namespace and usings. No guessing names.
2. In C#, a pattern or out variable in an if-condition stays in scope for the rest of the block. Do not reuse the same name later in the method (CS0136).
3. When you append to `EntityCatalogDefaults.cs`, keep the closing `))` (PR 995 broke `main`). Re-read every edit to a shared list line by line.
4. Two streams editing the same method conflict (B1 against the surface test in `ModelWorkflowRuntime.CheckAsync`). Stay inside your stream's files. If you must touch a shared method, add a small new method and call it, instead of rewriting the body.
5. Never edit `Program.cs`, `PEMSDbContext.cs`, `RegisteredDefinitions.Menus.cs` or `EntityCatalogDefaults.cs` directly. Register through the `EngineRegistrations.*.cs` partials (C0).

## Access and security

6. Never catch `DbException` or `Exception` broadly inside an access or flow check: that fails open. Catch only the specific "not made yet" codes (SqlException 207, 208) and let everything else fail the action.
7. A gate must call the same check the run calls (one code path). Never copy a rule into a second place, and never re-derive product rules inside a test.
8. Widening access is a loss. That covers a new role, a role reaching more, a missing permission on a page or form, and a nonexistent role name ("Admin": map it to `SystemAdmin`).
9. Role and permission names: in-memory comparison is case-sensitive, SQL Server's is not. Use the exact spelling.
10. An admin-editable table that feeds an authorization decision (for example workflow history feeding separation of duties) is a security gap. Flag it in the PR.
11. Keep the old order of checks exactly (section guard, then lifecycle, status, discipline, actor, dates, then deny, guards, check, write), including the refusal logs.

## Parity (nothing lost)

12. Reuse the old engine's rules before writing new ones. Example: `ActionConventions` derives an action only if a screen offers it; re-making that rule lost it once.
13. Every user-visible text is fa and en. Reuse the old texts word for word when porting.
14. Before adding a route, check the existing routes: `/f/{key}` belongs to `FormHostController`, so record files use `/rf/`.
15. Legacy and carried-over rows must not change new behaviour (ruling 2: only `ActionType Start` rows are start rows; unmatched rows get `legacy:true`).
16. In-memory test worlds skip SQL-only start-up steps. List each skipped step with its reason; never mark a step as run when it did not run.

## UI

17. No hand-built DOM in JS (`createElement`, `appendChild`, `innerHTML`); the AdoptionRatchet test fails on it. Put the markup in a server template and clone it with `PemsTemplate.clone` (SCRUM-1280, SCRUM-1291).

## Registries and tests

18. A new handler, provider, controller or test class updates, in the same commit: `ShippedKinds`, `plan/migration-classification.csv`, the rest-inventory classification, ratchet baselines and `OPTIMISED_TESTS.md` when the tiers change.
19. Never loosen an existing assertion. Heavy (SQL) tests are written but not run until after R17.
20. A test step longer than about 5 minutes gets its own timeout in `Run-OptimisedTests.ps1`.
21. Tests assert behaviour (input, then the expected output); they do not restate the implementation or build the expected value with the code under test.

## Definitions (owner 2026-12-18)

22. An engine input built for a conversion that did not happen stays unused (about 30 inputs in main on 2026-12-18). Merge a new input only together with the shipped definition that uses it.
23. Moving module code into `PEMS.Web/Functions` or a named function is not progress (waves W1-W5 deleted 0 lines). A conversion counts only when the old C# is deleted in the same train.
24. A definition that calls module C# (`operation.invoke`, `operation`, `function.call`, `computed` ...) is module code in JSON. New definitions never do it; the lock refuses it.
25. A fifth definition kind or a list kept in C# (menus, shipped data, reference lists) splits the truth. Everything is one of the four kinds of [chapter 14](14-four-kinds-structure.md) and lives in the database.
26. Old-style members (`pages`, `forms`, `sources`, `actions`) inside a model are a step, not the target. New work fills `list`, `form` and `detail`.
27. The same engine file was reworked in many rounds (fix rounds, waves, trains). Plan a module's engine changes once and make them together; never rewrite a part another module just finished, extend it.
28. A golden re-record is read, never trusted. Diff every role set, row and address change: each one is fixed or gets an `Accepted` entry with its reason. A blind re-record hid 36 write actions that suddenly showed for all 83 roles (wave 2 audit, 2026-12-20).
29. Before a service is deleted, list every check in it (eligibility, row filters, validation, refusals, normalize, limits) and map each to a definition rule or an engine input. A check that is not mapped is lost behaviour, not a simplification.
30. A deleted test is replaced by a spec test on the shipped definition (at least: a user without rights is refused, and the row is not visible). Deleting tests of a deleted service without a replacement removes the authorization and IDOR checks with it.
31. Creating a missing lookup row in an import commit is a write to another module's table. It runs under the profile's commit right and only through the catalog's Writable properties; never add a Writable property for an import without checking who else can write the entity (an entity with no create permission is not reachable by a generic form).
32. An import that makes rows while committing must undo them with the row: the commit takes a savepoint per row and forgets the rows it cached when the row is refused (`StagedImportEntities.Forget`). A cache that outlives a rolled-back row points to a row that is not there.
33. Editing definition or C# files in this repo: many are CRLF (some with a BOM). A script that reads and writes text with newline translation rewrites every line. Use a byte-preserving edit and check `git diff --stat` shows only the lines you meant.
34. A month bucket cuts the date itself, not its text: `RecordValues.Shown` turns a date into text before grouping, so the bucket path hands the first column over as read. A new group kind that needs the raw value must say so in `QueryAsync`, or it silently groups nothing.
35. A dashboard or report figure that is a count over a child model must carry the filters of its parent through a path where (`parent.field`), not copy them as own fields: the old report counted only the submissions of active, filtered items, and a count of all submissions is a different (wrong) number.
36. A table-only adoption (`adopt.table`) trusts the definition's column names: a misspelt column fails when the first record is read or written, not at start, and a base column that takes no null and has no database default but is not mapped makes every insert fail. After changing `columns`, open one record and create one in a test copy. Never forget an entity (empty migration) while a service or the row scope still reads its class, and never let the scaffolded migration drop the tables: the rows of an adopted table are the module's data.
37. The `index` step of a model runs after the rollups and inside the open transaction when there is one; it swallows every failure of the knowledge base. A test that expects an index entry must run with a real `IKnowledgeBaseService`, and an entry that is missing is never a reason for a write to fail.
38. `takes` drops a value silently (no message): a user without the permission posts a letter number and gets a generated one. When a screen must tell the user why, show the field only to holders of the permission (a `hidden` or `when` on the form field) instead of relying on the refusal.
39. A number counter shared by old C# and a model must be seeded from the old table once (migration `Scrum1250LetterCounters`); a model that starts its counter at 1 next to a table that is still counting repeats numbers. A number typed by hand can still collide with a generated one: the model's `unique` rule on the number field refuses it.
40. A `legacy` seed rebase moves ownership only for rows whose old-shape fingerprint equals the stored hash; change `names` in a list that has shipped and every row looks edited. A `fill` or `addMissing` list has no ownership state, so a removed row is never retired, and a unique column (a standard's identifier) can refuse a fill: it shows as a list problem, not a crash.
41. A counter type that has no entry in `NumberingService.Defaults` is made on first use (SCRUM-1250): a definition's `{counter:type:scope}` needs no code. The price: a typo in the type string silently starts a new counter that restarts at 1, and nothing flags it. Copy the type from the model that already uses the counter, and look in the counters table after the first save.
42. `lookup.property` in `search.fields` and `search.subLabel` (and in a grid's `search`) is checked at load against the lookup field and the property it names; a model target is read by its own text fields, so a property the reader may not read finds nothing, silently. Name the property of a lookup field of the same record type, and open one hit in the running app.
43. `search.weights` must have exactly one number above 0 (up to 10) per entry of `fields`. Validate reports a wrong count, but `Parse` then returns no weights, so a skipped load check means unweighted scores. Change `fields` and `weights` together.
44. The record search is a plain LIKE over the declared fields: the old full-text CONTAINS path and the fuzzy fallback pool are gone, and a hit is limited by the model's row access (a model with default row access `none` shows nothing to a user without its view permission). A search that used to find "near" matches now needs the field list to carry the words.
45. A raw `{field}` slot in `search.url` is not escaped, so a value that starts with `/` could turn the address into `//host`. Validate refuses an address whose first part is a raw slot other than `{id}`; use `{field|url}` for text, and keep the slot after a fixed path part.
46. A navigation badge `source:<slug>` is counted only when an active menu item declares that exact key (`NavigationBadgeService`); the endpoint no longer counts any source a client names. A badge key set by hand on an item that an administrator edited keeps the old key after a rename and its badge disappears silently: re-point it in the menu editor.
47. `record.measure` counts without a rights check of its own: the rights are those of the write step of the same action. An action with only a measure step must carry its own gate (`permission`) in the definition, and the whitespace-only text counts as filled in a `"null": false, "ne": ""` measure (the old C# trimmed it).
48. Engines and components name no module (owner 2026-12-20): the module-code lock (`engine-names`) refuses a new module slug (`vdr.item`, `help-article-view`), a module table name or a module entity type inside a string or identifier of an engine or component C# file, and the count of existing ones may only go down. A slug, table, column or type is an input of the definition; a permission name or menu text of a module belongs to its module definition. A generic example in a comment or a test uses `example.*` or `shop.*`.
49. A permission set `matrix` row is added only when the role has no row for that module: changing a role's flags in the definition later does not change an installed copy (the administrator's matrix wins). Change the flags in the screen, or ship a new set under a new key for a new module.
50. `settings.linkTargets` entries are merged across modules and the first module key wins, so two modules naming the same business object type silently keep one address. A type with no entry opens nothing in My Work; add the entry when a flow starts producing a new business object type.
51. A service that reads a count through `IDefinedCounts` or `IDefinedReads` is built with that service optional (`= null`) for old callers and tests: with none, the count is 0 and a kick-off cannot be scheduled. Register the service in `Program.cs` and pass it in the tests that check the value (`FakeDefinedReads`).
52. An `allRows` source skips the model's row access: it must stay bound by `param:` or `$user` (the load check refuses it otherwise) and carry the permission its old reader had (none for the overdue count of an employee, as before).
53. A `settings.codeMatchers` entry whose entity or property does not exist is not an error at load: the matcher is "not defined" (a number pattern with `{code:key}` is "not set up", an import matches no row). The shipped test `The_shipped_matchers_name_entities_and_properties_of_the_product` guards the shipped ones; a customer's own entry is checked only by its first use. A code list is a table of the product: it is read whole once per scope, so do not point a matcher at a large table.
54. `resolve` with `create` makes the row before the record is written: if the record is then refused, the new lookup row stays unless the action runs in `action.steps` (one transaction). Give a creating entry the `permission` of the entity's own create right when the action's right is lower than it, as `vdr-intake-create` does with `Vendors.Create`.
55. `settings.documentTargets` is keyed by the CLR type name of the document row, not the table: a new document subtype with no entry has no page (the open link answers 404). `paletteActions` appear after the built-in actions, not at a fixed place.

56. `IRecordRows` is trusted: it asks no permission and no row access. Use it only where the old code read the table without them; a reader that must follow the user's access reads a data source (`IDefinedReads`) or a grid. Its `where` names the model's field slugs (`vendor`, `is-active`), not the old column names (`VendorId`); a wrong name throws at the first call, not at load.
57. A row of a table adopted by a model is read as the plain `Document` by EF (its subtype entity is gone): never test `is VDRItem` or ask `Documents` for a vendor document; find it by `DocumentKind` (`kind:Vendor` in `documentTargets`) or read the model.
58. `counts[].model` counts the rows of a model without the model's row access: bind the source with its own permission, as an entity count did with its read grant. A `where` of a model count names slugs, an entity count names properties; one count is one or the other.
59. `IRecordRows.UpdateAsync` runs the model's write steps: a status field that a workflow drives is refused (as for a form); change such a field through the flow, not through the rows.

60. A model key is also a permission resource name (`m.x`), and the surface test `Every_role_and_permission_name_has_one_spelling` compares resource names with the `module.action` of the permission matrix without case: a model `vdr.hold` met the matrix row `VDR` + action `Hold` ("VDR.Hold / vdr.hold"). Name a model so that no `module.slug` equals a module and one of its actions (`vdr.hold-cycle`).
61. A shipped test that reads the access of an action's `recordType` finds a model by its key, but a staged import row action names the generic record type by its short slug (`staged-import-row`, shipped as a record type, not a model). Look the name up as a model first, then as a record type; never skip a name the lookup does not know.
62. A style rule for a component of one module (a help step list, a tree edge label) belongs to that module's own definition or to the component, not to `site.css`: a class with no emitter is dead. The drawer's article body is the only context rule left in `site.css` (`.pems-context-article-body`).


63. Code outside the engines must not carry a module key (a record type, a data source or an action) as a literal: name a role and let the module ship it in `settings.roles` (guideline 15, wave 2 final). A literal key in a service is a module-specific line the lock counts, and it breaks when the module is switched off.

64. A grid row action `values` can template the row (`{raw.field}`), so a button can pass the texts of the row to an existing operation: an action that only formats a text from a row needs no function of its own.

65. A model that adopts a table without an entity (`adopt.table`) has no class that gives the not-null columns their initial value, so a create action must state every not-null column of the table in `defaults` (found on a running main: the vendor document intake was refused with a null `SequenceNo` and `IsMultiDiscipline`). Run each create action once on a running main after an adoption. A permission named by an action input (`resolve ... create.permission`) is asked of the permission service directly: the bound permissions of a record type hold only those of its own rules and gates, so checking the set refused every user (found on a running main). Several builders sharing one database each publish their own file of a definition at start: the last one to start wins, so re-start your main just before you test a changed definition.
