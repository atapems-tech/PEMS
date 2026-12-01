# Rebaselining browser-audit checklist

Copy this checklist into the Jira audit comment or attach a completed copy. Compare reference first, then current. Every observed difference needs evidence and an explicit owner disposition; silence is not approval.

## Session identity

- [ ] Jira issue and capability/screen:
- [ ] Auditor, date and timezone:
- [ ] Reference commit is `1cb3670a8d9f48ef40f68bbd988eaf87aa20f510`:
- [ ] Current commit:
- [ ] Browser and version:
- [ ] Viewport width/height and zoom (100% unless the test says otherwise):
- [ ] Language, direction and theme:
- [ ] User role/permissions:
- [ ] Reference/current database names and matching test-record identity:

## Environment gate

- [ ] Both URLs are private Tailscale URLs supplied by the host; neither is public.
- [ ] Reference uses `PEMS_AUDIT_OLD`; current uses `PEMS_AUDIT_REBASE`.
- [ ] No database creation or migration occurred during comparison.
- [ ] Reference and current show equivalent starting data and permissions.
- [ ] Browser console and network panels are recording errors and failed requests.

## Compare in the same order

- [ ] Page entry, initial focus, title, breadcrumbs and navigation.
- [ ] Overall geometry: shell, content width, spacing, alignment, scroll and fixed regions.
- [ ] Typography, colour, borders, icons, states and RTL/LTR behaviour.
- [ ] Every field: label, value, placeholder, required/read-only/disabled state and validation.
- [ ] Every component and external-library wrapper: content, controls, keyboard behaviour and responsiveness.
- [ ] Primary and secondary actions, confirmation, cancellation, loading, success and failure paths.
- [ ] Data round trip: create/edit/save/reload/search/filter/sort/paginate/export where applicable.
- [ ] Role and permission differences.
- [ ] Responsive checks at agreed desktop and narrow widths.
- [ ] Accessibility smoke check: keyboard order, visible focus, names, contrast and error association.
- [ ] Console errors, failed requests, missing assets and unexpected server errors.

## Difference register

Add one row per difference. Use `loss`, `intentional improvement`, `data/environment mismatch`, `uncertain`, or `not found` for the proposed disposition. Only the owner supplies the final disposition.

| ID | Area/action | Reference evidence | Current evidence | Functional or visual impact | Component/engine/input/settings owner | Proposed disposition | Owner disposition | Priority |
|---|---|---|---|---|---|---|---|---|
| D-001 |  |  |  |  |  |  |  |  |

## Completion gate

- [ ] Every checklist line is completed or has a written reason it could not be checked.
- [ ] Every difference has paired screenshots or a short recording and reproduction steps.
- [ ] Every difference has an owner disposition; uncertain/missing evidence is not silently ignored.
- [ ] Approved solutions are ordered component/engine first, then integrated screen verification.
- [ ] No linked Bug is treated as proof that the rebaselining loss is resolved.
- [ ] Logs and evidence locations are recorded in Jira.
