# 10. Robust Flexible DEC - the development pattern of PEMS (a module is data)

Status: v2.1 - 2026-12-16 (owner decisions 2026-11-19, 2026-11-28/29, 2026-12-02, 2026-12-03 and 2026-12-16 (section 0.2a); [ADR-0017](../../plan/adr/0017-module-as-data.md), SCRUM-997, SCRUM-1038). **Section 0 is the one pattern every change follows**, a screen, a bug fix, a module, an engine or a component change; sections 1 to 8 apply it to a module. Read it before any task that changes product behaviour.

## 0. Robust Flexible DEC: the one pattern (owner 2026-12-03, SCRUM-1038)

**Robust Flexible DEC is our Developing Pattern** (owner 2026-12-09): the name of the way PEMS is developed. Every task, agent and session follows it; when an engine or a component cannot yet express a need, the need is not left blocked: it climbs the ladder (Extend, then Create) in the engine or the library, and the module stays data.

**In development, the components and engines are meant to change (owner 2026-12-09, SCRUM-1212).** PEMS is in development, so the desired UI/UX **should** be reached by using, extending and modifying the registered components and engines: add a `variant` (and a `size`) for a look, add a controlling input for layout or behaviour, or modify an existing input (its values, its default or its behaviour). A screen is never left short of the desired look or behaviour because a component "does not support it yet", and it never gets a page-local workaround. Modifying an existing input is allowed while PEMS is in development when every consumer found in the definitions and the code (grep) is updated in the same PR and the Typed Baseline side-effect check runs (chapter 2 section 1, rule 6); the manifest, sample, tests and registry row change with it, and the PR line says `ladder = extend (input: <name>, modified)`.

**Robust Flexible DEC** = **D**ata -> **E**ngines -> **C**omponents, made **robust and flexible** by the robust-flexibility ladder **Use -> Extend -> Create**. Until 2026-12-08 it was called **Robust DEC** (owner renamed it); older code comments, CHANGELOG entries, plan rows and the SCRUM-1038 audit snapshot keep that name. It is the one name for what the guidelines wrote under four names; those names stay as the names of its parts (0.4).

### 0.1 The flow

```
Database (definitions + records)  ->  Engines (page, form, data, action, workflow, file/PDF, access)  ->  Registered components (PEMS.UI)  ->  the screen
```

### 0.2 The seven rules

1. **The database holds everything**: models, modules, workflows and screens with every part they are made of (section 0.2a), and the records. JSON files are only the **install package**: `SystemDefinitionSeeder` writes `PEMS.Persistence/Definitions/System/{kind}/{appKey}/{key}.json` into the definition tables at every start, the migrator package does the same for a customer (section 5).
2. **The engines read only the database and know no module.** No module key, screen key, route or entity name in engine code; a module differs from another only by its definitions. There is no slug exception (section 0.2a rule 4).
3. **The engines build the page, form, dashboard or flow by choosing a registered component** from the library and passing it the inputs the definition gives.
4. **Nothing is hard-coded.** A list, menu item, label, threshold, role, status, workflow stage or layout that a user or a customer could want different is data. A change is a change of data, not of code.
5. **The ladder, in this order, for every need** (robust flexibility):
   - a. **Use** an existing engine capability or registered component as it is (inventory first: absence is proved, not assumed);
   - b. **Extend** the closest one with a named, optional, backwards-compatible input: a `variant` or `size` for a look (Typed Baseline, chapter 2 section 1), a controlling input named for what it controls (`columns`, `orientation`, `facets`, ...) for layout or behaviour; the default stays what every existing caller gets (in development an existing input may also be modified, with every consumer updated in the same PR; see the paragraph at the top of this section); then select it in the definition;
   - c. **Create** a new registered generic engine capability or component only as the last option, after recording in Jira which candidates were considered and why extending them would distort them.
6. **Code grows only in the engines and the component library**, generically, with tests, registry row and documentation (`engine-change: SCRUM-n` in the PR). A module, a screen or a customer never gets its own code.
7. **Every text is in fa and en**: definition texts `{ "fa", "en" }`, record texts `x`/`xFa`, engine messages `TranslatableText` (section 7a). A text with one language stops the start and fails the module guard.

### 0.2a Model first, and nothing outside the engines (owner 2026-12-16, SCRUM-1250)

**Why this section exists.** On 2026-12-16 the code was measured. Controllers and views had fallen by 96% since 5 November, but module logic (services, module functions, their interfaces and DTOs) had grown from 76,895 to 97,226 lines. Each round had converted one layer for all modules, the last waves had moved module code into `PEMS.Web/Functions` without turning it into definitions, and none of the 22 older modules was finished. Sections 0.2 and 3 already forbade module code, but section 4a, chapter 2 and chapter 4 still offered a home for it. These rules close that gap. Where another chapter says something else, this section wins.

1. **The architecture is based on the model and its workflow.** Every part that can be inside the model definition is inside it.

   | Definition | What belongs in it |
   |---|---|
   | **model** | storage, fields, choices, rules, access and row access, forms, lists, detail page, actions, numbering, reminders, search, print layout, import, measures over this model, texts |
   | **flow** (workflow) | the life cycle of the model: statuses, transitions, conditions, approvers, timers, effects |
   | **screen** | only a page that joins several models or none (home, dashboards). It refers to parts of the models and never repeats them |
   | **module** | only what belongs to no single model: menu group, roles and grants, starting rows, module settings |

   **There is no fifth kind (owner 2026-12-28, SCRUM-1496).** Only these four are registered, stored, versioned, published and shown, in the order model, module, workflow, screen. A page, a form, a source, an action, a menu entry, a permission set, a starting row, a component made of parts and a layout are **parts**: each stands in a section of one of the four, is read from there by its own key, and has no row and no version of its own.

   **The home of a part** is the first that fits: (a) what one page or form uses stands in that page or form (`rows`, `reads`, `save`, `actions` of its entry); (b) what several use and reads or writes one model stands in that model; (c) what several use and reads several models stands in the one that uses it, else in the module; (d) who decides, what follows and when stands in the flow; (e) a screen is one page over several models, or a page of the program that shows no model, with what only that page uses. A part does not go to another module than its users'.

   **Nothing is said twice.** The module of a thing is the first word of its key; `contents` of a module names only what has another first word. A flow names its model, the model does not name the flow. The address of a page is its key (`/p/{page}`, `/f/{form}`, `/{module}/{model}`); there is no route table and no redirect. Starting rows stand in the module, which writes them in their order.

   **An old name or shape has one reader: the conversion at the start** (`PEMS.Persistence/Definitions/Conversion`), which runs once per database, keeps a copy of all it changes (`[dbo].[ConversionUndo]`) and is taken back with `tools/definitions/conversion-undo.sql`. When a word of the definitions changes, or a component, operation or input goes, change the files, add a block to `moved-words.json` (what an object says, the old word, the new one, or what it takes from the product; `MovedWord` explains the lines) and take the old one out of every engine in the same pull request. When a key moves or gets another name, add a block to `moved-keys.json`; nothing else is written for it.

   Checked by `python tools/unify/convert.py --check` (kinds, sections, everything held once, nothing said twice) and `python tools/unify/homes.py --check` (every source and action at its home; `--move` puts them there and proves that the engines are given the same).

2. **Only engines, components and controllers stay in code**, with what they need. They take the definition as their input, nothing more. No module code lives outside them: `PEMS.Web/Functions` was emptied and deleted.
3. **Calculations, file parsers, stock posting and calls to outside services are parts of an engine**, which a definition names. Their limits, weights and thresholds are data.
4. **A special behaviour is kept, inside the engine.** It is not dropped and not simplified during the conversion; making it standard is a later step. When several definitions need it, it is a generic engine input. When only one needs it, it is still a generic input that only that definition sets. **Owner rule 2026-12-20: nothing in an engine or component is module- or model-specific.** No slug or key condition on a module or model (the earlier small slug-condition allowance is withdrawn), no module table or column name, no module-named handler, provider or gate, no per-model branch. Names, flags, column lists and SQL fragments come from the definition as inputs; the engine reads them generically. Existing slug conditions and module literals are listed in the engine-specifics list of SCRUM-1250 and are turned into inputs.
5. **An accepted page may keep its definition in code** (JSON in `PEMS.Web/AcceptedPages/`, section 0.2b), but it uses our generic engines and components ([accepted views](../design/ACCEPTED_HAND_WRITTEN_VIEWS.md)).
6. **Work goes module by module, and a module is finished before the next one starts.** It is finished when its tables are models, its life cycles are flows, its menu, roles, lists of values and texts are definitions, and its module functions, services, interfaces, seeders and entity classes are deleted.
7. **Moving code is not progress.** Report only finished modules and the lines of module code left, never waves, pull requests or files.

### 0.2b The rule for main: every code line is generic, nothing goes backward (owner 2026-12-24, SCRUM-1369)

**In `main` no code line is specific. What is specific to a module, a model, a page or a customer stands in a definition.**

1. **Generic code** is an engine, a component, a controller or a platform part that takes definitions or inputs and could serve another module as it is. Everything else is a definition of the four kinds.
2. **Accepted pages** (sign-in, recovery, break-glass, one-time secret: [the list](../design/ACCEPTED_HAND_WRITTEN_VIEWS.md)) have one exception only: their **definition** may come from code, for now, as JSON in `PEMS.Web/AcceptedPages/`, not from the database. The engines and components they use are generic and reusable like all others; none is named for such a page or made for it alone. The hand-written views that are left only shrink (SCRUM-1370).
3. **The direction decides, not the amount of old code.** Every pull request to `main`, a refactor or not, leaves each module it touches equal or better. Old code that is there does not stop a merge; work that starts from old code and leaves it better is merged.
4. **Nothing goes backward.** The module code of a module, the calls from definitions to module C#, the module names in engines and the hand-written lines of accepted pages never go up. One module that gets smaller does not pay for another that grows.
5. **No new bad pattern, from the first commit of a job.** Decide the pattern before the first edit (`plan_check.py`), and check the direction after the first finished unit (`module_code.py --explain`), not at the end. A job whose direction is wrong changes its way then; it does not go on and hope for the merge.
6. **Working branches are free.** Any state may be committed and pushed to a working branch, and a pull request into a working branch runs no lock. The rule binds what enters `main`.

The lock (section 4a) checks points 2 to 4 for `main`.

### 0.2c Every edit improves the file; an audit is stored once (owner 2026-12-24, SCRUM-1371)

**No non-generic, non-reusable line except in definitions; definitions come from the database, except those of the accepted pages, which come from their own folder (`PEMS.Web/AcceptedPages/`).** This holds for every job, every goal and every agent:

1. **A refactor job reaches its goal completely.** Its module or part ends with no module C#, no module name and no call to module C#. A rest is not left "for later"; what cannot be done is an issue with its reason.
2. **Every other job improves what it edits.** A feature, a bug fix or a text change also leaves each file it edits better in the direction of the pattern, in the size that fits the job: a list moved to the definition, a name replaced by an input, a dead branch removed. It does not rewrite the file. A file that is **ok** needs no improvement and only stays ok.
   **A task is never only its task (owner 2026-12-25): after it the whole system is better in every file it touched** - engine, component, definition, test, guide and the structure around them:
   - *The measure (owner 2026-12-25)* is not only "no module C#": the **whole** code is basic components and engines that get a definition and do their work, reusable and as generic as possible. Every definition comes from the database. Only the accepted pages hold theirs in code, and they hand it to the same engines.
   - *Engine and component:* the part can be used by the next module unchanged, says the thing once, and has less code or fewer special cases than before.
   - *Definition:* it no longer repeats what the model, the engine's default or another definition already says; unused entries are gone; each entry stands in its right section and kind. The script finds only calls to module C# in a definition, so read the part you edit.
   - *Structure:* a file, folder or part at the wrong place moves to its right one, and two parts that do the same become one.
   Behaviour, rights and screens stay as they are; what is too large for the job becomes a Jira issue, not a half change. An input nobody uses is no improvement.
3. **Problems are read before the edit and compared after it.** Before: `python tools/module-guard/file_audit.py <files>` (the stored result, at once). After: `python tools/module-guard/file_audit.py --changed` (each edited file: better, same, worse). The two results stand in the Jira comment of the job, with one line **"Better after this job:"** for engines, components, definitions and structure, each with what became better or "nothing touched".
4. **No file is audited twice.** The results are stored per file in `docs/audits/files/`:

   | State | Meaning | What to do at an edit |
   |---|---|---|
   | `ok` | read and found generic and reusable | nothing; after a change read only the change (the tool names the diff) |
   | `clean` | the script finds nothing, nobody has read it | read it once, then mark it: `--ok <file> --key SCRUM-n`, or write what is wrong: `--problem <file> "what" --key SCRUM-n` |
   | `fix` | it has a problem (numbers of the script, or a reader's note) | improve it in this job |

   Read for what a script does not see: a list, label, limit, role or column of one module written in the code, a branch for one case, a component made for one page. Do not audit files the job does not edit.
5. **The guard protects ok files.** `file_audit.py --check` runs for every pull request to `main`: an ok file that gets a problem is red, and so is an ok mark on a file with one. An edited file that did not get better is a note; the pull request says why. A merge conflict in the lists is solved by `file_audit.py --update`; the merge train runs it once before it merges.

### 0.2d Less code, efficient, as simple as possible (owner 2026-12-24, SCRUM-1378)

**The best line is the one we do not need.** This holds for engines, components, definitions, tests and tools, in every job:

1. **Before writing:** can an existing input, engine or component do it, or can the need be dropped? Use, then extend, then create (section 0.3). A new engine that only passes values on is not made.
2. **One place per idea.** The same steps twice become one function; the same settings twice in definitions become one shared part or the default. A default is not written down again.
3. **Short and flat.** A method does one thing and reads from top to bottom: at most 60 code lines and 5 blocks deep. A file has at most 400 code lines and is split by what it does, not by size. Return early instead of nesting.
4. **No code for "maybe later".** No unused input, option, parameter, layer or interface with one implementation and no test need. What a change makes unused goes in the same change.
5. **Efficient.** One query for all rows, never one per row; the database filters, sorts and pages; only the needed columns are read; what does not change in a request is read once. A loop over batches is right.
6. **Simple is not short at any price.** Clear names and one statement per line; packing code onto long lines makes it worse. Checks, rights, row rules, transactions and texts in both languages are never cut to save lines.
7. **The check:** `python tools/module-guard/simple.py --check --base origin/main --head HEAD` before the push. Red: a **new file** that is over a limit or repeats a block, and a change that leaves the edited code **less simple in sum**. An engine may take a line more when the same change removes more elsewhere. A single file that got worse, a database call in a loop and a packed line are notes: read them. `simple.py <file>` names the method and the line.

### 0.2e Conditions are flags of a definition, never its name; causes are fixed, not patched (owner 2026-12-24, SCRUM-1382)

**An engine asks what a definition has, not which definition it is.** This holds for engines, components, controllers, seeders and the menu:

1. **No name in a condition.** Not the key, slug, module, table or entity name of a definition, and no list of such names in C#. Wrong: `if (model.Key == "documents.item")`. Right: `if (model.Index is not null)`, or a gate, a `where` or a flag that the definition carries.
2. **A need of one definition becomes a general input.** The input is named after its effect (`keepsHistory`, `ownRowsOf`), not after the module that asked first. Its default is today's behaviour of all others; it is checked when definitions are loaded, and it stands in the input catalogue (chapter 15).
3. **Reuse before a new flag.** First an existing input, then an existing kind of condition (`where`, `gate`, `when`, `permission`), then a new input. The test question: could a second definition use it tomorrow without a change in the engine? A flag that means "this is a letter" is a name in disguise.
4. **A name as the last way out** needs its reason and its issue beside it, and is counted (`module_code.py`).
5. **Causes, not patches.** A fault or limitation is solved in the part that causes it, for all definitions. A patch is: an exception for one definition, a second path beside the first, a raised number instead of removing the limit, a text that explains the fault.
6. **A limitation is work, not a note.** What users had before and lose by a conversion is fixed in the same job. A row "Limitation" in the list of differences needs the reason why no general solution exists, or it says which access gap it closes.

**The names that are left in C# (SCRUM-766).** A name that is not in this list has no reason to be there:

| Name | Where | Reason |
|---|---|---|
| Employee, Department, Position, Project, Discipline and the user | actors, access scopes, reminders, number tokens (`{user.*}`, project, discipline), org chart | the organization the platform itself stands on: every module refers to it |
| The role names the platform itself asks for and the permission names of its admin pages | `SystemRoles`, `[PemsOperation]` of the admin pages (the base roles are the permission set `platform-roles`, SCRUM-1151) | the platform's own pages; they serve no module |
| Permissions a system administrator never has by role alone | `AccessControlService.RequiresExplicitGrant` | a safety rule that nobody may change in a page |
| Discipline | `DisciplinesApiController`, `DisciplineMasterService` | the published address `/api/v1/disciplines` and the example of [chapter 8](08-rest-api-standard.md); moving callers to `/api/{module}/{model}` is the owner's decision |

### 0.3 Where a need goes

| The need | The layer | How |
|---|---|---|
| A form, list, detail page, print layout or report of one model | data | a section of that **model** definition (chapter 14 section 2), over existing components |
| A dashboard or a page that joins several models, a menu entry | data | a **screen** definition; the menu is a section of the **module** definition |
| A new read or write | data | `data-source` (`record`, `record-options`, `record-aggregate`, `entity`, ...) and `action` (`record.*`, `action.steps`, `workflow.*`, `file.*`) definitions |
| A table of records, a value list, demo rows | data | `model`, its `seed` (section 2) |
| A process, an approval, a state | data | the **flow** (workflow) definition of the model |
| Who sees or does what | data | `permission-set`, `DefinitionGrants`, `rowAccess` of the model, menu `rule` |
| A rule over values, thresholds, counts | data | `rules` of the model; thresholds in a settings model the customer edits |
| A screen that must look different | component, Extend | `variant` / `size` on the instance (Typed Baseline); a new general-named variant if none fits |
| A component lacks a layout or behaviour | component, Extend or Create | a named input with a baseline default; a new registered component last |
| An engine cannot express the need | engine, Extend or Create | a generic input, kind, provider or handler, asked as a generic Jira issue (section 4) |
| A text | data | in the definition, fa and en |
| An installation setting (connection, limits, keys) | setting | `env/*.env`, secrets in `*.secrets.env`; never a product rule |

### 0.4 The parts and where they are written

| Part (earlier name) | Written in | What it covers |
|---|---|---|
| Data: the **definition-only model** (2026-11-19) | chapter 4 section 7 | hosts, kinds, ownership of fields, publish, packages, the definition catalogue |
| The ladder: **robust flexibility** (2026-11-28/29) | this section 0.2 rule 5; for UI chapter 2 section 1; for a bug chapter 0 section 3a step 2a | use, extend, create; no fallback |
| The Extend step for a look: **Typed Baseline** (2026-12-02/03) | chapter 2 section 1 | `variant` and `size` on every component, the default is the baseline |
| Data for a module: **a module is data** (ADR-0017) | sections 1 to 8 below, the how-to | record types, lists, workflows, permissions, help, switch |
| Restoring the baseline: **rebaselining** | chapter 7 section 6a, skill `pems-rebaselining` | Robust Flexible DEC applied to bring back every baseline capability |

### 0.4a Component and rendered component: name + settings + inputs (owner 2026-12-09, SCRUM-1215)

- **A component** is a piece of code in `PEMS.UI`, registered under its name (its registry key: `button`, `data-grid`, `field`, ...). It declares two lists in its manifest: the **settings** it accepts and the **inputs** it accepts.
- **A rendered component** is one use of a component on a screen: **name + settings + inputs**. A definition never holds a component, only rendered components that name one. With the name, the settings and the inputs, the engine renders every HTML tag a screen needs; nothing else (no screen key, route or page-local markup) takes part.
- **Settings** say how the rendered component looks and behaves. They have fixed values and are the same for every record shown that way; they never hold text, so they never need fa+en. Every component has the three shared settings **`variant`** (default `default`), **`size`** (`sm`, `md`, `lg`) and **`css`** (extra classes after the component's own); its other settings are layout and behaviour switches named for what they control (`orientation`, `columns` as a count, `density`, `collapsed`, `searchable`, ...).
- **Inputs** are what the rendered component shows. They change from one use or record to the next: texts (fa+en), values, items, links, a grid's list of columns, data bindings, and the state that comes from data or permissions (`disabled`, `readOnly`, `required`, `error`). A component that holds other components takes them as an input: a list of rendered components.
- **The test:** two rendered components that should look the same but show different things differ only in inputs; the same content shown differently differs only in settings.
- **A definition writes them apart:** `{ "component": "button", "settings": { "variant": "outline", "size": "sm" }, "inputs": { "title": { "fa": "...", "en": "Save" } } }`. The manifest validates each list on its own. The MVC tag-helper facades keep their attributes and sort them into settings and inputs themselves.
- **Field inputs share one contract.** Every form-field component takes the same shared field state (name, label, placeholder, help, value, error, disabled, read-only, required) as one object from the engine (`FieldDescriptor`) and reports a change the same way (the new value, never a raw event). The engine computes that state once, including permission and status checks; a component never computes permissions and never repeats the shared state as its own inputs.
- **No escape hatches.** No per-instance inline style input (the look comes only from settings); a field kind names the type of a value (`text`, `date`, `select`, ...), never a screen, a designer panel or an administration tool, which are components of their own.

### 0.5 Never (there is no fallback)

A controller, Razor view, script, style or handler written for one screen; `if (key == "...")` or a route, controller or screen check inside an engine or component (except a special behaviour by definition slug, section 0.2a rule 4); a definition workaround for a missing engine feature; a copy or fork of a near-fit component; a module entity, DbSet, migration, seeder, service or provider; a list, menu item, label, threshold or role written in code; a text in one language. Each of these is a Bug of the layer that should have carried it (chapter 0 section 3a step 2a).

### 0.6 The development loop (improvement for development)

- **Production, test, demo and customer installations: the database is the only source.** An administrator changes a definition in the workbench, the editor and the designers (draft, impact, publish, roll back), never in a file.
- **Development only: hot reload from the files.** To edit a definition without a build or a restart, set in your own `env/local.secrets.env` (never committed) `Definitions__Files__Folder=<repo>/PEMS.Persistence/Definitions/System` and `Definitions__Files__Serve=true`. `FileDefinitionStore` watches the folder: save the JSON, reload the browser. A file that becomes invalid keeps its last good version and is listed with its pointer. With it no definition is read from the database.
- **Before the pull request, prove the database path:** remove the overrides and start once with the defaults, so the seeder ships your file into the tables and the start check (envelope, kind validation, fa and en) runs on it.
- **Checks that need no build:** at the start of a module task `python tools/module-guard/plan_check.py <plan>` (the pattern for each need, SCRUM-1250), before pushing `python tools/module-guard/module_code.py --explain`, and `python tools/module-guard/guard.py --base origin/main` (module code, engine-change declaration, envelopes, bilingual texts), `python tools/module-guard/g3_literals.py` (no new Persian-only C# string literal; the per-file baseline only goes down, `--update` after removing some, SCRUM-1099), `python tools/definition-audit/audit.py` (inventory) and `python tools/definition-audit/service_inventory.py --family <name>` (the operations, services and seeders of a legacy family, SCRUM-1097). Inventory for the ladder: the `PEMS.UI` registry (`UiKeys`, `grep -rn "HtmlTargetElement" PEMS.UI/TagHelpers`), the handler and provider keys (`DefinitionKinds`, `DefinitionActions`), `graphify query`.
- **Never** set `Definitions__Files__Serve` in a committed `env/*.env`, a deployment or a customer installation: outside the Development environment the start refuses it (SCRUM-1040).

### 0.7 One line in every pull request

`Robust Flexible DEC: layer = data | component | engine; ladder = use | extend (input: ...) | create (candidates: ...); texts fa+en: yes` - next to the change manifest (`migration:`, `feed:`, `definitions:`, `engine-change:`). The reviewer refuses a PR without it or with a fallback of 0.5.

### 0.8 Measuring it

The state of `main` against Robust Flexible DEC is the audit snapshot [docs/audit-snapshots/SCRUM-1038/robust-dec-audit.md](../audit-snapshots/SCRUM-1038/robust-dec-audit.md): what follows the pattern, what does not yet (with counts) and the backlog that closes each gap. The ratchet (`DefinitionRatchetTests`), the module guard and the bilingual start check only ever lower the numbers; a new snapshot is written when a gap class closes.

## 1. The rule in one paragraph

A new PEMS module is **only definitions**: JSON files `PEMS.Persistence/Definitions/System/{model|module|flow|screen}/core/{key}.json`: `appKey` stays `core` (the page, form, action, data and file hosts resolve `core`) and the **module key** (lowercase letters, digits and `-`, for example `strategy`) is the prefix of every key, so `{module}-` names the module's files, addresses (`/p/{module}-...`) and record types that the system seeder ships into the database tables at every start (and the migrator package ships to a customer). Its records, value lists, sample records, forms, pages, reads, writes, routes, menu, process, permissions and help are all definitions. **Code changes are allowed only in the component library and the engines**, and only when no existing capability can express the need; every such change is generic and serves every module. Edits and creations for a module are limited to the **inputs** of components and engines that come from those definitions.

## 2. What a module is made of

| You need | Write it here | Notes |
|---|---|---|
| A table of records | `model` ([chapter 14](14-four-kinds-structure.md)) | table `[module].[slug]`, additive schema |
| A value list (status, category, type) | `seed` of the module: a list with `recordType` (a model `m.x` keyed by its unique field, `keyField` or `record-key`; rule in [chapter 15](15-engine-inputs-wave2.md), SCRUM-1267) or a platform list | rows with stable `key`; customer rows are never touched |
| Demo rows | `seed` of the module with `sample: true` | synthetic only, applied when `Definitions:Samples:Apply` is on |
| A list, detail, dashboard or text page | `list`, `detail`, `views` of the model; over several models a `screen` | page templates are components (ListPage, DetailPage, DashboardPage, content blocks) |
| A form | `form` of the model it saves | fields, validation, messages, conditions, steps |
| A read (grid, options, aggregate) | `rows` or `reads` of the entry that uses it, `sources` for several (`record`, `record-options`, `record-aggregate`) | rights of the user, paging, search, sort |
| A write | `save` or `actions` of the entry that uses it, `actions` of the model for several (`record.create`, `record.update`, `record.delete`, `record.createFrom`, `action.steps`, `file.upload`, `file.export`, `pdf`) | `unique`, `deny`, `required`, `defaults` rules; one action for several writes; child rows from a template list with `record.createFrom` |
| An address | nothing: the key says it | `/p/{page}`, `/f/{form}`, `/a/{action}`, `/d/{source}`, `/{module}/{model}` |
| A menu entry | `menu` of the model or screen it opens: `{ in, order }` | visibility by the permission rule language |
| A process (states, approvals) | a `flow` of the model, or beside it (`flow.of`) + steps `workflow.start` / `workflow.transition` / `workflow.cancel` | statuses and transitions with roles, votes, hours and effects |
| Permissions and roles | `access` of the model, `permissions` of the module | `Module.Action` permissions, roles, default grants; `DefinitionGrants` for per-definition access |
| Save rules over thresholds the customer keeps and counts of other records | `rules` of the model (`when`, `message`, `field`, `settings`, `counts`) | checked by the engine on every create and update after the computed fields; thresholds live in a settings model the customer edits |
| Which rows a role may see (confidentiality level, own rows, own unit) | `rowAccess` of the model: `[ { "roles": [...], "where": { field: value, "$user", "$userDepartment" or { "in": [...] } } } ]`, or `{ "default": "none" \| "all", "rules": [ ... ] }` | the engine applies it to every read and every write by id, so no data source or action can bypass it; a role with no rule sees nothing; a row the user may not see is "not found" |
| Rows found by the global search | `search` of the model (`fields`, `label`, `subLabel`, `where`, `url`, `title`) | read live with the read permission, `rowAccess`, active rows and `where`; no index to keep in step |
| Help and reference procedures | `help-article` | neutral text in fa and en, category, related articles, standard reference |
| Reports and KPIs | `data-source` `record-aggregate` + dashboard `page`, `file.export`, `pdf` | no report code |
| Attachments | `file.upload` step writing a `file` field | upload guard and storage provider are the engine's |

The how-to with a worked example: [docs/how-to/build-a-module-as-data.md](../how-to/build-a-module-as-data.md).

## 3. What a module must never contain

A controller, a Razor view or page, a static script or style, a domain entity class or DbSet, an EF migration for a module table, a C# seeder, a module service, handler or provider, a resx key for a definition text, a hard-coded menu item, a key-based branch inside an engine (`if (key == "my-module")`; section 0.2a rule 4 names the one exception), or a copy of a component. The CI guard (section 6) refuses these files.

## 4. When the engines or the library cannot express what you need

1. **Inventory first**: the kinds above, `python tools/definition-audit/audit.py`, the component registry (`PEMS.UI`, `UiKeys`), the handler and provider keys (`DefinitionKinds`, `DefinitionActions`), chapter 4 section 7.
2. Climb the Robust Flexible DEC ladder (section 0.2 rule 5): **use** an existing capability; **extend** the closest one with an optional, backwards-compatible input (a `variant`/`size` for a look); **create** a new generic capability only when nothing fits (chapter 2 section 1, chapter 4 section 7).
3. **Record** the gap as a Jira issue under the engine epic (SCRUM-7), worded generically ("a grid column that shows a progress bar", never "the strategy page needs ..."), listing the consumers. Search first; add yourself as a consumer of an existing issue (rule 28).
4. **Close the gap yourself** (owner decision 2026-12-09, SCRUM-1205): a limitation is not a stopping point and not a reason to leave the module poorer. The module builder climbs the ladder itself: extend the engine or component with a generic, optional, backwards-compatible input (or create the generic capability), in its own engine slice (point 5), then use it in the module the same day. Hand it to the engine owner only when it collides with engine work in flight (an engine lock) or needs a domain decision; then continue with everything that can already be expressed. Never wait idle, never leave a known gap without its Jira issue, and never work around the gap with module code or a module-specific branch in an engine (chapter 0, dependency rule).
5. The engine or library change is its own branch and pull request, declared with `engine-change: SCRUM-n` in the description, with tests (run at the owner's go) and a registry/manifest row where the library requires one.

## 4a. The module code lock (SCRUM-1250)

> **There is no home for module code.** The old one, `PEMS.Web/Functions/<Module>`, was emptied module by module and is deleted (SCRUM-766), with everything that let a definition name module C#: the named functions, queries and downloads, the handler `function.call`, the providers `computed` and `computed-options`, and `kind: call` in a rule. A need of a module is a definition or a general part of an engine. `operation.invoke`, `operation`, `operation-options` and `operation-file` name only the admin pages of the platform (definitions, workflows, users, numbering, storage, navigation, licence, updates).
>
> **Before coding a module task, run `python tools/module-guard/plan_check.py <plan>`** (a plan file listing the pages, forms, lists, actions, rules, calcs, files, imports and notifications the task needs, or a module key such as `moc`). Follow the pattern it names for each need. If it says "needs engine extension", extend that engine with a generic input: allowed, no approval. Never add module C#. Before pushing, `python tools/module-guard/module_code.py --explain` prints the same advice for your working tree (owner 2026-12-17, SCRUM-1250).
>
> **The lock blocks bad manners, never good work (owner 2026-12-17).** GitHub checks it with `python tools/module-guard/module_code.py`, which compares the pull request with its base commit; in CI it runs in its own job before any code of the pull request, as the base commit's copy, reading both trees from git objects. The script decides every file by two tables: `MODULE_PLACES` and `OPEN_PLACES` (`--places` prints them, the module places and the files no row decides, which are open).
> - **Good, never refused, no approval:** any growth of engines and components (the Definitions folders, `PEMS.UI*`, new inputs, handlers, providers, kinds, gates, registrations), the platform folders (Security, Navigation, Infrastructure, AI, Helpers, Configuration, Localization, Diagnostics, Licensing, Shared, Domain, DTOs, Migrations, Persistence/Context), the platform's own admin pages (`PLATFORM_OPERATIONS`: the definition studio, numbering, navigation, users, licence and similar), a new platform file whose name starts with a module key that is an ordinary word (`WORD_KEYS`: WorkCalendarService, AiProviderSettings, survey-renderer.js), vendor libraries and bundles, project references and packages, tests (test-only operations too), docs, tools, a rename of module code, deleting module code and moving module behaviour into definitions.
> - **Refused, with a message that names what was found, why it is bad manners and the pattern to use instead** (`tools/module-guard/patterns.json`, the same table as the plan check): a new file in `PEMS.Web/Functions` or a file with namespace `PEMS.Web.Functions.<M>` outside it; more code in a module place (the module home, the services and contracts of each `[PemsOperation]` model, one place per model, and controllers, views, scripts, seeders, services, helpers and DTOs named for a module or one of its `MODULE_WORDS`, such as Letter for correspondence or TaskManager for tasks); a new `[PemsOperation]` name outside the tests; a new named function, query, import step, row grant, handler, provider, kind or gate that serves one module (`<module>.x`, a part that starts with a module key such as `moc-raise`, or its class in a module place or in a file named for a module); a new such class outside the engine folders (move a generic one into an engine folder: allowed); a definition that calls new module C# (a model and action pair, or a module-named `function`, `check`, `query`, `grant`, import hook, row grant source, `handler`, `provider` or `kind`), and more definition calls of one module's C#, so a definition cannot be re-pointed to another module's code; a new `Compile` item or default-item switch in a project file; a `\u` escape in C# code; any change to `tools/module-guard`, `.github/workflows` or `.github/CODEOWNERS`.
>
> Text in the pull request changes nothing. An exception is only an approving review by a repository admin or by a login in `OWNERS` in the script (`hamidm313`, the owner), on the last commit, with `lock-exception: SCRUM-n` (all passes) or `bug-fix: SCRUM-n` (50 code lines and 600 tokens more in module places in total, never a new name) in the review text; or a never-edited comment of such a user on the pull request, `lock-exception: SCRUM-n @<first 7 characters of the last commit>`, then the job is re-run.
>
> **The lock judges the direction (v7, owner 2026-12-24, section 0.2b).** Green: code that moves inside a module while the module as a whole does not grow; an operation, named piece or call that replaces old ones while the module loses at least as many and gets smaller; an old file under a new name with no new code; a new operation of a platform admin page; a new file in no known folder that names no module. Red: anything new that replaces nothing, a module that grows, a module name in an engine, a new file that names a module, a growing accepted page, an engine or component named for an accepted page. The workflow runs for pull requests to `main`, the merge queue and pushes to `main` only.
>
> **What to do when the lock is red (owner 2026-12-23; replaces the rule of 2026-12-17).** The guidelines are the measure, the lock is the helper. (1) Read the failed `module-code-lock` log. A line that is right is fixed by the pattern it names (`plan_check.py`, the teaching message); module code that a pattern can carry is never merged. (2) A line that is wrong (code that was only moved, renamed or counted again, or a generic engine part) while the change meets the guidelines does not stop the merge: the merging agent checks it by chapter 12 rule 12, and writes the red lines and the check in the pull request and in Jira. Report the wrong line on SCRUM-1344 as well, so the lock is corrected. (3) When module code really grew, or a lock file changed (`tools/module-guard/`, `.github/workflows/`, `.github/CODEOWNERS`), the owner is asked. His yes is a word in the chat, or his own comment as `hamidm313` (a login in `OWNERS` since 2026-12-23). Agents push from the same login, so **an agent never writes that comment**; it asks. Never use another account or token to pass the lock. `main` has no required checks, so a red check does not block a merge on GitHub: this rule does. Lower counts need no step: the next pull request is compared with the new base. Every growth refusal names the `bug-fix` path. A line that is really backward is never merged as "judged by the guidelines".

## 5. How a definition reaches the database

- **Product release**: the file under `PEMS.Persistence/Definitions/System` is copied as `definitions-system`; the install of the version, once per content (chapter 5, "The install"), ships it with the `SystemDefinitionSeeder` (create new, upgrade unchanged, keep customised); the appliers then create tables and columns, permissions, lists and samples, workflows and help (ADR-0017 point 2). A broken file stops the start, so the startup check is the first test.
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

- `python tools/module-guard/guard.py --base origin/main` runs on every pull request (`.github/workflows/module-guard.yml`): it fails on a new module-code file (a file of a module place, section 4a), notes a missing `engine-change: SCRUM-n` when engine or library code is added (a note, never a failure), and checks every definition (envelope, path = `kind/appKey/key.json`, known kind, both `fa` and `en` in every translatable text and the bilingual rule of section 7a, no script, inline style or external address). Run it locally before you push; `--self-test` checks the guard itself.
- `python tools/module-guard/module_code.py --base origin/main` runs there too (SCRUM-1250), in its own job `module-code-lock` that runs no code of the pull request: engines, components and the platform grow freely, but an engine or component C# file names no module (check `engine-names`, owner 2026-12-20: no module slug, module table name or module entity type in a string or identifier; the numbered items of one file only go down; the earlier slug-condition allowance is withdrawn); no new module C# name or call target, and module places only shrink, compared with the base commit; every refusal names the pattern to use instead; exceptions only by an admin's approving review (section 4a). Start a module task with `python tools/module-guard/plan_check.py <plan>`. It also runs in the merge queue and on every push to main, where a broken lock turns main red. The GitHub settings that make it binding are in `tools/module-guard/README.md`.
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
- **Engine messages** (refusals, errors, the words of a view) stand in `PEMS.UI.Abstractions/default-texts.json` under `texts`, by key, in fa and en with the same places; the code names the key (below the web layer `InBoth`, `Say` and `Shipped` of `EngineWords`): `EngineText("record.tooLong", max)`, `EngineJson(...)` for a definition, `EngineBoth(...)` for the message of a check. Never a pair of texts in the code, and never `static readonly`: a changed text is read when it is shown. Reuse a key whose words fit. An administrator changes a text on the page `definition-texts` (the settings `texts` of the module `core`), and it counts when that definition is published; a language left out, an emptied text and an unknown key keep the shipped words. The standard column titles and row action labels are among them as `columns.status`, `rowActions.edit`. `PEMS.Application` cannot read the list yet, so its few messages still carry both languages.
- A text is an object whose keys are language codes and whose values are strings, and it must hold both fa and en. Name maps are never texts even when a key looks like a language code (`"map": { "id": "itemId" }`): the objects under `args`, `optionsArgs`, `options`, `map`, `match`, `values`, `defaults`, `where` and `tones` are skipped by the start check and by `tools/module-guard/guard.py` (SCRUM-1026). Any other name map with two-letter keys needs its property added to both lists.

## 8. Roles

- **Module builder** (developer or agent): writes the module as definitions only, runs the guard, opens the module pull request; when a gap is generic, records it and extends the engine or library itself in a separate engine slice (section 4).
- **Definition engineer / engine owner**: extends engines and the library generically, keeps kinds, schemas, samples and tests, answers engine requests.
- **Product manager**: words module stories as definitions and engine requests as generic capabilities.
- **QA**: checks a module in the browser from its definitions (chapter 7), and that no module code was added.
- **Owner**: approves exceptions (none expected) and architecture changes.
