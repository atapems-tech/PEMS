# SCRUM-900 capability matrix

## Pilot: form composition and section presentation

This first bounded audit tests the capability-first rebaselining procedure before expanding the matrix. It covers only responsive form regions, section surfaces and the section content contract. Recipient behavior, upload behavior, rich text, workflow actions, header/save state and sticky actions remain outside this pilot.

### Evidence identity

| Evidence | Identity |
|---|---|
| Reference | commit `1cb3670a8d9f48ef40f68bbd988eaf87aa20f510`; `compose-old-fa-desktop.jpg` and `compose-old-fa-mobile.jpg` |
| Stored current screenshots | `compose-after-fa-desktop.jpg` and `compose-after-fa-mobile.jpg`, introduced by commit `424a85347` |
| Generic foundation source | responsive regions/card sections merged later in commit `2728b403` (PR #641) |
| Audit source | current `main` `916c955ba`; `FormDefinition`, `PemsForm`, `PemsFormSection`, `FormEngine`, `letter-compose.json` |
| Focused checks | `FormEngineRenderTests` 8/8; `FormEngineTests` and `LetterDefinitionsTests` 25/25 |

The stored “after” screenshots predate the generic foundation commit. They are valid evidence of the earlier loss but cannot be used as current visual acceptance evidence.

### Gate 1 difference and challenge register

| ID | Baseline contract | Current evidence | Affected capability/consumers | Confidence or missing evidence | Recommended owner disposition | Owner disposition |
|---|---|---|---|---|---|---|
| FC-001 | Every parity verdict must compare the declared reference with the implementation being accepted. | The available after screenshots are from `424a85347`; the region/card implementation is `2728b403`, so the evidence chain is stale. | Audit procedure; every consumer of the form composition foundation. | Certain from Git history. A fresh current-main render is missing. | Evidence missing / recheck | Pending |
| FC-002 | Desktop composition has a fluid main region and narrower aside; semantic sections occupy their declared region and use card surfaces. | Source and 8 render tests prove generic `layout.regions`, spans and card presentation exist; `letter-compose.json` declares 8/4 regions and card sections. No matching current-main browser image proves the integrated output. | `FormDefinition`, `PemsForm`, `PemsFormSection`, `FormEngine`; Letter compose first, later form consumers. | Source confidence high; integrated visual confidence absent. | Evidence missing / recheck | Pending |
| FC-003 | A semantic form section can contain the baseline’s registered UI composition, not only editable fields: sender information grid, template chooser and attachment uploader are section-level content in the reference. | `FormSectionDefinition` accepts only field names. The current definition represents sender data as read-only fields and omits template/attachment sections from this composition contract. | Form engine section-content model; all forms needing display blocks, registered components or auxiliary operations inside a form region. | Certain from baseline source and current contract. Exact generic input shape belongs to Gate 2. | Parity required | Pending |
| FC-004 | At phone width the two regions stack in logical reading order and remain correct in RTL and LTR. | `PemsRow`/`PemsCol` composition and breakpoint inputs exist and pass renderer tests, but no current-main fa/en mobile comparison exists after `2728b403`. | Row/column inputs, form region ordering, all responsive form consumers. | Implementation evidence present; browser evidence missing. | Evidence missing / recheck | Pending |
| FC-005 | Card hierarchy, spacing, borders, radius and headings preserve the baseline’s information grouping without a flattened field stream. | The card path composes `PemsContentCard`; the only stored after image still shows the pre-foundation flattened result. No fresh image proves the current CSS and nested component output match the baseline closely. | `PemsFormSection`, `PemsContentCard`, shared form/card CSS. | Visual evidence missing. | Evidence missing / recheck | Pending |
| FC-006 | A shared capability is accepted as generic only after a representative second consumer proves defaults and inputs do not encode Letter-specific assumptions. | Tests cover synthetic sections and the Letter definition; no second real form consumer is recorded for this foundation. | Foundation acceptance procedure and all future form migrations. | Coverage gap is certain; the best second consumer is not yet selected. | Evidence missing / recheck | Pending |

### Gate status

Gate 1 is waiting for an explicit owner disposition for FC-001 through FC-006. No Gate 2 solution or product implementation starts from this pilot until every row is classified.

