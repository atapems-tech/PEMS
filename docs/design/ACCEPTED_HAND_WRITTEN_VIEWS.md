# Accepted hand-written views and controllers

Owner decision, 2026-12-09 (SCRUM-1218, SCRUM-1013; answers SCRUM-833). The sprint goal is that forms and pages change by definitions only. The views and controllers below are **accepted as code**. An audit of that goal, a definition-ratchet review and the final cutover (SCRUM-766) **do not count them as gaps**.

> **Owner, 2026-12-16:** being accepted means that the **definition** of such a page may stay in code. It does not mean hand-written markup: the page should be built by our engines from our components, with a definition held in code. So it still works when the definition store is broken. The views below are still hand-written Razor over our components. Moving them to a definition in code is part of the new module-by-module plan.

> **Owner, 2026-12-24 (SCRUM-1369):** the components and engines of an accepted page must be generic and reusable, like for every other page. The only thing accepted is that the definition comes from code in some folders, not from the database, for now. The folder is `PEMS.Web/AcceptedPages/` (JSON, the schema of the four kinds, no code). The hand-written views below are the state until SCRUM-1370 converts them: they may shrink, never grow. This wins over rule 1 below where they differ.

## The rule for every accepted view

1. **Library pieces only.** The view and its form stay hand-written Razor. Every visible piece is a registered PEMS.UI component (`pems-field`, `pems-button`, `pems-link`, `pems-icon`, `pems-image`, `pems-heading`, `pems-text`, `pems-card`, `pems-form`, `pems-validation-summary`, ...). The adoption ratchet holds these views at 0.
2. **Data injected in the view.** The data comes from the view's own model and code (for example the administrator choices of break-glass, or the language links of the sign-in page). It is not loaded from definitions or by a script. An engine may be used where there is no risk.
3. **When the look is missing, extend the component.** If a component cannot match the page's look, extend it with a generic input that definitions can also use (for example `pems-field` `icon`, `reveal` and `labelHidden` for the sign-in page). The page-specific CSS targets the library classes.
4. **Texts fa+en** come from the resources. There is no inline script, no inline style and no hard-coded text.

## Why they are code

| Group | Views | Controllers (actions) | Why not a definition |
|---|---|---|---|
| Sign-in and account security | `Account/Login`, `Account/AccessDenied`, `Account/ChangePassword`, `Account/ForgotPassword`, `Account/ManagePasskeys` | `AccountController` (9), `WebAuthnController` (3) | Sign-in must work when the definitions are invalid or the definition store is broken; credentials never pass through the definition engines. |
| Recovery | `AccountRecovery/Index`, `AccountRecovery/Done`, `RecoveryCodes/Index`, `RecoveryCodes/Codes` | `AccountRecoveryController` (2), `RecoveryCodesController` (2) | Same as sign-in; recovery codes are shown once. |
| Break-glass | `BreakGlass/Index`, `BreakGlass/Result` | `BreakGlassController` (2) | The last way back in, when an administrator is locked out; it must not depend on anything an administrator can change. |
| One-time secret | `FormHost/Secret` | part of `FormHostController` | A value an action shows once (a temporary password): rendered in the answer of the post, never redirected, cached or stored (SCRUM-816). |
| Engine hosts | `PageHost/Index` | `PageHostController` (1), `FormHostController` (3), `DataHostController` (1), `FileHostController` (1), `FilesController` (1), `DefinitionPreviewHostController` (2), `SearchApiController` (4), `NavigationBadgeController` (1) | They are the engines: they render and serve the definitions. |
| Shell | `Shared/_Layout`, `Shared/_AuthLayout`, `Shared/_LayoutEmbed`, `Shared/_ValidationScriptsPartial`, `Shared/Error` | `HomeController` (1, forwards to `/p/home`), `CultureController` (1), `ThemeController` (1) | The frame around every page, the language and theme switches, and the error page shown when anything else fails. |
| Configuration | `Areas/*/Views/_ViewImports`, `Areas/*/Views/_ViewStart` | - | Razor configuration files, not pages. |

That is 18 views (plus 4 area configuration files) and 16 controllers with 37 actions. These are the numbers of `plan/sheets/definition-ratchet.json` on 2026-12-09.

## What still counts as a gap

* A new view or controller action that is not in this list. The definition ratchet reports it.
* Hand-written markup in a listed view. The adoption ratchet reports it.
* Domain logic behind these controllers that belongs to a module (G1, the `*Operations.cs` / `*Service.cs` handlers), tracked by the Robust Flexible DEC issues. The account and security services themselves stay code.
