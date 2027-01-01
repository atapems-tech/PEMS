# 02 UI and components

For every page, form, list, style, script and component. What the program can say itself is not repeated here: `python tools/definitions/inputs.py <key>` prints the inputs of a component, `/p/definition-studio` shows them in the editor.

## 1. The rule and the ladder

**Library-first protocol for agents.** Pages are made of registered `pems-*` components. No hand-written markup on a page or in a definition (`AdoptionRatchetTests`).

1. **Use.** Look for the component in section 7 and use it as it is, with its inputs.
2. **Extend.** Does it nearly fit, add a named input to it. The input has a general name; no screen, route, controller, table or user of it is named inside.
3. **Create** only when no component can be used or extended. First write in the Jira issue which ones you looked at and why each cannot do it.

- **Typed Baseline** (2026-12-02). Every component takes `variant` and `size` (`sm`, `md`, `lg`). The default is the look users have today; an improvement made since then stays.
- A name says the look (`compact`, `outline`, `toolbar`), never the screen.
- Where layout or function differs, add the input that controls it (`columns`, `density`, `collapsed`), not a variant. A missing tab, field or button is brought back in the definition.
- Who does not choose a new input sees no change. Before you change a component, list its other users.
- In development, inputs, defaults and variants may change (2026-12-09). A renamed input is changed in every definition in the same pull request; no second name is read (2026-12-28).
- Fix the shared component once, never page by page.
- **Simplicity is about code and definitions, not about the UI** (2026-12-27). Such a job changes no page, text, order or look. An improvement somebody can see is listed for the check ([chapter 07](07-qa-check-in-the-ui.md)).
- The editor is graphical and friendly (2026-12-26). A new function of it goes into the one workspace, not on a page of its own (2026-12-29).

## 2. How a component is built

- A component is a name, settings (how it looks) and inputs (what it shows). It has no query, no service call, no business rule and no text of its own.
- Its inputs are one object with named properties: a `sealed record` with `init`, and `required` for what must be given. No positional arguments.
- One idea has one name in all components:

| Idea | Name | Idea | Name |
|---|---|---|---|
| text of a button, badge, field, choice | `Label` | heading | `Title` |
| second line | `Description` | technical reason | `Detail` |
| help under a field, hint inside it | `HelpText`, `Placeholder` | address | `Href` |
| meaning of a colour, size | `Tone`, `Size` | something to do | `Action` |
| icon | `Icon` | what a field or column is | `Kind` |
| which field, column, definition | `Name`, `Key`, `Id` | switches | `Required`, `ReadOnly`, `Disabled`, `Sortable` |

- The key is the name without `Pems`, in kebab-case, and a constant in `UiKeys`; never a literal. A component is reached only by its key (`UiRegistryDriftTests`).
- The manifest is made from the options record. An unknown property is refused, and stored inputs are checked against it (`ComponentManifestTests`).
- A new switch of look or behaviour is entered in `PEMS.UI.Abstractions/component-settings.json`, so that it can be set in the visual editor and not only in JSON (2026-12-27, `ComponentSettingsTests`).
- State is a plain class that works everything out; the markup only prints it.
- One component draws all rows of a table, never one component for each cell.
- A component is done when it has every state (default, hover, focus, disabled, loading, error, empty), both directions, the keyboard, colours from tokens only, a test of what it draws, and nothing of the page it came from.
- A new component brings its key, options, manifest, sample and its line in section 7. When a component goes, all of these go in the same pull request; so does one nobody uses (2026-12-28).

## 3. Texts, numbers, dates

- A text in a component is an input in fa and en (`TranslatableText`), read only through `IPemsLocale` (`LiteralTextGateTests`). Where the texts stand: [chapter 01](01-engineering-standards.md).
- A Persian text says Persian words, except known terms, abbreviations, file formats and column names (2026-12-29). A word stands once, in `tools/unify/persian_words.json`.
- The label of a field is its Persian word, the same on every page (2026-12-28).
- Data is formatted, never translated. What a user types, posts or stores is not rewritten.
- Persian pages show Jalali dates and Persian digits, English pages ISO dates and Latin digits. Dates are printed only through `PemsDates` (`PemsDatesTests`).
- To show Persian digits only, swap the digits (`IPemsLocale.Digits`); a number format also adds separators.
- An input carries ISO dates and Latin digits. Posted numbers and dates are read by the one binder of `PEMS.UI`; no page parses its own (`PemsInputBindingTests`).

## 4. Look

- Colours come from the `--pems-*` tokens. No hex value, inline style, script, handler or `<style>` on a page, nothing from an outside address (`OfflineAssetsTests`).
- **A badge names a tone or takes it from the definition** (`tones`, `toneField`), never a colour (2026-12-29). A tone is one colour for each theme; the other shades are calculated from it.
- Only logical CSS (`margin-inline-start`, `inset-inline-end`), so that both directions work. An icon that points somewhere is turned on purpose.
- A component carries its own CSS. CSS of a page may refine it, not replace it.
- Hidden is the attribute `hidden`, never `style.display`. A popup is attached to `body`; no `z-index` for one page.
- Both themes, both languages, and the widths 375, 600, 768, 992 and 1366 px when a layout changes.

## 5. Scripts

- A script writes no markup: it clones a template (`PemsTemplate`, `pems-script-templates`).
- Every request goes through `PemsFetch` (token, timeout, one error message with its reference). No bare `fetch`, no error toast of a page. A script with its own place for a failure uses `PemsFetch.answer`: a refusal is an answer there. An ended session is told by `PemsFetch` alone and rejects.
- No `confirm` or `alert` of the browser: `data-pems-confirm` or `PemsDialog`. `data-pems-require` names a field that must be filled first.
- One guard for leaving a changed form: `data-pems-dirty-guard` or `PemsForm.guard` (`LeaveGuardTests`).
- A script may start twice without harm, releases its global listeners, and has a namespace.
- A script that replaces a control hides it with `display: none` as well, and moves `required` to a check on what is visible.
- `script-island` loads only `/dist/*.js` and `/dist/*.css` of this site. Charts are the component `chart` ([chapter 11](11-bklit-ui.md)).

## 6. Forms, lists, files

**Forms**
- The server checks and works out every post again: a hidden field is dropped, a read-only value ignored, a choice must be one that was offered.
- A condition, a rule and a computed value are expressions with the same result on server and browser. A change of the language starts with a case in `tools/js-tests/expression-cases.json`.
- The record number is not shown in a form; the program carries it (2026-12-28).
- A message stands beside its field. Loading, empty and error are shown.
- A date field shows Jalali on Persian pages and posts ISO; no native or hand-written date input (`NoNativeDateTimeInputTests`).
- A file is a file field with `upload`; a stored file is shown by `file-preview`.
- Rich text is untrusted and saved only through the sanitizer (`StoredMarkupTests`).
- A short name (slug) follows the title while it is a draft and is fixed once published; the server checks it again (`SlugInputTests`).
- A value that is shown once stands in `secret-reveal`: it enters no address, redirect, temporary data or log.

**Lists**
- A list that can grow is the `data-grid`: pages come from the server, and only declared columns are sorted or filtered. `table` is for a few rows.
- A choice out of many loads while the user types (`searched`); a tree has `tree`. Never a select with thousands of entries.
- Filters, sort, page and tab stay after an action on a row.
- There is one search surface, the command palette; no second search box.

**Pages**
- The order at run time is: find, authorize, read, work out, draw. Data of a user never enters a cached definition.
- `image` shows only a path of this site.
- `span`, `strong`, `code` and a `div` without a role in the layout are content, not components (2026-11-15).
- Accessible: a bound label, everything by keyboard, a visible focus, `aria-*`, contrast. What can be dragged can also be moved by keyboard; a drawing has its content as a list.

## 7. The components

One line for each key; the inputs come from the tool. `GuidelineRegistryTests` keeps this list complete. In a view a component is a tag: `pems-badge`, `pems-bullet`, `pems-button`, `pems-card`, `pems-context-button`, `pems-context-drawer`, `pems-divider`, `pems-dropdown-menu`, `pems-flex`, `pems-form`, `pems-heading`, `pems-icon`, `pems-image`, `pems-input`, `pems-language-switch`, `pems-link`, `pems-notification-list`, `pems-script-templates`, `pems-sidebar`, `pems-text`, `pems-toast`. In a definition it is `component` with the key.

| Group | Keys |
|---|---|
| Lists | `data-grid` a list with paging, sort, filter, export; `table` a few fixed rows; `card-list` rows as cards; `data-view` calendar, timeline or board of records; `page-filters` the filter bar of a page |
| One record | `record-view` its fields; `workflow-history` its approvals; `workflow-action-bar` the moves the user may take; `comments-thread` its comments |
| Drawings | `chart`; `matrix` a grid of two sides, also a heat map; `layered-diagram` boxes in layers with arrows; `step-diagram` the steps of a workflow; `pems-org-chart` the organization |
| Figures and status | `kpi-tile` one figure; `badge` a status; `alert` a notice; `toast` a short message; `skeleton` the place of what is loading; `status-panel` the page of an error |
| Forms | `form`, `form-frame` a form around other parts; `form-section`; `field` label, help, error and one control; `input` the control alone; `date`; `signature-pad`; `security-key-form` |
| Actions | `button`, `button-frame` a button around other parts; `action-button` runs a stored action; `dropdown-menu`; `context-button` with `context-drawer` help for this page |
| Beside the page | `drawer`; `side-panel` a form beside the work, which reads its parts again after a save |
| Navigation | `sidebar`, `menu`, `side-panel-nav`, `breadcrumb`, `tabs`, `stepper`, `nav-link`, `link`, `language-switch`; `state-bar` name, state and parts of what is worked on |
| Layout | `row`, `col`, `flex`, `card`, `content-card` a card around other parts, `divider` |
| Content | `heading`, `text`, `bullet`, `icon`, `icon-notes`, `image`, `file-preview`; `content-blocks` a page of fixed text; `notification-list`; `chat-panel`; `secret-reveal` a value shown once |
| Scripts | `script-templates` the templates scripts clone; `script-island` a built script of this site |

## 8. Check and report

- What to run: [chapter 05, "Tests"](05-environment-and-commands.md). What to look at in the browser: [chapter 07](07-qa-check-in-the-ui.md).
- Say what you saw. Say what was not run or not looked at.

## 9. How to change a page without breaking another thing

For every change of a page, a list, a form, a component or a style. A redesign may take things away; it never loses them by accident.

1. **Look first.** Open the page in the running program: wide and on a phone (390 pixels), in English and in Persian. Write down what a user can do there: links, buttons, questions, filters, fields, columns. `outline.py <definition>` lists the same from the file.
2. **Know who else uses it.** `where.py <component or class>` names the other pages. A style rule in `PEMS.UI/wwwroot` acts on all of them.
3. **Change the definition first.** Style comes only when the definition cannot say it, and then **one rule for the whole component**, never one more rule for one page or one variant.
4. **Keep every part, or say it.** After the commit `python tools/definitions/taken_away.py` names each link, action, question, right, filter, field, column and count that is gone. Put it back, or write the wish into the commit body: `Taken away: column old-code - the list shows the same number`. It is part of `score.py --ready`.
5. **A right is not a way to make a box full.** Something is empty or refused: find who reads it and through which right. Never exchange one right for another, and never delete `byGrant`, so that it works for the account you test with.
6. **Look again, at all pages that use it.** `tools/UiAudit/look.js` in the browser opens every page of the menu, wide and on a phone, and names what is wider than the screen, what failed to load and what stayed empty: about a minute and a half, once in English and once in Persian. A change of one page: `look({ only: ['/p/<page>'] })`.

What really happened, and what would have shown it:

| What was done | What broke | Do this instead |
|---|---|---|
| a list got cards; the script still wrote the width of the columns | the last card was cut off on a wide screen | step 6; a new look of a component sets its own width |
| the filters moved into a box beside a button | on a phone the box opened outside the screen | step 6; what opens over the page takes the width of a phone |
| a button bar was repaired for two variants by name | the third variant pushed a whole page out of the phone | step 3: one rule for the component |
| `byGrant` became a fixed right, so that a count was shown | a role that has only the right of the other page gets no count | step 5; step 4 names it |
| a sample text of a component named a module | the guard was red for everybody after the merge | samples are neutral: "Item 1", "Open" |
| a chart asked for the words of a field that the engine did not know as a choice | the chart stayed empty, with an error nobody saw | step 6 names every request that failed |
