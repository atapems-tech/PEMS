# 10. Robust Flexible DEC - the development pattern of PEMS

Status: v3.0 - 2026-12-30. **Section 0 is the one pattern every change of product behaviour follows**; sections 1 to 8 apply it to a module. The structure of a definition stands in [chapter 14](14-four-kinds-structure.md), the inputs of the engines in [chapter 15](15-engine-inputs-wave2.md), publish, packages and rights in [chapter 04](04-platform-direction.md) section 7.

## 0. Robust Flexible DEC: the one pattern (owner 2026-12-03, SCRUM-1038)

**D**ata -> **E**ngines -> **C**omponents, by the ladder **use -> extend -> create** (until 2026-12-08 the name was Robust DEC).

### 0.1 The flow

```
Database (definitions + records) -> Engines (page, form, data, action, workflow, file/PDF, access) -> Registered components (PEMS.UI) -> the screen
```

### 0.2 The seven rules

1. **The database holds everything**: all definitions and all records. JSON files are only the install package; an administrator changes the database, never a file. Editable means live: edit, publish, refresh, see it (2026-12-26).
2. **Engines know no module**, screen, route, table or entity name. One module differs from another only by its definitions.
3. **Engines build each page** by choosing a registered component and passing it the inputs of the definition.
4. **What a user or customer could want different is data**: list, menu entry, label, threshold, role, status, layout.
5. **The ladder, in this order, for every need:**
   - a. **Use** an existing engine part or component. Its absence is proved by an inventory (section 4), not assumed.
   - b. **Extend** the closest one with a named, optional input, named for what it controls; its default is today's behaviour. An existing input may change when every user of it (definitions and code) changes in the same pull request, with manifest, sample, tests and registry row (2026-12-09).
   - c. **Create** a new generic part only as the last step; the pull request names the parts considered and why they do not fit.
6. **Code grows only in engines and components**, generic, with tests, registry row and `engine-change: SCRUM-n`. A module, screen or customer never gets its own code. A screen is never left short because a component "does not support it", and never gets a workaround of its own.
7. **Every text is in fa and en** (section 7a).

### 0.2a Model first, and nothing outside the engines (owner 2026-12-16, SCRUM-1250)

1. **What can stand in the model stands there** (order of the kinds: model, module, workflow, screen; 2026-12-28):

   | Kind | What belongs in it |
   |---|---|
   | **model** | storage, fields, choices, rules, access, forms, lists, detail page, actions, numbering, reminders, search, print, import, measures over this model |
   | **module** | only what belongs to no single model: menu groups, roles and grants, starting rows, settings |
   | **workflow** (`flow` in the files) | the life cycle of a model: statuses, transitions, conditions, approvers, timers, effects |
   | **screen** | only a page over several models or none; it refers to parts of models and never repeats them |

2. **There is no fifth kind.** A page, form, source, action, menu entry, permission set, starting row or layout is a **part**: it stands in a section of one of the four, and has no row and no version of its own.
3. **The home of a part is the first that fits:** (a) one page or form uses it: in that entry; (b) several use it and it reads or writes one model: in that model; (c) several use it and it reads several models: in the one that uses it, else in the module; (d) who decides, what follows and when: in the workflow. It never goes to another module than its users'. Check: `homes.py --check`.
4. **Nothing is said twice.** The key says the module; `contents` of a module names only what has another first word; the place of a workflow says its model; the key is the address. No route table, no redirect, no old address.
5. **An old name or shape has one reader, the conversion at the start** (`PEMS.Persistence/Definitions/Conversion`). It runs once per database, keeps a copy (`[dbo].[ConversionUndo]`) and is taken back with `tools/definitions/conversion-undo.sql`.
   - A changed word, or a component, operation or input that goes, gets a block in `moved-words.json`; a moved or renamed key one in `moved-keys.json`. The old one leaves every engine in the same pull request.
   - Before the source of a conversion is deleted, a script proves that every value arrived.
6. **Calculations, file parsers, stock posting and calls to outside services are engine parts** that a definition names. Their limits, weights and thresholds are data.
7. **A special behaviour is kept**, as a generic input that one definition may set.
8. **A module is finished** when its tables are models, its life cycles workflows, its menu, roles, value lists and texts definitions, and its services, functions, interfaces, seeders and entity classes are deleted. Moving code is not progress; report the module code that is left.

### 0.2b The rule for main: every code line is generic, nothing goes backward (owner 2026-12-24, SCRUM-1369)

1. **Generic code** is an engine, component, controller or platform part that takes definitions or inputs and could serve another module as it is. Everything else is a definition.
2. **Accepted pages** ([the list](../design/ACCEPTED_HAND_WRITTEN_VIEWS.md)) may keep only their definition in code, as JSON in `PEMS.Web/AcceptedPages/`. Their engines and components are generic and named for no such page. The hand-written views that are left only shrink.
3. **Each pull request leaves each module it touches equal or better.** Old code that is there does not stop a merge. Module code, calls from definitions to module C#, module names in engines and lines of accepted pages never go up, and one module's gain does not pay for another's growth.
4. **Decide the pattern before the first edit** (`plan_check.py`) and check the direction after the first finished unit (`module_code.py --explain`), not at the end.
5. **Working branches are free**; the rule binds what enters `main`. Section 4a checks points 2 and 3.

### 0.2c Every edit improves the file; an audit is stored once (owner 2026-12-24, SCRUM-1371)

1. **A refactor job reaches its goal completely**: no module C#, no module name, no call to module C#. What cannot be done is an issue with its reason.
2. **Every other job improves each file it edits**, in the size that fits the job; what is too large becomes an issue, not a half change. After a task the whole system is better in every file it touched (2026-12-25):
   - *engine and component:* the next module can use it unchanged; it says the thing once, with less code or fewer special cases;
   - *definition:* it repeats nothing the model, a default or another definition says; unused entries are gone; each entry stands in its right section;
   - *structure:* a part at the wrong place moves; two parts that do the same become one. Compare the defaults of both first, and set the ones that differ.
3. **Look before and after:** `python tools/definitions/score.py` before a large job and after it, `file_audit.py <files>` (in `tools/module-guard`) for single files. The Jira comment has a line "Better after this job:".
4. **No file is audited twice** (`docs/audits/files/`):

   | State | Meaning | At an edit |
   |---|---|---|
   | `ok` | read and found generic | read only the change |
   | `clean` | the script finds nothing, nobody has read it | read it once, then `--ok <file> --key SCRUM-n` or `--problem <file> "what" --key SCRUM-n` |
   | `fix` | it has a problem | improve it in this job |

   Read for what a script does not see: a list, label, limit or role of one module in the code, a branch for one case, a component for one page.
5. `file_audit.py --check` runs for every pull request to `main`: an ok file that gets a problem is red. A merge conflict in the lists is solved by `--update`.

### 0.2d Less code, efficient, as simple as possible (owner 2026-12-24, SCRUM-1378)

**The best line is the one we do not need**, in engines, components, definitions, tests and tools:

1. **Before writing:** can an existing input do it, or can the need be dropped? An engine that only passes values on is not made.
2. **One place per idea.** The same steps twice become one function, the same settings twice one shared part or the default. A default is not written again.
3. **Short and flat.** A method does one thing: at most 60 code lines and 5 blocks deep. A file has at most 400 code lines and is split by what it does. Return early.
4. **No code for "maybe later".** No unused input, option, layer or interface. A new input stands in the catalogue and has a shipped user in the same pull request. What a change makes unused goes in the same change.
5. **Before unused code is deleted or used again**, read its history and its guard tests for the reason. A search by name does not prove that it is dead ([pitfall 117](13-known-pitfalls.md)).
6. **Efficient.** One query for all rows, never one per row; the database filters, sorts and pages; only the needed columns; read once per request what does not change in it.
7. **Simple is not short at any price.** One statement per line, no packed lines. Checks, rights, row rules, transactions and texts are never cut to save lines.
8. **Simple means code and definitions (2026-12-27).** A simplicity job changes no page, text, order or look; compare before and after (`readable.py --compare <revision>`, the surface snapshot).
9. **The check:** `python tools/module-guard/simple.py --check --base origin/main --head HEAD`. Red: a new file over a limit, or a change that leaves the edited code less simple in sum. `--summary` shows the size of the engines: watch it when module code falls.

### 0.2e Conditions are flags of a definition, never its name; causes are fixed, not patched (owner 2026-12-24, SCRUM-1382)

1. **No name in a condition:** no key, slug, module, table or entity name of a definition, and no list of such names in C#. Wrong: `if (model.Key == "shop.order")`. Right: `if (model.Index is not null)`, or a gate, `where` or flag the definition carries.
2. **A need of one definition becomes a general input**, named for its effect (`keepsHistory`, `ownRowsOf`), with today's behaviour as default, checked when definitions load, and written in the catalogue.
3. **Reuse before a new flag:** an existing input, then an existing kind of condition (`where`, `gate`, `when`, `permission`), then a new input. Could a second definition use it tomorrow without a change in the engine? A flag that means "this is a letter" is a name in disguise.
4. **A name is the last way out**, with its reason and issue in the table below, and counted (`module_code.py`, check `engine-names`).
5. **Repair the cause, for all definitions.** A patch is: an exception for one definition, a second path beside the first, a raised number, a text that explains the fault.
6. **What users would lose is repaired in the same job.** A limitation needs the reason why no general way exists.
7. **An engine says when it drops, skips or cannot find something a definition names.** Silent is a fault.

**The names that are left in C# (SCRUM-766).** A name that is not in this list has no reason to be there:

| Name | Where | Reason |
|---|---|---|
| Employee, Department, Position, Project, Discipline and the user | actors, access scopes, reminders, number tokens, org chart | the organization the platform itself stands on |
| The roles and permissions the platform's own admin pages ask for | `SystemRoles`, `[PemsOperation]` of the admin pages | they serve no module |
| Permissions a system administrator never has by role alone | `AccessRule.RequiresExplicitGrant` (four approvals and the emergency override) | a safety rule nobody may change in a page; it holds also for a right without a stored row |
| Discipline | `DisciplinesApiController`, `DisciplineMasterService` | the published address `/api/v1/disciplines`; moving its callers is the owner's decision |

### 0.3 Where a need goes

What the module says is **data** (the table of section 2). The rest:

| The need | Layer | How |
|---|---|---|
| A screen must look different | component, extend | `variant` or `size` on the instance |
| A layout or behaviour is missing | component, extend or create | a named input with today's behaviour as default |
| An engine cannot express it | engine, extend or create | a generic input, kind, provider or handler (section 4) |
| A connection, limit or key of an installation | setting | [chapter 01](01-engineering-standards.md) section 4; never a product rule |

### 0.4 The parts and where they are written

| Part (earlier name) | Written in |
|---|---|
| The **definition-only model**: publish, packages, rights, conversion | [chapter 04](04-platform-direction.md) section 7 |
| The ladder: **robust flexibility** | section 0.2 rule 5; for UI [chapter 02](02-ui-and-components.md) section 1 |
| **Typed Baseline**: `variant` and `size`, the default is the baseline look | [chapter 02](02-ui-and-components.md) section 1 |
| **Rebaselining**: bring back what the baseline could do | the skill `pems-rebaselining` |

### 0.4a Component and rendered component: name + settings + inputs (owner 2026-12-09, SCRUM-1215)

- **A component** is code in `PEMS.UI`, registered under its key; its manifest declares the settings and the inputs it accepts. **A definition holds only uses of it: name + settings + inputs.** No screen key, route or markup takes part.
- **Settings** say how it looks and behaves. They are the same for every record and hold no text. All have `variant` (default `default`), `size` (`sm`, `md`, `lg`) and `css`; the others are named for what they control. A variant is never named for a screen.
- **Inputs** are what it shows: texts, values, items, links, columns, bindings, and the state from data or rights (`disabled`, `readOnly`, `required`, `error`).
- **The test:** the same look with other content differs only in inputs; the same content with another look only in settings. A definition writes them apart: `{ "component": "button", "settings": {...}, "inputs": {...} }`.
- **Form fields share one state** from the engine (`FieldDescriptor`). A component never computes a permission. No inline style; a field kind names the type of a value, never a screen.
- **Components are not edited in the database; their settings on a page are** (2026-12-26).

### 0.5 Never (there is no fallback)

- A controller, view, script, style or handler for one screen; a copy of a near-fit component; a definition workaround for a missing engine part.
- An entity class, `DbSet`, migration, seeder, service, handler or provider of a module; a call from a definition to module C#.
- A key, route or screen check in an engine or component; a list, label, threshold or role in code; a resource key for a text of a definition; a text in one language.
- An ADR gives no way around this. Each of these is a Bug of the layer that should have carried it. Check: section 6.

### 0.6 The development loop

- **Everywhere but in development the database is the only source.** An administrator uses the editor: draft, impact, publish, roll back.
- **Hot reload, development only:** `Definitions__Files__Folder=<repo>/PEMS.Persistence/Definitions/System` and `Definitions__Files__Serve=true` in your own `env/local.secrets.env`. Save the JSON, reload the browser. A broken file keeps its last good version and is named. Outside development the start refuses it (`StartDefinitions.cs`).
- **Before the pull request start once without these two settings**, so that the install path and the start check run on your files.

### 0.7 One line in every pull request

`Robust Flexible DEC: layer = data | component | engine; ladder = use | extend (input: ...) | create (considered: ...); texts fa+en: yes`, next to the change manifest (`migration:`, `feed:`, `definitions:`, `engine-change:`). The reviewer refuses one without it, or with something of section 0.5.

### 0.8 Measuring it

- The counts only go down: `DefinitionRatchetTests`, the module guard, the start check of the texts. Raising one needs the owner.
- A count is 100 only when each finding is closed and a reader who did not do the work confirms it (2026-12-27).

## 1. The rule in one paragraph

A module is **only definitions**: `PEMS.Persistence/Definitions/System/module/core/<module>.json` and one `model/core/<module>.<slug>.json` for each model. A workflow stands in its model, a screen in its module. Code changes only in engines and components, and every such change serves every module.

## 2. What a module is made of

| You need | Write it here | Notes |
|---|---|---|
| A table of records | a `model` | own table `[module].[slug]`, or an old table by `storage.adopt` |
| A value list | a model, its rows in `seed` of the module | rows with a stable key; the customer's rows are never touched |
| Sample rows | `seed` with `sample: true` | invented; applied when `Definitions:Samples:Apply` is on |
| A list, detail page, dashboard of one model | `list`, `detail`, `views` of the model | over several models: a screen |
| A form | `form` of the model it saves | fields, checks, messages, steps |
| A read | `rows` or `reads` of the entry; `sources` of the model for several | rights, paging, search and sort are the engine's |
| A write | `save` or `actions` of the entry; `actions` of the model for several | `action.steps`: several writes in one transaction |
| An address | nothing: the key says it | `/p/{page}`, `/f/{form}`, `/a/{action}`, `/d/{source}`, `/{module}/{model}` |
| A menu entry | `menu` of the model or screen it opens: `{ in, order }` | who sees it is worked out |
| States and approvals | a workflow in `workflows` of the model | roles, votes, hours, effects |
| Permissions and roles | `access` of the model, `permissions` of the module | an installed copy only gets grants added ([pitfall 49](13-known-pitfalls.md)) |
| Which rows a role sees | `rowAccess` in `access`: roles with a `where` | holds for every read and every write by id; a role with no rule sees nothing; a hidden row is "not found" |
| Rows in the global search | `search` of the model | read live, with the read right and `rowAccess` |
| Rules over thresholds and counts | `rules` of the model | asked on every create and update |
| Help | rows of the model `help.article`, brought by `seed` | neutral, fa and en |
| Reports, files | an aggregate source and a `views` entry, `file.export`, `pdf`, `storage.attachments` | no report code |

A worked example: [build a module as data](../how-to/build-a-module-as-data.md).

## 3. What a module must never contain

Section 0.5. The guard and the lock refuse these files (sections 4a and 6).

## 4. When the engines or the library cannot express what you need

1. **Inventory first:** `python tools/definitions/inputs.py`, `python tools/definition-audit/audit.py`, the component registry (`UiKeys`), chapter 15.
2. **Close the gap yourself, in the same job and the same pull request** as the definition that uses it (2026-12-09, 2026-12-23): extend, else create, generic. The pull request names the input. Growing an engine needs no approval.
3. An issue is only for what you cannot close: search first, word it generically ("a grid column that shows a progress bar", never "the page X needs").
4. Give it to another owner only when it collides with engine work in progress or needs a domain decision; go on with the rest. Never wait idle, and never go around the gap with module code.
5. **Old module code:** write down what it does (checks, steps, rights, texts), then the definition. Copying the shape of the code is no conversion ([chapter 12](12-redesign-working-method.md) section 2).

## 4a. The module code lock (SCRUM-1250)

- **The lock blocks bad patterns, never good work.** `tools/module-guard/module_code.py` compares a pull request to `main` with its base. How it decides: [its README](../../tools/module-guard/README.md); `--places` prints the tables.
- **Free, without approval:** growth of engines, components and the platform folders, tests, docs, tools, deletions, module behaviour that moves into definitions, and module code that moves while its module does not grow.
- **Refused:** more module code; a new `[PemsOperation]` name; a handler, provider, query or gate for one module; a module name in an engine or component; a definition that calls more module C#; a `\u` escape; a new `Compile` item; a growing accepted page; any change of `tools/module-guard`, `.github/workflows` or `.github/CODEOWNERS`.
- `operation.invoke`, `operation`, `operation-options` and `operation-file` name only the platform's own admin pages.
- **Before coding:** `python tools/module-guard/plan_check.py <plan or module key>` names the pattern for each need. "Needs engine extension" means: extend it.

**When the lock is red (2026-12-23).** The guidelines are the measure, the lock is the helper:

1. A line that is right is repaired by the pattern it names. Module code a pattern can carry is never merged.
2. A line that is wrong (code only moved, renamed or counted again, or a generic engine part) does not stop the merge. The merging session checks it against the guidelines, writes the lines and the check in the pull request and in Jira, and reports them on SCRUM-1344.
3. When module code really grew, or a guard or lock file changed, the owner is asked. The yes is their word in chat, or their own comment or review.
4. **An agent never writes the exception comment**, and never uses another account or token.
5. `main` has no required checks on GitHub, so this rule holds, not the button.

## 5. How a definition reaches the database

- **Product release:** the install of a version writes the files into the database **once per content**; a start with the same content installs nothing. Then tables, permissions, starting rows and workflows follow. A broken file stops the start.
- **Customer without a new release:** a signed package. **Administrator:** draft, impact, publish, roll back. Both: [chapter 04](04-platform-direction.md) section 7.
- **An update brings each part the customer did not change and keeps each part they changed or removed** ([chapter 14](14-four-kinds-structure.md) section 10).

## 5a. Switching a module off (SCRUM-1023)

- The switch is data of the module: `module.enabled` in its definition; missing means on. `enabledFrom` may name an existing feature switch, for an installation that had it; no new use. `admin` is never switched off.
- Off hides every definition whose key is the module key or starts with it and a dot or a hyphen: pages, forms, actions and sources answer 404; menu, search and rights leave them out. Nothing is deleted. It works within 30 seconds, both ways.
- What a live module names of it is no fault (SCRUM-1469): a source, lookup, count or condition over it has no rows; a part, tab, button and link is not drawn; an optional field with its choices is hidden, a required one says that the module is off. A name that is nowhere stays an error.
- Never switch a module off by deleting or renaming its files. Data that must not survive is removed by a migration, not by the switch.

## 6. Checks before the push (SCRUM-998)

| Check | Finds |
|---|---|
| `python tools/module-guard/guard.py --base origin/main` | envelope, path, kind, both languages, new module files; a missing `engine-change` is a note |
| `python tools/module-guard/module_code.py --explain` | module code, module names in engines, with the pattern to use |
| `python tools/module-guard/g3_literals.py` | a new Persian text in C# |
| `python tools/module-guard/file_audit.py --changed`, `simple.py --check` | sections 0.2c and 0.2d |
| `python tools/unify/convert.py --check` | kinds, sections, nothing held or said twice, menus, size |
| `python tools/unify/homes.py --check` | a source or action outside its home; it may not find more than before |
| `python tools/unify/lost_parts.py --check`, `spare.py --check` | a form field no step reads; a written default |
| `python tools/definitions/faults.py --check` | 30 classes of faults over all definitions, a button where its action refuses, a link its page does not read, a word no field holds; an accepted hit needs a reason in the file |

- `guard.py`, `module_code.py`, `g3_literals.py`, `file_audit.py` and `simple.py` run in CI for pull requests to `main` (`module-guard.yml`). The checks of `tools/unify` run nowhere by themselves: run them.
- A new check goes into a test over all definitions or into `tools/unify`. A changed guard file has its own pull request and needs the owner.
- Builds and tests: [chapter 05](05-environment-and-commands.md), "Tests".

## 7. Data and content rules

- Sample data is invented and marked `sample: true`: never of a customer, partner or person, no logo, no identity of an organization.
- A procedure is neutral and in both languages; a source document is read, never copied with its identity.

## 7a. Bilingual rule (owner 2026-12-03, SCRUM-1003)

- **Every text a module shows or accepts is in Persian and English.** A missing language stops the start, with the place of the text, and `guard.py` refuses it.
- **A text of a definition** is `{ "fa": "...", "en": "..." }`, both filled; the envelope `title` always is one. A status and a transition have a `title` in both.
- **A text of a record** is two fields: `x` (English) and `x-fa` (Persian), joined by `twin`. A Persian reader sees the second when it is filled. A shipped row that fills one fills both.
- **Engine messages** stand once in `PEMS.UI.Abstractions/default-texts.json`, by key; the code names the key (`EngineText`, `EngineJson`, `EngineBoth`; below the web layer `EngineWords`). Never `static readonly`: an administrator can change them on the page `definition-texts`. Reuse a key whose words fit.
- **Name maps are not texts**: objects under `args`, `optionsArgs`, `options`, `map`, `match`, `values`, `defaults`, `where` and `tones` are skipped. Another such map needs its name in the start check and in `guard.py`.
- **A Persian text says Persian words**, except terms without a common translation (2026-12-29); one thing has one word (2026-12-28). `python tools/unify/persian_words.py --check`.

## 8. Roles

- **Module builder** (developer or agent): writes the module as definitions, closes the gaps in engines and library, runs the checks.
- **Definition engineer:** keeps engines, kinds, schemas, samples and their tests generic.
- **Product manager:** words stories as definitions, and needs of an engine as general capabilities.
- **QA:** checks the module in the browser ([chapter 07](07-qa-check-in-the-ui.md)) and that no module code came in.
- **Owner:** decides exceptions, access, guard files and architecture.
