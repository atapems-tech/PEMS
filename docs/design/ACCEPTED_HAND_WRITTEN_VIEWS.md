# Accepted hand-written views and controllers

Owner decision, 2026-12-09 (SCRUM-1218, SCRUM-1013; answers SCRUM-833). The sprint goal is that forms and pages change by definitions only. The views and controllers below are **accepted as code**. An audit of that goal and a definition-ratchet review **do not count them as gaps**. The final cutover (SCRUM-766) checked the list: there is no other view and no other controller in `PEMS.Web`, except the two of the REST API below.

> **Owner, 2026-12-16:** being accepted means that the **definition** of such a page may stay in code. It does not mean hand-written markup: the page should be built by our engines from our components, with a definition held in code. So it still works when the definition store is broken.

> **Owner, 2026-12-24 (SCRUM-1369):** the components and engines of an accepted page must be generic and reusable, like for every other page. The only thing accepted is that the definition comes from code in some folders, not from the database, for now. (Replaced on 2027-01-01, see below.) SCRUM-1370 converted the sign-in, account, recovery, break-glass and one-time-secret views; only the shell and the engine hosts are still Razor.

## The pages the program shows itself

> **Owner, 2027-01-01 (SCRUM-1562):** nothing goes around the database. These definitions are seeds like all others, and the program reads them from the database at the start.

They stand in the modules `admin` and `workspace`, marked `program: true`: read-only in the editor, without an address of their own. `ProgramPages` holds the installed version in memory, so they open when the definition store breaks later; `CodePages` draws them for a controller that has its own logic.

| Screen | Pages | Controller |
|---|---|---|
| `workspace.account` | `sign-in`, `access-denied`, `change-password`, `forgot-password`, `passkeys` | `AccountController` |
| `admin.account-recovery` | `account-recovery`, `account-recovered`, `recovery-codes`, `new-recovery-codes` | `AccountRecoveryController`, `RecoveryCodesController` |
| `admin.account-reset` | `account-reset`, `account-reset-done` | `BreakGlassController` |
| `admin.values-shown-once` | `values-shown-once` | `FormHostController` |
| `admin.status` | `status-page` | `StatusPage` |
| `admin.start` | `start-page` | `StartGate` |
| `admin.setup` | `setup` | `SetupController` |
| `admin.first-run` | `first-run-licence`, `first-run-finish` | `FirstRunController` |
| `admin.server-settings` | `server-settings` | `ServerSettingsController` |
| `admin.updates` | `updates` | `UpdatesController` |
| `admin.auth-frames` | the frames around them | `_AuthLayout` |

1. The controller names its page by a constant. No address opens one, and a stored definition of the same key is never read in its place.
2. The controller keeps the logic: who may open the page, what a post does, the headers of the answer. The definition holds the look, the texts (fa and en) and the shape checks of the fields.
3. What the controller gives is data: it is shown as typed. A `password` field and a field with `"secret": true` are never filled, whatever is given.
4. A missing look is a general input of a component or an engine ([chapter 15](../guidelines/15-engine-inputs-wave2.md), SCRUM-1370), never one named for a page.

## The rule for every accepted view

1. **Library pieces only.** Every visible piece is a registered PEMS.UI component. The adoption ratchet holds these views at 0.
2. **Data injected in the view.** The data comes from the view's own model and code, not from definitions or a script.
3. **When the look is missing, extend the component.** If a component cannot match the page's look, extend it with a generic input that definitions can also use. The page-specific CSS targets the library classes.
4. **Texts fa+en** come from the resources. There is no inline script, no inline style and no hard-coded text.

## Why they are code

| Group | Views | Controllers (actions) | Why not a definition |
|---|---|---|---|
| Engine hosts | `PageHost/Index` | `PageHostController` (1), `FormHostController` (2), `ActionHostController` (2), `FormOptionsController` (1), `PageOptionsController` (1), `DataHostController` (1), `FileHostController` (1), `FilesController` (3), `DefinitionPreviewHostController` (2), `SearchApiController` (4), `NavigationBadgeController` (1) | They are the engines: they render and serve the definitions. |
| Shell | `Shared/_Layout`, `Shared/_AuthLayout` | `HomeController` (1, forwards to `/p/home`), `CultureController` (1), `ThemeController` (1) | The frame around every page, the language and theme switches, and the error page shown when anything else fails. |
| Configuration | `Views/_ViewImports`, `Views/_ViewStart` | - | Razor configuration files, not pages. |
| REST API | - | `DefinitionsApiController` (20), `DisciplinesApiController` (6) | Published addresses for other systems ([chapter 8](../guidelines/08-rest-api-standard.md)); no page is behind them. |

The controllers of the pages above stay code too: `AccountController` (9), `WebAuthnController` (3), `AccountRecoveryController` (2), `RecoveryCodesController` (2) and `BreakGlassController` (2). Sign-in and the last way back in must not depend on anything an administrator can change. The numbers are those of `plan/sheets/definition-ratchet.json`.

## What still counts as a gap

* A new view or controller action that is not in this list. The definition ratchet reports it.
* Hand-written markup in a listed view. The adoption ratchet reports it.
* Domain logic of a module behind these controllers. None is left; the names that remain in C# stand with their reason in [chapter 10 section 0.2e](../guidelines/10-module-development-pattern.md). The account and security services themselves stay code.
