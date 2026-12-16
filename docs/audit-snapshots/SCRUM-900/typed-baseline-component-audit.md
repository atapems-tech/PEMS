# Typed Baseline: component audit, baseline to current main

Owner decision 2026-12-02. The approach is called **Typed Baseline** (guideline 02 section 1): a component's default is its baseline look and behaviour; where the baseline showed the same component differently, a `type` (general look name) and a `size` input choose the look; missing parts come back through the engines. This file audits every shared UI change from the baseline to current `main`, including the fixes made before the rebaselining concept. They are re-audited here, not assumed right.

## Evidence identity

| Item | Value |
|---|---|
| Baseline | `1cb3670a8d9f48ef40f68bbd988eaf87aa20f510` (#328, 2026-11-19 09:27). It changes only plan rows, docs and tools. The next commit `e50022d2` (#329, SCRUM-589) is the first batch-1 conversion, so the baseline is the last product state before batches 1-10 and the gap batches. |
| Current | `main` at `5df0db5d` (#706) |
| Scope | `PEMS.UI/Components`, `PEMS.UI/wwwroot`, `PEMS.Web/Views/Shared`, `PEMS.Web/wwwroot/css|js`. That is 106 files, +6236/-2358 lines. |
| Method | `git diff 1cb3670a main` per file, `git log --first-parent` per file, and the PR bodies. Screens are audited per rebaselining Task (845, 889-893) against this list. |

## Verdicts

- **Keep**: an improvement or a bug fix with no look change; it stays the default.
- **Restore**: a loss, downgrade or layout change; the default goes back to the baseline.
- **Type**: a look that only some screens had (or want); it becomes a general `type`/`size` value set by those screens.
- **Input**: a screen-specific exception in shared code; it becomes a declared input set in the definition.
- **Owner**: a product-wide redesign that may have been wanted; it needs a yes before it is kept as default.

## Data grid (`pems-grid.js`, `pems-grid.css`, `PemsDataGrid.razor`, `PemsScriptTemplates.razor`)

| ID | Change since baseline | PR | Verdict | Target |
|---|---|---|---|---|
| G-01 | The toolbar Columns, Density and Views buttons became icon-only (`pems-grid__tool-icon`). | #616 | Restore + Type | Default: text buttons as in the baseline. `type: "minimal"` gives icon-only. |
| G-02 | The column filter row is hidden behind a new Filters toggle; at the baseline it was always visible. | #616 | Restore + Type | Default: the row is visible. `type: "minimal"` hides it behind the toggle. |
| G-03 | The search input got an icon wrapper and a new style. | #616 | Restore + Type | Default: the baseline input; `minimal` keeps the icon style. |
| G-04 | Height auto-fit to the viewport and horizontal column scaling run on every grid. | #648 | Restore + Input | Default: the declared `height` and widths. A `fit: "viewport"` input does the auto-fit. |
| G-05 | Any region with id `actions`, `export` or `exports` before a grid is moved into `#nav` or the grid toolbar as icon buttons, with the icon guessed from the link text. | #649 | Input | Remove the id lookup. A `dockLinks` input (`{ from: <region>, to: "toolbar" or "nav", icon per link }`) is set by the screens that want it. |
| G-06 | `#nav` is styled by id, globally. | #649 | Input + Type | `nav`/`side-panel-nav` gets `type: "strip"`; the id rules are removed. |
| G-07 | Discipline facets are hard-coded for `root.id === 'equipments'`, with a fixed `/d/equipment-discipline-counts` fetch. | #649 | Input | A `facets` input (`{ field, source }`) is set in `equipments.json`. |
| G-08 | `#eng-doc-op-summary dd` is read by id inside the grid. | #623 | Input | Remove; the screen binds its value through a record binding. |
| G-09 | Page filters are docked as a toolbar icon and the KPI strip into the footer. | #616 | Restore + Type | Default: the baseline places them (filters above, KPIs above). `type: "minimal"` docks them. |
| G-10 | Pagination footer (pager, page size). | #616, #620 | Keep | Parity with the baseline MVC lists (`_Pagination`). The pager Bugs 868, 869 and 871 are kept. |
| G-11 | Filter chips, semantic status badges. | #616 | Keep | Improvement; recheck the badge colours against the baseline badges per screen. |
| G-12 | A split primary action plus a popover menu; grouped More actions. | #616, #622 | Owner: answered 2026-12-03 | Where a form opens is the form setting `openIn`: `page` (the default, as at the baseline) or `dialog`. A link to any other form navigates. The split action stays as an addition (L-02 rule). Done in SCRUM-939. |
| G-13 | A clickable summary dock and clickable counts on every grid. | #622 | Type | `type: "facets"` on the KPI strip; default: the baseline static counts. |
| G-14 | Opaque sticky header, horizontal-overflow fix, max-content tracks. | #612, #616 | Keep | Bug fixes (860). |
| G-15 | Row opens details, icon row actions, emphasis rows, icon columns, subtitle, keyboard keys, cursor row. | #604, #663, #666, #668 | Keep | These are opt-in inputs that restore baseline functions. |
| G-16 | Summary strip hidden behind a button (`MODES['eng-docs']`), and action-bar rows fitting the container (`data-mode` per screen). | #670, #692, #705 | Type | Rename to the general types `collapsible` (strip) and `toolbar` (action bar); no screen names. |

## Surfaces, tabs, stepper, details layout (`pems-ui.css`, `pems-views.css`)

| ID | Change since baseline | PR | Verdict | Target |
|---|---|---|---|---|
| S-01 | Swiss-minimalist restyle of tabs, action links, KPI strips and surfaces (~1300 lines of `pems-ui.css`). | #616 | Restore + Type | Default: the baseline tab, link, KPI and surface styles. The restyle becomes `type: "minimal"` on `tabs`, `kpi-tile`/`list-kpis` and `content-card`. |
| S-02 | Details are full width when the aside is empty; the Summary tab sits above the fold. | #616 | Keep | Layout fix with no loss. Recheck per screen. |
| S-03 | Horizontal stepper lines and a vertical stepper in a `side` region. | #616 | Restore + Type | Default: the baseline stepper. `type: "icons"` gives icon marks with lines; the orientation goes in a `size`/`orientation` input. |
| S-04 | Stepper icon marks (`StepperModes` `eng-doc-details`, `vdr-details`). | #682, #705 | Type | Rename to `type: "icons"`. |
| S-05 | Single-row detail action bars with icon and label buttons. | #616 | Type | `action-bar`/grid `type: "toolbar"`. |
| S-06 | Sticky form action bar z-index. | #681 | Keep | Fix. |
| S-07 | RTL bidi isolation. | #617 | Keep | Fix (848). |
| S-08 | Record view: workspace hero, image field, grouped sections, header notices, tones by value. | #650, #677, #687, #689 | Keep | Opt-in inputs that restore baseline functions. Check that the defaults are unchanged. |
| S-09 | KPI card height blow-up fix. | #614 | Keep | Fix (862). |

## Forms, select, dialogs

| ID | Change since baseline | PR | Verdict | Target |
|---|---|---|---|---|
| F-01 | Tom Select applies to every `form-select` with 2 or more options; the baseline threshold was 8. | #649 | Restore | `MIN_OPTIONS = 8` as at the baseline; a field that wants search sets `searchable: true`. |
| F-02 | Frameless `/f/*` modals everywhere and "strip modal iframe chrome". | #616, #623 | Restore + Type | Default: the baseline modal with its header and close button (see Bug 904). `type: "frameless"` where wanted. |
| F-03 | Live tab counters on every page. | #623 | Type | `tabs` `type: "counted"`, or keep as an opt-in input. Default: the baseline tabs without counters where the baseline had none. |
| F-04 | Responsive form regions, card sections, draft autosave, recipient names. | #641, #680, #686 | Keep | Opt-in inputs. |
| F-05 | Shared dialog guard, redirect and heading fixes. | #688, #701 | Keep | Fixes (895, 896, 904). |
| F-06 | Double select arrow fix. | #614 | Keep | Fix (864). |

## Layout, menu, sign-in (`PEMS.Web/Views/Shared`, `wwwroot/css`)

| ID | Change since baseline | PR | Verdict | Target |
|---|---|---|---|---|
| L-01 | Sidebar links re-pointed from controllers to `/p/*` definition pages. | batches | Keep | Functional; the active-link fix is 884. |
| L-02 | Industrial login redesign (`_AuthLayout`, `auth.css`). | #480 | Owner: Keep (2026-12-03) | The owner said yes. Rule for every row: an improvement or an addition made since the baseline stays, translated into the current pattern; an anti-pattern is never kept. **Done in SCRUM-1013 (2026-12-09):** the login view and the auth layout are built from library components (`pems-field` icon/reveal, `pems-image`, `pems-card`, `pems-heading`, `pems-text`, `pems-link`, `pems-icon`, `pems-button`, `pems-form`, `pems-validation-summary`), no inline script, fa+en texts. |
| L-03 | Per-view scripts deleted (letter compose, permission matrix, user permissions, ...). | batches | Screen audit | Their functions are audited per screen Task (845, 893), not here. |

## Follow-up issues

The foundation Tasks are in Jira under the rebaselining epic, one per family:

| Task | Family | Audit rows |
|---|---|---|
| SCRUM-934 | The `type`/`size` rename | Merged in PR 709 |
| SCRUM-937 | Data grid | G-01..G-09, G-13, G-16 |
| SCRUM-938 | Surfaces, tabs and stepper | S-01, S-03..S-05, F-03 |
| SCRUM-939 | Forms, select and dialogs | F-01, F-02 |

The screen Tasks are:

* SCRUM-845 and SCRUM-889..893, re-audited.
* New: SCRUM-940..947, from `screen-drift-audit.md`.

The order is in `typed-baseline-batch-plan.md`.
