# 04 - Platform direction (what we are building toward)

Read this before you touch definitions, licensing, deployment, demo or versions. Sources: `plan/sheets` (Overview, Roadmap, Instructions, Lessons) and the decisions of the owner.

## 1. Product

PEMS is an engineering and maintenance platform for oil, gas and petrochemical projects: documents, maintenance, permit to work, stock and procurement, production, reliability, workflows, local AI. Persian and right-to-left first, Jalali dates.

**The goal** (2026-11-19): a form, page, menu, action, source, right or workflow is added, changed or removed **in the database only**, by its editor, with no code, no build and no deploy; and the product is ready to be sold.

## 2. Decisions to build on (change only with the owner)

The reasons stand in the ADR log: [plan/adr](../../plan/adr/README.md).

| Topic | Decision |
|---|---|
| Name | PEMS (closed) |
| Storage | real tables for what users build; a JSON column only for extra fields on an entity of the platform (ADR-0001) |
| UI | Razor with the component library `PEMS.UI`: Razor components drawn on the server, with tag helpers (ADR-0007); designers are embedded script components |
| Database | code-first; the program installs and updates itself; Admin > Database Update; `/health/database` for pipelines |
| Settings | one env file for each environment, secrets apart ([chapter 01](01-engineering-standards.md) section 4) |
| Settings, definitions, registry (2026-11-06) | Three boxes. **Settings:** env files. **Definitions:** versioned records in the database. **Registry:** the words the code owns (field types, validators, actions, permissions, components). Code says *how*, data says *what* |
| Licensing | on the premises, bound to machine and install time; request file, then a signed licence; lifetime or a term; perpetual licence with yearly maintenance; **no user limit**; virtual machines and Docker allowed; never phones home; free pages only from one list |
| Editions and versions | the core has its own version, every module its own ([chapter 17](17-versions-and-releases.md)), tracked for each customer; limits come from the Supportability Matrix. Open: the matrix of editions, the "times" licence |
| Customers | no fork for a customer; only tagged releases; a registry of customers and an archive of releases |
| Workflow engine | one engine (`ModelFlows`); a workflow stands in its model and is changed in the designer with draft, check and publish. No engine or component names a workflow |
| Work in the UI | licensing, install, update and version reports can be completed on the screen; a command line is an extra [R20] |
| Hosting | the website and the demo are separate deployables (the demo is the branch `demo` of this repository), deployed by GitHub Actions, by hand when that fails [R18] |
| Language | the product Persian and English; plan, code and ADRs English. The plan names no other product in its prose |

## 3. Supportability Matrix [R21]

[supportability-matrix.md](../../plan/sheets/supportability-matrix.md) lists what is supported: capability or limit, component, value, version, the row that proves it. **Every finished task adds or changes its rows** and says so in its report. Limits of the builder are read from it, never invented in code.

## 4. Claims

Sales texts, website and demo claim only what is Done and has acceptance tests [R13]. The team makes the demo content; a push to `demo` publishes it.

## 5. Licensing in the code

- **One engine:** `PEMS.Licensing` (`LicenseManager`), wired in `PEMS.Web/Licensing`, customer page `Admin/License`, vendor tool `tools/PemsVendorTool` (never referenced by `PEMS.Web`; a test keeps it so). Design: [LICENSING_TECHNICAL_DESIGN.md](../design/LICENSING_TECHNICAL_DESIGN.md).
- **`Licensing__Enforce=false` in every `env/*.env` until the owner turns an environment on.** False means nothing is checked, blocked or written. No second switch, developer shortcut or bypass; to try it, set the variable on your own machine.
- Free pages: only `PEMS.Web/Licensing/LicenceFreeSurfaces.cs`; a new one needs the owner.
- No check outside `LicenseManager`. The formats of licence, request and seal change only with a new version number and test vectors.
- The signing key and the reset key are never in the repository or on CI; tests make throw-away keys. The product has no signing code.
- A licence text says what is cryptographic and what is only a fingerprint.

## 6. Where the roadmap lives

`plan/rows/NNNN.md` (the backlog, one file for each row) and `plan/sheets/*.md` (roadmap, test plan, licensing design, capabilities, lessons, matrix, sprints). Counts: `python tools/plan-sync/plan_sync.py summary`.

## 7. Definition-only model

The pattern (use, extend, create; no module code; four kinds) stands in [chapter 10](10-module-development-pattern.md) sections 0 and 0.2a and [chapter 14](14-four-kinds-structure.md); the inputs of the engines in [chapter 15](15-engine-inputs-wave2.md). Here stand the rules of the platform around it.

**Address and surface**
- One host for each kind of address (`/p` page, `/f` form, `/a` action, `/d` data, `/x` file) and the address of a model, `/module/model`. Modules differ only by their inputs.
- No new route, redirect or old address (2026-12-28).
- **The ratchet only goes down.** `DefinitionRatchetTests` counts every view and controller action against `plan/sheets/definition-ratchet.json`; raising it needs the owner. After a deletion record it once with `PEMS_WRITE_RATCHET=1` (and `PEMS_WRITE_CLASSIFICATION=1` for a controller).

**What a customer changes**
- **Nothing is locked but the basics an engine declares** (2026-12-26, 2026-12-27): key, record number, table, system columns. The editor shows them read-only with the reason. Every other edit is seen in the running program after publish and refresh.
- **An update merges part by part:** it brings each part the customer did not change and keeps each part they changed (`DefinitionMembers.Upgrade`). What does not fit is told in the start log. The shipped version stays beside it, with the difference and a reset.
- **Rows of value lists:** a missing row is added; a row nobody edited is updated; an edited row and the customer's own rows are never written, the difference is reported; a row that is no longer shipped is retired, never deleted. The owner of a row only says who retires it.
- A menu item the customer changed is never touched. Running approvals of an old installation move once at the install; the old tables are only read.

**Rights**
- The permission in the definition is the floor. A grant to a role opens it for that role; a deny of any role of the user always wins. Inside an action, permission, separation of duties and row access still apply.
- When rights are carried over, an old deny still counts and an old allow does not (2026-12-27).
- User, roles and language of a read come from the request, never from a value typed on the page. Every read (list, total, choices) uses the rights of the user, a limit and paging.

**Writing and reading**
- Several writes are **one action in one transaction** (`action.steps`): the first refusal rolls all back, a later step may read what an earlier one returned, and a step joins the open transaction.
- A security key is asked once, by the host, before the action (`stepUp`); a refusal goes into the audit log.
- After an action the user goes back only to an address of this site; a link in a row is a path of this site. A form that loads a missing row answers 404.
- One shape for a field error everywhere, `ApiFieldError` (`ErrorShapeTests`). Lengths and ranges are checked by the one validator.
- A filter bar is a GET form: its values are the address of the page. A dependent select reloads its choices, and the server checks the answer against the full list.
- **Files** come in only through the upload step with its profile and go out only through export or download: a cell that would run as a formula is written as text, and a stored file is reached only inside its folder and with the right of the action.
- **One PDF renderer** (`PdfLayoutRenderer`, 2026-11-27): a print layout is data; PDF code by hand only in the engine.

**Measure before you cache**
- Every request logs its stages, counts and trace id; a stage over its budget (`Definitions__Budgets__*Ms`) warns.
- A cache needs its numbers first. Its key holds the permission set, culture and scope; a result that depends on rows is never cached; a test shows that two permission sets never share an entry. A broken new version keeps the last good one.

**Converting and planning**
- **A conversion keeps the behaviour** (2026-11-27): filters (also in the address), searches, counters, links, messages and rights. The engine is extended first; no weaker control with a note. A difference goes the way of [chapter 07](07-qa-check-in-the-ui.md) section 1c.
- Take the inventory by script before you plan a large change (`tools/definition-audit/audit.py`); a list from memory misses work.
- An issue is finished completely, or split before it starts.
- **Every pull request declares what a customer's update needs** (`migration:`, `feed:`, `definitions:`, or none).

**A new part of a kind**
- There are four kinds and no fifth (2026-12-28). First ask whether a section that exists can say it.
- Then: its section in `DefinitionSections.Contained` and `definition-catalog.json`; a class for `IDefinitionPart` with checks that name pointer and code; its registration in `AddPemsDefinitionParts` and `ShippedKinds`; a valid sample and the refusals in the tests.
- It describes its properties (`IDefinitionPartSchema`), so that the editor shows them.

### Who may change a definition

Enforced by the permission matrix (module `Definitions`); `DefinitionPolicyTableTests` has one test for each cell and fails for an operation that is not in the table.

| Right | Opens |
|---|---|
| `Definitions.View` | the workbench, the designers and the reports, to read |
| `Definitions.Create` | make a definition, import |
| `Definitions.Edit` | change a draft: designers, save, validate, discard |
| `Definitions.Approve` | publish, roll back, reset to the shipped version; in the REST API and on the screen alike |

- Every change is audited with who, what and when; retired versions are kept for ever.
- **A protected definition** (`Definitions__ProtectedDefinitions`, empty by default) is published only by another person than the author of its draft.
- **One editor service** (`IDefinitionDesigner`), one workspace (a module and its models, `module/core/core.json`). A new function of the editor goes into it, never onto a page of its own (2026-12-29). Everything typed is checked at validate and publish.

### Before a publish

- References and lost fields are checked before a publish and a rollback (`IDefinitionImpact`, `DefinitionPublishGuard`): **blocked** (a target is missing, a field with values would go), **warning** (needs an acknowledgement) or **allowed**.
- A smoke check runs after the publish; when it fails, the previous version is published again, once, and the answer says so.

### The migration package

One signed zip installs, updates or feeds a customer (`MigrationPackage`, `FeedPlanner`). Versions, the signed list, the one update file, its states and the way back: [ADR-0018](../../plan/adr/0018-versions-and-one-file-update.md).

- It is the zip of ADR-0018: `pems-list.json` and below `files/` what the list names. It is refused when the signer is unknown, or a file is changed, missing or not listed. An install needs an empty database, an update its from-version.
- Sending it twice changes nothing. A feed is shown as a dry run first and written by the entity write actions.
- Definitions of a package wait as drafts and keep the parts the customer changed; an administrator publishes them. A signed package has a change set alone, so undoing the set takes back the whole package. Send the whole model or module, not a part of it.
- The program holds no signing key: a package from the panel is `*.unsigned.zip`, and the vendor tool signs it on the computer of the owner (page Packages, or `PemsVendorTool sign`). The keys it accepts are compiled in (`PEMS.Licensing/Crypto/trusted-keys.json`). One key of the supplier signs licences, versions, updates and packages; make no second one.
- Only a package of definitions may come without a signature (from one site to another); its checksums are checked all the same.
