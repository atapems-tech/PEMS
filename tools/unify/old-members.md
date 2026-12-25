# Old members the models still have (SCRUM-1328)

Written by `python tools/unify/readable.py --stays`; do not edit. A source or action stays a member of its model when more than the pages and forms of that model use it.

| Section | Reason | Count |
|---|---|---|
| actions | named by another container | 259 |
| actions | no definition names it | 10 |
| sources | named by another container | 658 |
| sources | no definition names it | 2 |

| Model | Section | Key | Reason |
|---|---|---|---|
| ai.file | sources | `eng-doc-files` | named by another container: page eng-doc-details |
| ai.file | sources | `eng-doc-preview` | named by another container: page eng-doc-details |
| ai.file | actions | `eng-doc-delete-attachment` | named by another container: form eng-doc-delete-attachment |
| assets.alarm | actions | `instrument-add-alarm` | named by another container: form instrument-add-alarm |
| assets.asset | sources | `asset-grid` | named by another container: page assets |
| assets.asset | sources | `asset-failures` | named by another container: page asset-details |
| assets.asset | sources | `asset-head` | named by another container: page asset-details |
| assets.asset | sources | `asset-inspections` | named by another container: page asset-details |
| assets.asset | sources | `asset-work-orders` | named by another container: page asset-details |
| assets.asset | sources | `equipment-asset` | named by another container: page equipment-passport |
| assets.calibration | sources | `instrument-calibrations` | named by another container: page instrument-passport |
| assets.cause-effect | sources | `instrument-cause-effects` | named by another container: page instrument-passport |
| assets.cause-effect | actions | `instrument-add-cause-effect` | named by another container: form instrument-add-cause-effect |
| assets.classification-suggestion | sources | `equipment-classification-suggestion` | named by another container: page equipment-passport |
| assets.classification-suggestion | sources | `classification-pending-count` | named by another container: source classification-summary |
| assets.classification-suggestion | sources | `classification-pending-by-confidence` | named by another container: source classification-group-pending |
| assets.classification-suggestion | actions | `classification-accept` | named by another container: page classification-review-queue, page equipment-passport |
| assets.control-loop | actions | `instrument-assign-control-loop` | named by another container: form instrument-assign-control-loop |
| assets.equipment-class | sources | `class-rows` | named by another container: source class-coverage, source rel-class-reliability |
| assets.equipment-class | sources | `class-all-rows` | named by another container: source class-coverage, source class-line, source equipment-class-line and 8 more |
| assets.equipment-class | sources | `class-line` | named by another container: source class-item-totals, source equipment-class-line, source strategy-candidates and 1 more |
| assets.equipment-class | sources | `class-activity-items` | named by another container: source class-item-totals, source equipment-intel-activities |
| assets.equipment-class | sources | `class-standard-items` | named by another container: source class-item-totals, source equipment-intel-standard-refs |
| assets.equipment-class | sources | `class-strategy-type-items` | named by another container: source class-item-totals |
| assets.equipment-class | sources | `class-pm-template-rows` | named by another container: source class-pm-template-items, source equipment-intel-pm-templates |
| assets.equipment-class | sources | `class-pm-template-items` | named by another container: source class-item-totals, source equipment-intel-pm-templates |
| assets.equipment-class | sources | `class-job-plan-rows` | named by another container: source class-job-plan-items |
| assets.equipment-class | sources | `class-job-plan-items` | named by another container: source class-item-totals |
| assets.equipment-class | sources | `class-failure-mode-items` | named by another container: source class-item-totals, source equipment-intel-failure-modes |
| assets.equipment-class | sources | `class-item-totals` | named by another container: source class-coverage |
| assets.equipment-class | sources | `class-coverage` | named by another container: source classification-coverage-classes, source classification-coverage-summary, source cmms-readiness-classes and 1 more |
| assets.equipment-class | sources | `equipment-class-line` | named by another container: source equipment-intel-activities, source equipment-intel-failure-modes, source equipment-intel-pm-templates and 1 more |
| assets.equipment-class | sources | `activity-names` | named by another container: source equipment-intel-activities |
| assets.equipment-class | sources | `failure-mode-names` | named by another container: source equipment-intel-failure-modes |
| assets.equipment-class | sources | `standard-names` | named by another container: source equipment-intel-standard-refs |
| assets.equipment-class | sources | `equipment-maintenance-intelligence` | named by another container: page equipment-passport |
| assets.equipment-class | sources | `equipment-intel-activities` | named by another container: page equipment-passport |
| assets.equipment-class | sources | `equipment-intel-pm-templates` | named by another container: page equipment-passport |
| assets.equipment-class | sources | `equipment-intel-failure-modes` | named by another container: page equipment-passport |
| assets.equipment-class | sources | `equipment-intel-standard-refs` | named by another container: page equipment-passport |
| assets.equipment-class | sources | `cmms-readiness-classes` | named by another container: page cmms-readiness |
| assets.equipment-criticality | sources | `equipment-criticality-rows` | named by another container: source equipment-criticality-counts, source equipment-criticality-list |
| assets.equipment-criticality | sources | `equipment-criticality-list` | named by another container: page equipment-criticalities |
| assets.equipment-criticality | sources | `equipment-criticality-equipment-total` | named by another container: source equipment-criticality-counts |
| assets.equipment-criticality | sources | `equipment-criticality-counts` | named by another container: page equipment-criticalities |
| assets.equipment | sources | `classification-totals` | named by another container: source classification-summary |
| assets.equipment | sources | `classification-summary` | named by another container: page classification-dashboard |
| assets.equipment | sources | `classification-count-confidence` | named by another container: source classification-group-confidence |
| assets.equipment | sources | `classification-group-confidence` | named by another container: source classification-breakdown |
| assets.equipment | sources | `classification-count-source` | named by another container: source classification-group-source |
| assets.equipment | sources | `classification-group-source` | named by another container: source classification-breakdown |
| assets.equipment | sources | `classification-count-class` | named by another container: source classification-group-class |
| assets.equipment | sources | `classification-group-class` | named by another container: source classification-breakdown |
| assets.equipment | sources | `classification-group-pending` | named by another container: source classification-breakdown |
| assets.equipment | sources | `classification-count-discipline` | named by another container: source classification-group-discipline |
| assets.equipment | sources | `classification-group-discipline` | named by another container: source classification-breakdown |
| assets.equipment | sources | `classification-count-type` | named by another container: source classification-group-type |
| assets.equipment | sources | `classification-group-type` | named by another container: source classification-breakdown |
| assets.equipment | sources | `classification-count-name` | named by another container: source classification-group-name |
| assets.equipment | sources | `classification-group-name` | named by another container: source classification-breakdown |
| assets.equipment | sources | `classification-group-tag` | named by another container: source classification-breakdown |
| assets.equipment | sources | `equipment-classification-explanation` | named by another container: page equipment-passport |
| assets.equipment | sources | `classification-breakdown` | named by another container: page classification-dashboard |
| assets.equipment | sources | `classification-unclassified-tags` | named by another container: source classification-group-tag |
| assets.equipment | sources | `equipment-discipline-counts` | named by another container: page equipments |
| assets.equipment | sources | `equipment-for-edit` | named by another container: form equipment |
| assets.equipment | sources | `equipment-count-discipline` | named by another container: source equipment-discipline-counts |
| assets.equipment | sources | `equipment-grid` | named by another container: page equipments |
| assets.equipment | sources | `equipment-children` | named by another container: page equipment-passport |
| assets.equipment | sources | `equipment-head` | named by another container: page equipment-passport |
| assets.equipment | sources | `equipment-readiness-rows` | named by another container: source equipment-readiness |
| assets.equipment | sources | `equipment-active-plans` | named by another container: source equipment-plan-counts |
| assets.equipment | sources | `equipment-plan-counts` | named by another container: source equipment-readiness |
| assets.equipment | sources | `equipment-readiness` | named by another container: source class-readiness, source cmms-readiness-equipment-grid, source cmms-readiness-totals |
| assets.equipment | sources | `cmms-readiness-totals` | named by another container: page cmms-readiness |
| assets.equipment | sources | `class-readiness` | named by another container: source cmms-readiness-classes |
| assets.equipment | actions | `equipment-classify` | named by another container: source equipment-classification-explanation |
| assets.equipment | actions | `equipment-assign-foundation` | named by another container: form equipment-assign-foundation |
| assets.equipment | actions | `equipment-edit` | named by another container: form equipment |
| assets.functional-location | sources | `functional-location-grid` | named by another container: page functional-locations |
| assets.functional-location | sources | `asset-location-options` | named by another container: form asset, form equipment, form equipment-assign-foundation and 1 more |
| assets.inspection | sources | `equipment-inspections` | named by another container: page equipment-passport |
| assets.instrument | sources | `instrument-grid` | named by another container: action instrument-export, page instruments |
| assets.instrument | sources | `instrument-counts` | named by another container: page instruments |
| assets.instrument | sources | `instrument-head` | named by another container: page instrument-passport |
| assets.instrument | sources | `equipment-instrument` | named by another container: page equipment-passport |
| assets.instrument | actions | `instrument-add-calibration` | named by another container: form instrument-add-calibration |
| assets.instrument | actions | `instrument-raise-work-request` | named by another container: page instrument-passport |
| assets.mechanical-equipment | sources | `mechanical-equipment-counts` | named by another container: page mechanical-equipments |
| assets.mechanical-equipment | sources | `mechanical-equipment-head` | named by another container: page mechanical-equipment-passport |
| assets.mechanical-equipment | sources | `equipment-mechanical` | named by another container: page equipment-passport |
| assets.rotating-equipment | sources | `mechanical-equipment-rotating` | named by another container: page mechanical-equipment-passport |
| assets.static-equipment | sources | `mechanical-equipment-static` | named by another container: page mechanical-equipment-passport |
| barcode.identity | sources | `barcode-rows` | named by another container: source barcode-labelled |
| barcode.identity | sources | `barcode-labelled` | named by another container: source barcode-active, source barcode-labels, source barcode-png and 2 more |
| barcode.identity | sources | `barcode-active` | named by another container: page equipment-passport, page material-item-details |
| barcode.identity | sources | `barcode-labels` | named by another container: source barcode-label-pdf, source barcode-label-sheet |
| barcode.identity | sources | `barcode-target-equipment` | named by another container: source barcode-target |
| barcode.identity | sources | `barcode-target-material` | named by another container: source barcode-target |
| barcode.identity | sources | `barcode-target-batch` | named by another container: source barcode-target |
| barcode.identity | sources | `barcode-target-warehouse` | named by another container: source barcode-target |
| barcode.identity | sources | `barcode-target-location` | named by another container: source barcode-target |
| barcode.identity | sources | `barcode-target` | named by another container: action barcode-generate |
| barcode.identity | sources | `barcode-asked` | named by another container: source barcode-resolution |
| barcode.identity | sources | `barcode-resolution` | named by another container: page barcode-scan, page barcode-verify, source barcode-resolve-json |
| barcode.identity | sources | `barcode-resolve-json` | named by another container: module/core/core.json |
| barcode.identity | sources | `barcode-svg` | named by another container: module/core/core.json, page equipment-passport, page material-item-details |
| barcode.identity | sources | `barcode-png` | named by another container: module/core/core.json |
| barcode.identity | sources | `barcode-label-pdf` | named by another container: action barcode-print, module/core/core.json, page barcodes |
| barcode.identity | sources | `barcode-label-sheet` | named by another container: action barcode-bulk-generate, module/core/core.json |
| barcode.identity | actions | `barcode-disable` | named by another container: form barcode-disable |
| barcode.identity | actions | `barcode-generate` | named by another container: form barcode-generate |
| barcode.identity | actions | `barcode-print` | named by another container: form barcode-print |
| barcode.identity | actions | `barcode-replace` | named by another container: form barcode-replace |
| barcode.identity | actions | `barcode-revoke` | named by another container: form barcode-revoke |
| core.avl-entry | sources | `avl-entries-grid` | named by another container: page avl |
| core.avl-version | sources | `avl-versions-grid` | named by another container: page avl, page avl-versions |
| core.bid | sources | `tender-bids` | named by another container: page tender-details |
| core.po-line | actions | `po-release-inspection` | named by another container: form po-release-inspection |
| core.procurement-communication | sources | `procurement-package-communications` | named by another container: page procurement-package-details |
| core.procurement-communication | sources | `tender-clarifications` | named by another container: page tender-details |
| core.procurement-package | sources | `procurement-package-detail` | named by another container: page procurement-package-details |
| core.procurement-package | sources | `procurement-package-stages` | named by another container: page procurement-package-details |
| core.procurement-package | sources | `procurement-package-mrs` | named by another container: page procurement-package-details |
| core.procurement-package | sources | `procurement-package-quotations` | named by another container: page procurement-package-details |
| core.procurement-package | sources | `procurement-package-tenders` | named by another container: page procurement-package-details |
| core.procurement-package | sources | `procurement-package-unlinked-mrs` | named by another container: form procurement-package-link-mr |
| core.procurement-package | actions | `procurement-package-advance` | named by another container: form procurement-package-advance |
| core.procurement-package | actions | `procurement-package-closeout` | named by another container: form procurement-package-closeout |
| core.procurement-package | actions | `procurement-package-link-mr` | named by another container: form procurement-package-link-mr |
| core.procurement-package | actions | `procurement-package-add-communication` | named by another container: form procurement-package-add-communication |
| core.procurement-package | actions | `procurement-package-respond` | named by another container: form procurement-package-respond |
| core.procurement-package | actions | `procurement-package-communication-status` | named by another container: form procurement-package-communication-status |
| core.procurement-package | actions | `procurement-package-approve` | named by another container: form procurement-package-approve |
| core.purchase-order | sources | `purchase-order-detail` | named by another container: page purchase-order-details |
| core.purchase-order | sources | `purchase-order-lines` | named by another container: page purchase-order-details |
| core.purchase-order | sources | `po-stock-material` | named by another container: action po-submit |
| core.purchase-order | sources | `po-requisitions` | named by another container: form po-add-lines, form po-create-from-mr |
| core.purchase-order | actions | `po-create-from-mr` | named by another container: form po-create-from-mr |
| core.purchase-order | actions | `po-add-lines` | named by another container: form po-add-lines |
| core.purchase-order | actions | `po-update-line` | named by another container: form po-update-line |
| core.purchase-order | actions | `po-remove-line` | named by another container: form po-remove-line |
| core.purchase-order | actions | `po-submit` | named by another container: form po-submit |
| core.purchase-order | actions | `po-route` | named by another container: form po-route |
| core.purchase-order | actions | `po-approve` | named by another container: form po-approve |
| core.purchase-order | actions | `po-reject` | named by another container: form po-reject |
| core.purchase-order | actions | `po-issue` | named by another container: form po-issue |
| core.staged-import-batch | sources | `avl-import-batches-grid` | named by another container: page avl-import-review, page avl-imports |
| core.staged-import-batch | sources | `staged-import-review-batch` | named by another container: page organization-import-review, page staged-import-review |
| core.staged-import-batch | actions | `equipment-import-row-include` | named by another container: page staged-import-review |
| core.staged-import-batch | actions | `equipment-import-row-exclude` | named by another container: page staged-import-review |
| core.staged-import-batch | actions | `equipment-scan-row-include` | named by another container: page staged-import-review |
| core.staged-import-batch | actions | `equipment-scan-row-exclude` | named by another container: page staged-import-review |
| core.staged-import-batch | actions | `fl-import-row-include` | named by another container: page staged-import-review |
| core.staged-import-batch | actions | `fl-import-row-exclude` | named by another container: page staged-import-review |
| core.staged-import-row | sources | `avl-import-rows-grid` | named by another container: page avl-import-review |
| core.staged-import-row | sources | `staged-import-group-counts` | named by another container: page organization-import-review |
| core.staged-import-row | sources | `staged-import-review-rows` | named by another container: page organization-import-review, page staged-import-review |
| core.staged-import-row | actions | `avl-import-row-exclude` | named by another container: page avl-import-review |
| core.staged-import-row | actions | `avl-import-row-include` | named by another container: page avl-import-review |
| core.staged-import-row | actions | `vdr-import-row-include` | named by another container: page staged-import-review |
| core.staged-import-row | actions | `vdr-import-row-exclude` | named by another container: page staged-import-review |
| core.staged-import-row | actions | `mdr-import-row-include` | named by another container: page staged-import-review |
| core.staged-import-row | actions | `mdr-import-row-exclude` | named by another container: page staged-import-review |
| core.staged-import-row | actions | `history-import-row-include` | named by another container: page staged-import-review |
| core.staged-import-row | actions | `history-import-row-exclude` | named by another container: page staged-import-review |
| core.staged-import-row | actions | `reading-import-row-include` | named by another container: page staged-import-review |
| core.staged-import-row | actions | `reading-import-row-exclude` | named by another container: page staged-import-review |
| core.staged-import-row | actions | `strategy-import-row-include` | named by another container: page staged-import-review |
| core.staged-import-row | actions | `strategy-import-row-exclude` | named by another container: page staged-import-review |
| core.staged-import-row | actions | `strategy-assignment-import-row-include` | named by another container: page staged-import-review |
| core.staged-import-row | actions | `strategy-assignment-import-row-exclude` | named by another container: page staged-import-review |
| core.tender-invitation-dispatch | sources | `tender-invitation-log` | named by another container: page tender-details |
| core.tender-invitation-dispatch | actions | `tender-send-invitations` | named by another container: form tender-send-invitations |
| core.tender | sources | `tender-head` | named by another container: page tender-details |
| core.tender | actions | `tender-invite-vendor` | named by another container: form tender-invite-vendor |
| core.tender | actions | `tender-open-for-bidding` | named by another container: form tender-open-for-bidding |
| core.tender | actions | `tender-close-bidding` | named by another container: form tender-close-bidding |
| core.tender | actions | `tender-submit-bid` | named by another container: form tender-submit-bid |
| core.tender | actions | `tender-record-evaluation` | named by another container: form tender-record-evaluation |
| core.tender | actions | `tender-request-negotiation` | named by another container: form tender-request-negotiation |
| core.tender | actions | `tender-approve-negotiation` | named by another container: form tender-approve-negotiation |
| core.tender | actions | `tender-select-winner` | named by another container: form tender-select-winner |
| core.tender | actions | `tender-create-contract` | named by another container: form tender-create-contract |
| core.tender | actions | `tender-raise-clarification` | named by another container: form tender-raise-clarification |
| core.tender | actions | `tender-respond-clarification` | named by another container: form tender-respond-clarification |
| core.vendor-qualification | sources | `vendor-qualification-history` | named by another container: page vendor-details |
| core.vendor | actions | `vendor-qualification` | named by another container: form vendor-qualification |
| corp-strategy.action-step | sources | `corp-strategy-action-progress` | named by another container: model/core/corp-strategy.action-step.json, page corp-strategy-action-progress |
| corp-strategy.action | sources | `corp-strategy-action-grid` | named by another container: page corp-strategy-action, page corp-strategy-action-details, page corp-strategy-micro-objective-details |
| corp-strategy.ca-level | sources | `corp-strategy-ca-level-options` | named by another container: form corp-strategy-corrective-action |
| corp-strategy.change-status | sources | `corp-strategy-change-status-options` | named by another container: form corp-strategy-macro-strategy, form corp-strategy-unit-strategy |
| corp-strategy.component-type | sources | `corp-strategy-component-type-options` | named by another container: form corp-strategy-action-component |
| corp-strategy.corrective-action | sources | `corp-strategy-total-corrective-actions` | named by another container: page corp-strategy-dashboard |
| corp-strategy.cost-type | sources | `corp-strategy-cost-type-options` | named by another container: form corp-strategy-action-cost |
| corp-strategy.cycle | sources | `corp-strategy-cycle-grid` | named by another container: page corp-strategy-cycle, page corp-strategy-cycle-details |
| corp-strategy.direction | sources | `corp-strategy-direction-options` | named by another container: form corp-strategy-micro-objective, form corp-strategy-objective |
| corp-strategy.factor-side | sources | `corp-strategy-factor-side-options` | named by another container: form corp-strategy-factor |
| corp-strategy.factor | sources | `corp-strategy-factor-grid` | named by another container: page corp-strategy-cycle-details, page corp-strategy-factor, page corp-strategy-factor-details |
| corp-strategy.governance-body | sources | `corp-strategy-governance-body-options` | named by another container: form corp-strategy-body-meeting, form corp-strategy-body-member |
| corp-strategy.horizon | sources | `corp-strategy-horizon-options` | named by another container: form corp-strategy-unit-strategy |
| corp-strategy.macro-goal | sources | `corp-strategy-macro-goal-grid` | named by another container: page corp-strategy-macro-goal, page corp-strategy-macro-goal-details |
| corp-strategy.macro-strategy | sources | `corp-strategy-macro-strategy-grid` | named by another container: page corp-strategy-factor-details, page corp-strategy-macro-goal-details, page corp-strategy-macro-strategy and 1 more |
| corp-strategy.macro-strategy | sources | `corp-strategy-macro-strategy-workflow` | named by another container: page corp-strategy-macro-strategy-details |
| corp-strategy.measurement | sources | `corp-strategy-achievement-by-indicator` | named by another container: page corp-strategy-dashboard |
| corp-strategy.measurement | sources | `corp-strategy-measurement-grid` | named by another container: page corp-strategy-measurement, page corp-strategy-measurement-details, page corp-strategy-micro-objective-details and 1 more |
| corp-strategy.micro-objective | sources | `corp-strategy-micro-objective-grid` | named by another container: page corp-strategy-micro-objective, page corp-strategy-micro-objective-details, page corp-strategy-unit-strategy-details |
| corp-strategy.objective | sources | `corp-strategy-map-objectives` | named by another container: page corp-strategy-map |
| corp-strategy.objective | sources | `corp-strategy-objective-grid` | named by another container: page corp-strategy-macro-strategy-details, page corp-strategy-objective, page corp-strategy-objective-details |
| corp-strategy.objective | sources | `corp-strategy-objective-workflow` | named by another container: page corp-strategy-objective-details |
| corp-strategy.objective | sources | `corp-strategy-total-objectives` | named by another container: page corp-strategy-dashboard |
| corp-strategy.objective | sources | `corp-strategy-weight-by-objective` | named by another container: page corp-strategy-dashboard |
| corp-strategy.period | sources | `corp-strategy-period-options` | named by another container: form corp-strategy-micro-objective, form corp-strategy-stakeholder-item |
| corp-strategy.perspective | sources | `corp-strategy-perspective-options` | named by another container: form corp-strategy-factor, form corp-strategy-macro-goal, form corp-strategy-macro-strategy and 2 more |
| corp-strategy.respondent-group | sources | `corp-strategy-respondent-group-options` | named by another container: form corp-strategy-survey-response |
| corp-strategy.risk-notice | sources | `corp-strategy-notice-matrix` | named by another container: page corp-strategy-dashboard |
| corp-strategy.risk-notice | sources | `corp-strategy-total-mandatory-notices` | named by another container: page corp-strategy-dashboard |
| corp-strategy.stakeholder-group | sources | `corp-strategy-stakeholder-group-options` | named by another container: form corp-strategy-stakeholder |
| corp-strategy.stakeholder-item-type | sources | `corp-strategy-stakeholder-item-type-options` | named by another container: form corp-strategy-stakeholder-item |
| corp-strategy.stakeholder | sources | `corp-strategy-stakeholder-grid` | named by another container: action corp-strategy-stakeholder-export, page corp-strategy-stakeholder, page corp-strategy-stakeholder-details |
| corp-strategy.strategy-type | sources | `corp-strategy-strategy-type-options` | named by another container: form corp-strategy-macro-strategy, form corp-strategy-unit-strategy |
| corp-strategy.swot-type | sources | `corp-strategy-swot-type-options` | named by another container: form corp-strategy-factor |
| corp-strategy.trend | sources | `corp-strategy-trend-options` | named by another container: form corp-strategy-stakeholder-review |
| corp-strategy.unit-strategy | sources | `corp-strategy-unit-strategy-grid` | named by another container: page corp-strategy-factor-details, page corp-strategy-macro-strategy-details, page corp-strategy-unit-strategy and 1 more |
| corp-strategy.unit-strategy | sources | `corp-strategy-unit-strategy-workflow` | named by another container: page corp-strategy-unit-strategy-details |
| correspondence.contact-group | sources | `letter-compose-groups-opts` | named by another container: form letter-compose |
| correspondence.contact-group | sources | `letter-compose-parties-opts` | named by another container: form cartable-group-create, form dcc-register-incoming, form letter-compose |
| correspondence.letter-approval-step | sources | `letter-steps` | named by another container: page letter-details, source letter-history-audit |
| correspondence.letter-attachment | sources | `letter-attachments` | named by another container: page letter-details |
| correspondence.letter-recipient | sources | `letter-recipients` | named by another container: page letter-details |
| correspondence.letter-recipient | sources | `letter-events-recipients` | named by another container: source letter-history-audit, source letter-timeline |
| correspondence.letter-recipient | sources | `letter-report-people-letters` | named by another container: source letter-report-subordinates |
| correspondence.letter-referral | sources | `letter-referrals` | named by another container: page letter-details |
| correspondence.letter-referral | sources | `letter-events-referrals` | named by another container: source letter-history-audit, source letter-timeline |
| correspondence.letter-referral | sources | `letter-dashboard-referrals` | named by another container: source letter-dashboard |
| correspondence.letter-referral | sources | `letter-report-referrals` | named by another container: source letter-report |
| correspondence.letter-referral | sources | `letter-report-people-referrals` | named by another container: source letter-report-subordinates |
| correspondence.letter-referral | sources | `report-correspondence-referrals` | named by another container: source report-correspondence-grid |
| correspondence.letter-review | sources | `letter-reviews` | named by another container: page letter-details, source letter-history-audit |
| correspondence.letter-tag | sources | `letter-tags` | named by another container: page letter-details, page letter-tags |
| correspondence.letter-tag | sources | `report-correspondence-top-tags-counts` | named by another container: source report-correspondence-top-tags |
| correspondence.letter-tag | sources | `report-correspondence-top-tags` | named by another container: page report-correspondence |
| correspondence.letter-template | sources | `letter-compose-templates-opts` | named by another container: form letter-compose, form letter-register-incoming |
| correspondence.letter-version | sources | `letter-history-versions` | named by another container: page letter-history, source letter-history-audit |
| correspondence.letter-view | sources | `letter-history-viewed` | named by another container: page letter-history, source letter-history-audit |
| correspondence.letter | sources | `letter-head` | named by another container: page letter-details |
| correspondence.letter | sources | `letter-head-actions` | named by another container: page letter-details |
| correspondence.letter | sources | `letter-conversation` | named by another container: page letter-details |
| correspondence.letter | sources | `letter-history-head` | named by another container: action letter-compliance-csv, page letter-history, source letter-history-audit |
| correspondence.letter | sources | `letter-events` | named by another container: source letter-history-audit, source letter-timeline |
| correspondence.letter | sources | `letter-events-response` | named by another container: source letter-timeline |
| correspondence.letter | sources | `letter-events-audit` | named by another container: source letter-history-audit |
| correspondence.letter | sources | `letter-timeline` | named by another container: page letter-details |
| correspondence.letter | sources | `letter-history-audit` | named by another container: action letter-compliance-csv, page letter-history |
| correspondence.letter | sources | `letter-list` | named by another container: action letter-export-csv, action letter-export-xlsx, page letters |
| correspondence.letter | sources | `letter-counts` | named by another container: page letters |
| correspondence.letter | sources | `letter-my-referrals` | named by another container: page letter-my-referrals |
| correspondence.letter | sources | `letter-print` | named by another container: source letter-pdf |
| correspondence.letter | sources | `report-correspondence-letters` | named by another container: source report-correspondence-grid |
| correspondence.letter | sources | `report-correspondence-grid` | named by another container: page report-correspondence |
| correspondence.letter | sources | `report-correspondence-months` | named by another container: source report-correspondence-chart-volume-by-month |
| correspondence.letter | sources | `report-correspondence-volume` | named by another container: source report-correspondence-chart-volume-by-month |
| correspondence.letter | sources | `report-correspondence-chart-volume-by-month` | named by another container: page report-correspondence |
| correspondence.letter | sources | `report-correspondence-chart-by-status-counts` | named by another container: source report-correspondence-chart-by-status |
| correspondence.letter | sources | `report-correspondence-chart-by-status` | named by another container: page report-correspondence |
| correspondence.letter | sources | `report-correspondence-chart-by-discipline-counts` | named by another container: source report-correspondence-chart-by-discipline |
| correspondence.letter | sources | `report-correspondence-chart-by-discipline` | named by another container: page report-correspondence |
| correspondence.letter | sources | `report-correspondence-top-senders-counts` | named by another container: source report-correspondence-top-senders |
| correspondence.letter | sources | `report-correspondence-top-senders` | named by another container: page report-correspondence |
| correspondence.letter | sources | `letter-compose-user` | named by another container: source letter-compose-form, source letter-incoming-form |
| correspondence.letter | sources | `letter-compose-own` | named by another container: source letter-compose-start |
| correspondence.letter | sources | `letter-compose-parent` | named by another container: source letter-compose-start |
| correspondence.letter | sources | `letter-compose-template` | named by another container: source letter-compose-form, source letter-incoming-form |
| correspondence.letter | sources | `letter-compose-blind` | named by another container: source letter-compose-form |
| correspondence.letter | sources | `letter-compose-other-people` | named by another container: source letter-compose-others |
| correspondence.letter | sources | `letter-compose-others` | named by another container: source letter-compose-form |
| correspondence.letter | sources | `letter-compose-above` | named by another container: source letter-compose-thread |
| correspondence.letter | sources | `letter-compose-thread` | named by another container: source letter-compose-form |
| correspondence.letter | sources | `letter-compose-start` | named by another container: source letter-compose-form |
| correspondence.letter | sources | `letter-compose-form` | named by another container: form letter-compose |
| correspondence.letter | sources | `letter-incoming-form` | named by another container: form letter-register-incoming |
| correspondence.letter | sources | `dcc-unlinked-count` | named by another container: source dcc-counts |
| correspondence.letter | sources | `dcc-unlinked` | named by another container: page dcc |
| correspondence.letter | sources | `dcc-recent` | named by another container: page dcc |
| correspondence.letter | sources | `dcc-party-thread-items` | named by another container: form dcc-register-incoming |
| correspondence.letter | actions | `letter-register-incoming` | named by another container: form letter-register-incoming |
| correspondence.letter | actions | `letter-seen` | named by another container: source letter-head |
| correspondence.letter | actions | `letter-export-xlsx` | named by another container: module/core/core.json, page letters |
| correspondence.letter | actions | `letter-export-csv` | named by another container: page letters |
| correspondence.letter | actions | `letter-submit-review` | named by another container: action letter-bulk, page letter-details |
| correspondence.letter | actions | `letter-approve` | named by another container: page letter-details |
| correspondence.letter | actions | `letter-return-revision` | named by another container: form letter-return-revision |
| correspondence.letter | actions | `letter-reject` | named by another container: form letter-reject |
| correspondence.letter | actions | `letter-issue` | named by another container: page letter-details |
| correspondence.letter | actions | `letter-close` | named by another container: page letter-details |
| correspondence.letter | actions | `letter-send` | named by another container: page letter-details |
| correspondence.letter | actions | `letter-archive` | named by another container: page letter-details |
| correspondence.letter | actions | `letter-save-draft` | no definition names it |
| correspondence.letter | actions | `letter-resubmit` | kept: the only action that runs the flow step resubmit of a returned letter; the letter page has no button for it |
| correspondence.letter | actions | `letter-sign` | named by another container: form letter-sign |
| correspondence.letter | actions | `letter-response-due` | named by another container: form letter-response-due |
| correspondence.letter | actions | `letter-discard` | named by another container: page letter-details |
| correspondence.letter | actions | `letter-toggle-star` | no definition names it |
| correspondence.letter | actions | `letter-row-star` | named by another container: page letters |
| correspondence.letter | actions | `letter-add-recipient` | named by another container: form letter-add-recipient |
| correspondence.letter | actions | `letter-mark-recipient-read` | named by another container: page letter-details |
| correspondence.letter | actions | `letter-mark-referral-read` | named by another container: page letter-details |
| correspondence.letter | actions | `letter-complete-referral` | named by another container: form letter-complete-referral |
| correspondence.letter | actions | `letter-refer` | named by another container: form letter-refer |
| correspondence.letter | actions | `letter-attach-tag` | named by another container: form letter-attach-tag |
| correspondence.letter | actions | `letter-detach-tag` | named by another container: form letter-detach-tag |
| correspondence.letter | actions | `letter-upload-attachment` | named by another container: form letter-upload-attachment |
| correspondence.letter | actions | `letter-remove-attachment` | named by another container: page letter-details |
| correspondence.letter | actions | `letter-reassign-approver` | named by another container: form letter-reassign-approver |
| correspondence.letter | actions | `letter-one-star` | named by another container: action letter-bulk |
| correspondence.letter | actions | `letter-one-unstar` | named by another container: action letter-bulk |
| correspondence.letter | actions | `letter-one-discontinue` | named by another container: action letter-bulk |
| correspondence.letter | actions | `letter-one-trash` | named by another container: action letter-bulk |
| correspondence.letter | actions | `letter-one-restore` | named by another container: action letter-bulk |
| correspondence.letter | actions | `letter-one-purge` | named by another container: action letter-bulk |
| correspondence.letter | actions | `letter-one-archive-me` | named by another container: action letter-bulk |
| correspondence.letter | actions | `letter-one-unarchive-me` | named by another container: action letter-bulk |
| correspondence.letter | actions | `letter-one-read` | named by another container: action letter-bulk |
| correspondence.letter | actions | `letter-one-unread` | named by another container: action letter-bulk |
| correspondence.letter | actions | `letter-one-tag` | named by another container: action letter-bulk |
| correspondence.letter | actions | `letter-one-untag` | named by another container: action letter-bulk |
| correspondence.letter | actions | `letter-row-trash` | named by another container: page letters |
| correspondence.letter | actions | `letter-row-archive-me` | named by another container: page letters |
| correspondence.letter | actions | `letter-row-read` | named by another container: page letters |
| correspondence.letter | actions | `letter-empty-trash` | kept: the empty trash button of the letter list is missing |
| correspondence.letter | actions | `letter-bulk` | named by another container: form letter-bulk-archive, page letters |
| correspondence.letter | actions | `letter-compose-check` | named by another container: action letter-compose-preview, action letter-compose-save, action letter-compose-submit |
| correspondence.letter | actions | `letter-compose-store` | named by another container: action letter-compose-preview, action letter-compose-save, action letter-compose-submit |
| correspondence.letter | actions | `letter-compose-save` | named by another container: form letter-compose |
| correspondence.letter | actions | `letter-compose-preview` | named by another container: form letter-compose |
| correspondence.letter | actions | `letter-compose-submit` | named by another container: form letter-compose |
| correspondence.letter | actions | `letter-editor-image` | named by another container: form letter-compose, form letter-register-incoming, form letter-template |
| correspondence.tag | sources | `cartable-tag-list` | named by another container: page letter-tags, page letters |
| correspondence.tag | sources | `cartable-tag-options` | named by another container: form cartable-rule-edit, form cartable-tag-edit |
| correspondence.tag | actions | `cartable-tag-delete` | named by another container: page letter-tags |
| documents.idc-referral | sources | `eng-doc-idc` | named by another container: page eng-doc-details |
| documents.import-step | sources | `document-history-old` | named by another container: source document-history |
| documents.item | sources | `equipment-documents` | named by another container: page equipment-passport |
| documents.item | sources | `eng-docs-list` | named by another container: action eng-docs-export, page eng-docs |
| documents.item | sources | `document-register-list` | named by another container: action document-register-export, page document-register |
| documents.item | sources | `document-register-selected` | named by another container: action document-register-export-selected |
| documents.item | sources | `eng-docs-counts` | named by another container: page eng-docs |
| documents.item | sources | `document-register-projects` | named by another container: page document-register |
| documents.item | sources | `document-register-discipline-rows` | named by another container: source document-register-disciplines |
| documents.item | sources | `document-register-disciplines` | named by another container: page document-register |
| documents.item | sources | `document-register-status-rows` | named by another container: source document-register-statuses |
| documents.item | sources | `document-register-statuses` | named by another container: page document-register |
| documents.item | sources | `eng-doc-edit-row` | named by another container: form eng-doc-edit |
| documents.item | sources | `document-revisions-documents-filter` | named by another container: page document-revisions |
| documents.item | sources | `eng-doc-head` | named by another container: page eng-doc-details |
| documents.item | sources | `eng-doc-status` | named by another container: source eng-doc-stages |
| documents.item | sources | `eng-doc-stages` | named by another container: page eng-doc-details |
| documents.item | sources | `eng-doc-history` | named by another container: page eng-doc-details |
| documents.item | sources | `eng-doc-history-steps` | named by another container: source eng-doc-history |
| documents.item | sources | `eng-doc-history-answers` | named by another container: source eng-doc-history |
| documents.item | sources | `eng-doc-submit-disciplines-opts` | named by another container: form eng-doc-submit |
| documents.item | sources | `document-pending` | named by another container: page document-workflow |
| documents.item | sources | `document-history-steps` | named by another container: source document-history |
| documents.item | sources | `document-history` | named by another container: page document-workflow |
| documents.item | sources | `eng-doc-outcomes-steps` | named by another container: source eng-doc-outcomes |
| documents.item | sources | `eng-doc-outcomes` | named by another container: source eng-dash-quality |
| documents.item | actions | `eng-doc-create` | named by another container: form eng-doc-create |
| documents.item | actions | `eng-doc-edit` | named by another container: form eng-doc-edit |
| documents.item | actions | `eng-doc-delete` | named by another container: form eng-doc-delete |
| documents.item | actions | `eng-doc-freeze` | named by another container: form eng-doc-freeze |
| documents.item | actions | `eng-doc-unfreeze` | named by another container: form eng-doc-unfreeze |
| documents.item | actions | `eng-docs-export` | named by another container: module/core/core.json, page eng-docs |
| documents.item | actions | `document-register-export` | named by another container: module/core/core.json, page document-register |
| documents.item | actions | `document-register-export-selected` | named by another container: page document-register |
| documents.item | actions | `eng-doc-check` | named by another container: page eng-doc-details |
| documents.item | actions | `eng-doc-approve` | named by another container: page eng-doc-details |
| documents.item | actions | `eng-doc-reject` | named by another container: page eng-doc-details |
| documents.item | actions | `document-check` | named by another container: page document-workflow |
| documents.item | actions | `document-approve` | named by another container: page document-workflow |
| documents.item | actions | `document-reject` | named by another container: page document-workflow |
| documents.item | actions | `eng-doc-submit` | named by another container: form eng-doc-submit |
| documents.item | actions | `eng-doc-revise-resubmit` | named by another container: form eng-doc-revise-resubmit |
| documents.item | actions | `eng-doc-idc-respond` | named by another container: form eng-doc-idc-approve, form eng-doc-idc-comment, form eng-doc-idc-reject |
| documents.item | actions | `eng-doc-issue` | named by another container: form eng-doc-issue |
| documents.item | actions | `eng-doc-client-response` | named by another container: form eng-doc-client-response |
| documents.mdb | sources | `mdb-equipment-options` | named by another container: form mdb-create, form vdr-create |
| documents.mdb | sources | `mdb-vendor-options` | named by another container: form mdb-create, form vdr-create |
| documents.revision | sources | `eng-doc-revisions` | named by another container: page eng-doc-details |
| documents.revision | sources | `eng-doc-form-revisions-opts` | named by another container: form eng-doc-upload-attachment |
| documents.revision | sources | `document-revisions` | named by another container: page document-revisions |
| documents.revision | actions | `eng-doc-create-revision` | named by another container: form eng-doc-create-revision |
| documents.technical-query | sources | `equipment-tqs` | named by another container: page equipment-passport, source relationship-tqs |
| documents.transmittal-item | sources | `transmittal-items` | named by another container: page transmittal-details |
| documents.transmittal-item | sources | `document-transmittals` | named by another container: page eng-doc-details |
| documents.transmittal-recipient | sources | `transmittal-recipients` | named by another container: page transmittal-details |
| erm.action-state | sources | `erm-action-state-options` | named by another container: form erm-action, form erm-initiative |
| erm.action | sources | `erm-actions-by-state` | named by another container: page erm-dashboard |
| erm.action | sources | `erm-actions-by-unit` | named by another container: page erm-dashboard |
| erm.action | sources | `erm-total-actions-open` | named by another container: page erm-dashboard |
| erm.appetite-level | sources | `erm-appetite-level-options` | named by another container: form erm-appetite |
| erm.assessment-kind | sources | `erm-assessment-kind-options` | named by another container: form erm-assessment |
| erm.audit-kind | sources | `erm-audit-kind-options` | named by another container: form erm-audit |
| erm.audit | sources | `erm-audit-grid` | named by another container: page erm-audit, page erm-audit-details |
| erm.body | sources | `erm-body-grid` | named by another container: page erm-body, page erm-body-details |
| erm.control-type | sources | `erm-control-type-options` | named by another container: form erm-control |
| erm.declaration-result | sources | `erm-declaration-result-options` | named by another container: form erm-programme |
| erm.dimension | sources | `erm-dimension-options` | named by another container: form erm-initiative |
| erm.direction | sources | `erm-direction-options` | named by another container: form erm-kri |
| erm.entry-type | sources | `erm-entry-type-options` | named by another container: form erm-entry, form erm-report-line |
| erm.entry | sources | `erm-by-level` | named by another container: page erm-dashboard |
| erm.entry | sources | `erm-by-strategy` | named by another container: page erm-dashboard |
| erm.entry | sources | `erm-by-type` | named by another container: page erm-dashboard |
| erm.entry | sources | `erm-by-unit` | named by another container: page erm-dashboard |
| erm.entry | sources | `erm-entry-grid` | named by another container: action erm-entry-export, page erm-entry, page erm-entry-details |
| erm.entry | sources | `erm-matrix` | named by another container: page erm-dashboard |
| erm.entry | sources | `erm-matrix-opportunity` | named by another container: page erm-dashboard |
| erm.entry | sources | `erm-total-entries` | named by another container: page erm-dashboard |
| erm.entry | sources | `erm-total-high` | named by another container: page erm-dashboard |
| erm.event | sources | `erm-events-by-risk` | named by another container: page erm-dashboard |
| erm.event | sources | `erm-total-events` | named by another container: page erm-dashboard |
| erm.finding-class | sources | `erm-finding-class-options` | named by another container: form erm-finding |
| erm.kri | sources | `erm-kri-grid` | named by another container: page erm-entry-details, page erm-kri, page erm-kri-details |
| erm.level | sources | `erm-level-options` | named by another container: form erm-entry, form erm-programme, form erm-report-line |
| erm.origin | sources | `erm-origin-options` | named by another container: form erm-entry |
| erm.period | sources | `erm-period-options` | named by another container: form erm-kri |
| erm.report-validity | sources | `erm-report-validity-options` | named by another container: form erm-report |
| erm.report | sources | `erm-report-grid` | named by another container: page erm-report, page erm-report-details |
| erm.strategy | sources | `erm-strategy-options` | named by another container: form erm-entry, form erm-report-line |
| help.article | sources | `help-article-row` | kept: the article page has no record binding to it |
| help.article | sources | `help-context` | named by another container: module/core/help.json |
| help.category | sources | `help-categories` | named by another container: page help |
| indicators.indicator | sources | `indicators.indicator.by-process` | named by another container: screen/core/indicators.dashboard.json |
| indicators.indicator | sources | `indicators.indicator.total` | named by another container: screen/core/indicators.dashboard.json |
| indicators.value | sources | `indicators.value.by-period` | named by another container: screen/core/indicators.dashboard.json |
| indicators.value | sources | `indicators.value.total` | named by another container: screen/core/indicators.dashboard.json |
| indicators.value | sources | `indicators.value.trend` | named by another container: screen/core/indicators.indicator.detail.json |
| km.bank-item | sources | `km-total-bank` | named by another container: page km-dashboard |
| km.critical-item | sources | `km-critical-by-priority` | named by another container: page km-dashboard |
| km.critical-item | sources | `km-critical-by-unit` | named by another container: page km-dashboard |
| km.critical-item | sources | `km-total-critical` | named by another container: page km-dashboard |
| km.exit-item | sources | `km-exit-item-grid` | named by another container: page km-key-employee-view |
| km.exit-item | actions | `km-exit-item-toggle` | no definition names it |
| km.interview-answer | sources | `km-interview-answer-grid` | named by another container: page km-interview-view |
| km.interview-answer | actions | `km-interview-answer-toggle` | no definition names it |
| km.interview | sources | `km-interview-workflow` | named by another container: page km-interview-view |
| km.interview | actions | `km-interview-edit` | named by another container: form km-interview |
| km.key-employee | sources | `km-transfer-by-status` | named by another container: page km-dashboard |
| km.key-knowledge | sources | `km-key-knowledge-grid` | named by another container: page km-key-employee-view |
| km.key-knowledge | actions | `km-key-knowledge-toggle` | no definition names it |
| km.lesson-score | sources | `km-lesson-score-grid` | named by another container: page km-lesson-view |
| km.lesson-score | actions | `km-lesson-score-toggle` | no definition names it |
| km.lesson | sources | `km-lesson-workflow` | named by another container: page km-lesson-view |
| km.lesson | sources | `km-lessons-by-status` | named by another container: page km-dashboard |
| km.lesson | sources | `km-total-lessons` | named by another container: page km-dashboard |
| km.lesson | actions | `km-lesson-edit` | named by another container: form km-lesson |
| km.round | actions | `km-round-edit` | named by another container: form km-round |
| km.suggestion-score | sources | `km-suggestion-score-grid` | named by another container: page km-suggestion-view |
| km.suggestion-score | actions | `km-suggestion-score-toggle` | no definition names it |
| km.suggestion | sources | `km-suggestion-workflow` | named by another container: page km-suggestion-view |
| km.suggestion | sources | `km-suggestions-by-status` | named by another container: page km-dashboard |
| km.suggestion | sources | `km-total-suggestions` | named by another container: page km-dashboard |
| km.suggestion | actions | `km-suggestion-edit` | named by another container: form km-suggestion |
| km.transfer-step | sources | `km-transfer-step-grid` | named by another container: page km-transfer-plan-view |
| km.transfer-step | actions | `km-transfer-step-toggle` | no definition names it |
| maintenance.strategy-assignment | sources | `strategy-target` | named by another container: source strategy-assign-plan, source strategy-tag-fit |
| maintenance.strategy-assignment | sources | `strategy-usable` | named by another container: source strategy-strategies-opts |
| maintenance.strategy-assignment | sources | `strategy-usable-codes` | named by another container: model/core/maintenance.strategy-assignment.json |
| maintenance.strategy-assignment | sources | `strategy-active-assignments` | named by another container: source strategy-tag-fit |
| maintenance.strategy-assignment | sources | `strategy-equipment` | named by another container: source strategy-tag-fit |
| maintenance.strategy-assignment | sources | `strategy-places` | named by another container: source strategy-candidates |
| maintenance.strategy-assignment | sources | `strategy-disciplines` | named by another container: source strategy-candidates |
| maintenance.strategy-assignment | sources | `strategy-tag-fit` | named by another container: model/core/maintenance.strategy-assignment.json, source strategy-assign-plan, source strategy-candidates |
| maintenance.strategy-assignment | sources | `strategy-assign-plan` | named by another container: action strategy-assign |
| maintenance.strategy-assignment | actions | `strategy-assign` | named by another container: form strategy-assign |
| maturity.row | sources | `maturity.row.level-mix` | named by another container: screen/core/maturity.assessment.detail.json |
| moc.change | sources | `equipment-mocs` | named by another container: page equipment-passport, source relationship-mocs |
| organization.assignment | sources | `organization-issue-assignment-expired` | named by another container: source organization-issues-rows |
| organization.assignment | sources | `organization-issue-assignment-early` | named by another container: source organization-issues-rows |
| organization.assignment | sources | `organization-issue-holder-inactive` | named by another container: source organization-issues-rows |
| organization.assignment | sources | `organization-issue-primary-inactive` | named by another container: source organization-issues-rows |
| organization.assignment | sources | `team-assignment-history-base` | named by another container: source team-assignment-history |
| organization.assignment | sources | `team-assignment-history` | named by another container: page team-details |
| organization.assignment | sources | `employee-primary-position` | named by another container: source employee-profile |
| organization.assignment | actions | `team-position-assign` | named by another container: form team-position-assign |
| organization.assignment | actions | `team-position-vacate` | named by another container: page team-details |
| organization.assignment | actions | `team-position-move-employee` | named by another container: form team-position-move-employee |
| organization.crew-member | sources | `crew-members` | named by another container: page crews |
| organization.crew | sources | `crew-list` | named by another container: page crews |
| organization.crew | actions | `work-order-create-crew` | named by another container: form work-order-create-crew |
| organization.employee-certification | sources | `employee-certifications` | named by another container: page employee-details |
| organization.employee-certification | actions | `employee-certification-remove` | named by another container: page employee-details |
| organization.employee-labor-rate | sources | `employee-labor-rates` | named by another container: page employee-details |
| organization.employee-qualification | sources | `employee-qualifications` | named by another container: page employee-details |
| organization.employee-qualification | actions | `employee-qualification-remove` | named by another container: page employee-details |
| organization.employee-skill | sources | `employee-skills` | named by another container: page employee-details |
| organization.employee-skill | actions | `employee-skill-remove` | named by another container: page employee-details |
| organization.employee | sources | `organization-issue-no-primary` | named by another container: source organization-issues-rows |
| organization.employee | sources | `organization-readiness-employees-rows` | kept: four figures of organization-issues and organization-readiness are asked from organization-readiness-rows, which does not have them |
| organization.employee | sources | `employees-grid-base` | named by another container: action employee-export, model/core/organization.position.json, source employees-grid |
| organization.employee | sources | `employees-grid` | named by another container: page employees |
| organization.employee | sources | `employee-profile-base` | named by another container: source employee-profile |
| organization.employee | sources | `employee-profile` | named by another container: page employee-details |
| organization.employee | sources | `employee-account` | named by another container: source employee-profile |
| organization.employee | actions | `employee-position` | named by another container: form employee-position |
| organization.employee | actions | `employee-toggle-active` | named by another container: page employees |
| organization.employee | actions | `employee-export` | named by another container: page employees |
| organization.maintenance-group | sources | `team-chart-groups` | named by another container: source team-organization-tree |
| organization.maintenance-group | sources | `team-chart-discipline-rows` | named by another container: source team-chart-discipline-list |
| organization.maintenance-group | sources | `team-chart-discipline-list` | named by another container: source team-chart-disciplines |
| organization.position | sources | `organization-issue-self-parent` | named by another container: source organization-issues-rows |
| organization.position | sources | `organization-issue-cycle` | named by another container: source organization-issues-rows |
| organization.position | sources | `organization-issue-parent-inactive` | named by another container: source organization-issues-rows |
| organization.position | sources | `organization-issue-parent-vacant` | named by another container: source organization-issues-rows |
| organization.position | sources | `organization-issue-no-department` | named by another container: source organization-issues-rows |
| organization.position | sources | `organization-issue-department-inactive` | named by another container: source organization-issues-rows |
| organization.position | sources | `organization-issue-root` | named by another container: source organization-issues-rows |
| organization.position | sources | `organization-positions-base` | named by another container: model/core/organization.position.json, source organization-positions-rows |
| organization.position | sources | `organization-positions-rows` | named by another container: page organization-positions |
| organization.position | sources | `organization-issues-rows` | named by another container: page organization-issues, source organization-positions-base |
| organization.position | sources | `organization-chart-rows` | named by another container: page organization-chart |
| organization.position | sources | `organization-positions-options` | named by another container: form organization-position, form organization-position-hierarchy, form users |
| organization.position | sources | `team-positions-base` | named by another container: source team-positions |
| organization.position | sources | `team-positions` | named by another container: page team-details |
| organization.position | sources | `team-chart-positions` | named by another container: source team-organization-tree |
| organization.position | sources | `team-vacant-position-rows` | named by another container: source team-vacant-positions |
| organization.position | sources | `team-vacant-positions` | named by another container: form team-position-move-employee |
| organization.position | sources | `employee-vacant-positions` | named by another container: form employee, form employee-position |
| organization.position | sources | `employee-manager-positions` | named by another container: source employee-profile |
| organization.position | actions | `organization-position-activate` | named by another container: page organization-positions |
| organization.position | actions | `organization-position-deactivate` | named by another container: page organization-positions |
| organization.position | actions | `team-position-create` | named by another container: form team-position-create |
| organization.position | actions | `team-position-update` | named by another container: form team-position-update |
| organization.position | actions | `team-position-move` | named by another container: form team-position-move |
| organization.position | actions | `team-position-deactivate` | named by another container: page team-details |
| organization.team-member | sources | `team-members` | named by another container: page team-details |
| organization.team-member | sources | `team-member-choices` | named by another container: source team-members-of |
| organization.team-member | sources | `employee-team-history-base` | named by another container: source employee-profile, source employee-team-history |
| organization.team-member | sources | `employee-team-history` | named by another container: page employee-details |
| organization.team-member | actions | `team-member-remove` | named by another container: page team-details |
| organization.team | sources | `team-list-base` | named by another container: source teams-grid |
| organization.team | sources | `teams-grid` | named by another container: page teams |
| organization.team | sources | `team-profile` | named by another container: page team-details |
| organization.team | sources | `team-sub-nodes-base` | named by another container: source team-sub-nodes |
| organization.team | sources | `team-sub-nodes` | named by another container: page team-details |
| organization.team | sources | `team-chart-teams` | named by another container: source team-organization-tree |
| organization.team | actions | `team-create` | named by another container: form team-create |
| organization.team | actions | `team-sub-create` | named by another container: form team-sub-create |
| organization.team | actions | `team-node-move` | named by another container: form team-node-move |
| organization.team | actions | `team-node-deactivate` | named by another container: page team-details |
| part-catalogue.settings | sources | `pc-admin-settings` | named by another container: page pc-admin |
| permits.gas-test | sources | `permit-gas-tests` | named by another container: page permit-details |
| permits.isolation-point | sources | `permit-isolation` | named by another container: page permit-details |
| permits.permit-history | sources | `permit-status-history` | named by another container: page permit-details |
| permits.permit | sources | `permit-rows` | named by another container: source permit-list |
| permits.permit | sources | `permit-waiting-rows` | named by another container: source permit-waiting |
| permits.permit | sources | `permit-tasks` | named by another container: source permit-waiting |
| permits.permit | sources | `permit-waiting` | named by another container: source permit-list |
| permits.permit | sources | `permit-list` | named by another container: page permits |
| permits.permit | sources | `permit-approval` | named by another container: action permit-respond-approval, action permit-return-for-rework, page permit-details and 2 more |
| permits.permit | sources | `permit-approval-history` | named by another container: page permit-details |
| permits.permit | sources | `permit-gate-checks` | named by another container: page permit-details, source permit-gate-answer, source permit-gate-override and 1 more |
| permits.permit | sources | `permit-gate-answer` | named by another container: source permit-head |
| permits.permit | sources | `permit-authority` | named by another container: source permit-authority-check, source permit-notices |
| permits.permit | sources | `permit-authority-check` | named by another container: action execution-gate-emergency-override, action execution-gate-start-work, action isolation-verify and 5 more |
| permits.permit | sources | `permit-notices` | named by another container: source permit-head |
| permits.permit | sources | `permit-head-row` | named by another container: source permit-head |
| permits.permit | sources | `permit-head` | named by another container: page permit-details |
| permits.permit | sources | `permit-gate-decisions` | named by another container: page permit-details |
| permits.permit | sources | `permit-neighbours` | named by another container: source permit-simops-candidates |
| permits.permit | sources | `permit-place` | named by another container: source permit-simops-candidates |
| permits.permit | sources | `permit-simops-candidates` | named by another container: page permit-details |
| permits.permit | sources | `permit-candidate-work-orders` | named by another container: page permit-details |
| permits.permit | sources | `permit-handovers` | named by another container: page permit-details |
| permits.permit | actions | `permit-advance` | named by another container: page permit-details |
| permits.permit | actions | `permit-submit-for-approval` | named by another container: page permit-details |
| permits.simops-conflict | sources | `permit-conflict-rows` | named by another container: source permit-simops-conflicts |
| permits.simops-conflict | sources | `permit-simops-conflicts` | named by another container: page permit-details, source permit-simops-candidates |
| production.order | sources | `production-orders` | named by another container: page production-orders |
| production.order | sources | `production-order-head` | named by another container: page production-order-details |
| production.order | sources | `production-order-shortage` | named by another container: page production-order-details |
| production.run | sources | `production-order-runs` | named by another container: page production-order-details |
| production.run | sources | `production-run-head` | named by another container: page production-run-details |
| production.run | sources | `production-run-variance` | named by another container: page production-run-details |
| productivity.assessment | sources | `productivity.assessment.by-criterion` | named by another container: screen/core/productivity.dashboard.json |
| productivity.assessment | sources | `productivity.assessment.heat` | named by another container: screen/core/productivity.dashboard.json |
| productivity.assessment | sources | `productivity.assessment.total` | named by another container: screen/core/productivity.dashboard.json |
| productivity.change-need | sources | `productivity.change-need.by-status` | named by another container: screen/core/productivity.dashboard.json |
| productivity.change-need | sources | `productivity.change-need.total` | named by another container: screen/core/productivity.dashboard.json |
| productivity.input | sources | `productivity.input.by-decision` | named by another container: screen/core/productivity.dashboard.json |
| productivity.input | sources | `productivity.input.by-unit` | named by another container: screen/core/productivity.dashboard.json |
| productivity.input | sources | `productivity.input.total` | named by another container: screen/core/productivity.dashboard.json |
| productivity.program | sources | `productivity.program.by-status` | named by another container: screen/core/productivity.dashboard.json |
| productivity.project | sources | `productivity.project.by-approach` | named by another container: screen/core/productivity.dashboard.json |
| productivity.project | sources | `productivity.project.by-status` | named by another container: screen/core/productivity.dashboard.json |
| productivity.project | sources | `productivity.project.by-unit` | named by another container: screen/core/productivity.dashboard.json |
| productivity.project | sources | `productivity.project.successful` | named by another container: screen/core/productivity.dashboard.json |
| productivity.project | sources | `productivity.project.total` | named by another container: screen/core/productivity.dashboard.json |
| productivity.readiness | sources | `productivity.readiness.by-gap` | named by another container: screen/core/productivity.dashboard.json |
| productivity.saving | sources | `productivity.saving.by-status` | named by another container: screen/core/productivity.dashboard.json |
| productivity.saving | sources | `productivity.saving.total` | named by another container: screen/core/productivity.dashboard.json |
| quality.itp-line | sources | `qc-itp-line-items` | named by another container: page qc-itp-details |
| quality.itp-line | actions | `qc-itp-notify-hold-point` | named by another container: page qc-itp-details |
| quality.itp | sources | `qc-itp-head` | named by another container: page qc-itp-details |
| quality.itp | sources | `qc-project-options` | named by another container: form qc-itp-create, form qc-ncr-create |
| quality.itp | sources | `qc-discipline-options` | named by another container: form qc-itp-add-line-item, form qc-itp-create, form qc-ncr-create |
| quality.itp | sources | `qc-equipment-options` | named by another container: form qc-itp-create, form qc-ncr-create |
| quality.ncr | sources | `equipment-ncrs` | named by another container: page equipment-passport, source relationship-ncrs |
| reliability.condition-point | sources | `condition-point-rows` | named by another container: source condition-equipment-readings, source rel-cbm-attention, source rel-cbm-dashboard and 2 more |
| reliability.condition-point | sources | `rel-condition-foundation` | named by another container: page reliability-condition-monitoring, page reliability-dashboard |
| reliability.condition-point | sources | `condition-point-total` | named by another container: source rel-condition-foundation |
| reliability.condition-point | sources | `condition-reading-total` | named by another container: source rel-condition-foundation |
| reliability.condition-point | sources | `finding-failure-causes` | named by another container: form finding-create-from-inspection, form finding-create-from-reading |
| reliability.condition-point | sources | `finding-failure-modes` | named by another container: form finding-create-from-inspection, form finding-create-from-reading |
| reliability.criticality-assessment | sources | `criticality-assessment-classes` | named by another container: source criticality-assessment-head, source criticality-assessment-history, source criticality-assessment-queue |
| reliability.criticality-assessment | sources | `criticality-assessment-rows` | named by another container: source criticality-assessment-queue |
| reliability.criticality-assessment | sources | `criticality-assessment-row` | named by another container: source criticality-assessment-head, source criticality-assessment-history |
| reliability.criticality-assessment | sources | `criticality-assessment-all-rows` | named by another container: source criticality-assessment-history |
| reliability.criticality-assessment | sources | `criticality-assessment-queue` | named by another container: page criticality-assessments |
| reliability.criticality-assessment | sources | `criticality-assessment-head` | named by another container: page criticality-assessment-details |
| reliability.criticality-assessment | sources | `criticality-assessment-history` | named by another container: page criticality-assessment-details |
| reliability.criticality-assessment | sources | `criticality-assessment-totals` | named by another container: source criticality-assessment-dashboard |
| reliability.criticality-assessment | sources | `criticality-assessment-equipment-total` | named by another container: source criticality-assessment-dashboard |
| reliability.criticality-assessment | sources | `criticality-assessment-published` | named by another container: source criticality-assessment-dashboard |
| reliability.criticality-assessment | sources | `criticality-assessment-dashboard` | named by another container: page criticality-assessment-dashboard |
| reliability.criticality-assessment | sources | `criticality-assessment-evidence` | named by another container: page criticality-assessment-details |
| reliability.failure-record | sources | `failure-rows` | named by another container: source equipment-main-cause, source equipment-main-mode, source equipment-repeat-modes and 10 more |
| reliability.failure-record | sources | `equipment-figures-base` | named by another container: source class-bad-totals, source class-repeat-totals, source equipment-figures and 1 more |
| reliability.failure-record | sources | `equipment-one` | named by another container: source equipment-class-line, source equipment-maintenance-intelligence, source rel-equipment and 2 more |
| reliability.failure-record | sources | `failure-steps` | named by another container: source equipment-failure-totals, source rel-effectiveness, source weibull-fit |
| reliability.failure-record | sources | `equipment-failure-totals` | named by another container: source class-bad-totals, source class-failure-totals, source equipment-figures and 5 more |
| reliability.failure-record | sources | `rel-fleet` | named by another container: page reliability, page reliability-dashboard |
| reliability.failure-record | sources | `rel-fleet-summary` | named by another container: source kpi-dashboard-grid, source kpi-period-totals |
| reliability.failure-record | sources | `rel-equipment` | named by another container: page equipment-passport, page reliability-equipment, source rel-equipment-intelligence |
| reliability.failure-record | sources | `class-failure-totals` | named by another container: source rel-class-intelligence, source rel-class-one, source rel-class-reliability |
| reliability.failure-record | sources | `rel-class-reliability` | named by another container: page reliability, page reliability-dashboard |
| reliability.failure-record | sources | `rel-failure-mode-pareto` | named by another container: action reliability-ai-insights-generate, page reliability, page reliability-dashboard |
| reliability.failure-record | sources | `failures-in-dates` | named by another container: source rel-bad-actors |
| reliability.failure-record | sources | `equipment-main-mode` | named by another container: source rel-bad-actors |
| reliability.failure-record | sources | `equipment-main-cause` | named by another container: source rel-bad-actors |
| reliability.failure-record | sources | `equipment-repeat-modes` | named by another container: source rel-bad-actors |
| reliability.failure-record | sources | `equipment-maintenance-totals` | named by another container: source rel-bad-actors |
| reliability.failure-record | sources | `equipment-published-criticality` | named by another container: source equipment-criticality-total, source equipment-figures, source equipment-readiness and 5 more |
| reliability.failure-record | sources | `rel-bad-actors` | named by another container: action reliability-ai-insights-generate, page reliability, page reliability-dashboard |
| reliability.failure-record | sources | `failure-repeats` | named by another container: source class-repeat-totals, source equipment-repeat-flags, source rel-repeat-failures and 1 more |
| reliability.failure-record | sources | `rel-repeat-failures` | named by another container: page reliability-dashboard, page reliability-intelligence |
| reliability.failure-record | sources | `rel-repeat-summary` | named by another container: source kpi-period-totals |
| reliability.failure-record | sources | `equipment-total` | named by another container: source rel-data-quality |
| reliability.failure-record | sources | `work-order-quality` | named by another container: source rel-data-quality |
| reliability.failure-record | sources | `equipment-criticality-total` | named by another container: source rel-data-quality |
| reliability.failure-record | sources | `equipment-strategy-links` | named by another container: source equipment-strategy-total |
| reliability.failure-record | sources | `equipment-strategy-total` | named by another container: source rel-data-quality |
| reliability.failure-record | sources | `equipment-plan-links` | named by another container: source equipment-plan-total |
| reliability.failure-record | sources | `equipment-plan-total` | named by another container: source rel-data-quality |
| reliability.failure-record | sources | `rel-data-quality` | named by another container: page reliability-dashboard, page reliability-data-quality |
| reliability.failure-record | sources | `pm-work-orders` | named by another container: source pm-work-states |
| reliability.failure-record | sources | `pm-work-states` | named by another container: source equipment-pm-totals, source recent-pm-total, source rel-pm-compliance |
| reliability.failure-record | sources | `rel-pm-compliance` | named by another container: action reliability-ai-insights-generate, page reliability-dashboard, page reliability-intelligence |
| reliability.failure-record | sources | `work-order-type-rows` | named by another container: source work-order-kinds |
| reliability.failure-record | sources | `work-labour-rows` | named by another container: source work-labour-totals |
| reliability.failure-record | sources | `work-labour-totals` | named by another container: source rel-maintenance-types |
| reliability.failure-record | sources | `work-order-kinds` | named by another container: source recent-kind-total, source rel-emergency-work, source rel-maintenance-types |
| reliability.failure-record | sources | `rel-maintenance-types` | named by another container: page reliability-dashboard, page reliability-intelligence |
| reliability.failure-record | sources | `rel-emergency-work` | named by another container: page reliability-dashboard, page reliability-intelligence |
| reliability.failure-record | sources | `equipment-pm-totals` | named by another container: source equipment-figures |
| reliability.failure-record | sources | `equipment-repeat-flags` | named by another container: source equipment-figures |
| reliability.failure-record | sources | `equipment-strategy-counts` | named by another container: source equipment-figures, source rel-critical-coverage, source rel-equipment-intelligence |
| reliability.failure-record | sources | `equipment-figures` | named by another container: source rel-criticality-maintenance-matrix, source rel-criticality-matrix |
| reliability.failure-record | sources | `rel-criticality-matrix` | named by another container: page reliability-dashboard, page reliability-intelligence |
| reliability.failure-record | sources | `rel-criticality-maintenance-matrix` | named by another container: page reliability-dashboard, page reliability-intelligence |
| reliability.failure-record | sources | `rel-critical-coverage` | named by another container: source kpi-period-totals |
| reliability.failure-record | sources | `work-orders-by-type` | named by another container: source work-orders-typed |
| reliability.failure-record | sources | `work-orders-typed` | named by another container: source rel-data-quality |
| reliability.fmea-analysis | sources | `rcm-draft-fmea-options` | named by another container: form rcm-fmea-add-item |
| reliability.fmea-analysis | sources | `rcm-approved-fmea-options` | named by another container: form rcm-create-draft |
| reliability.fmea-analysis | sources | `rcm-fmea-analysis-rows` | named by another container: source rcm-fmea-analyses |
| reliability.fmea-analysis | sources | `rcm-fmea-analyses` | named by another container: page rcm-fmea-class |
| reliability.fmea-analysis | sources | `rcm-class-fmea-counts` | named by another container: source rcm-fmea-readiness |
| reliability.fmea-item | sources | `rcm-fmea-item-rows` | named by another container: source rcm-fmea-items |
| reliability.fmea-item | sources | `rcm-fmea-items` | named by another container: page rcm-fmea-class |
| reliability.fmea-item | sources | `rcm-approved-fmea-item-options` | named by another container: form rcm-add-decision |
| reliability.predictive-model | sources | `predictive-model-total` | named by another container: source rel-predictive-readiness |
| reliability.predictive-model | sources | `predictive-result-total` | named by another container: source rel-predictive-readiness |
| reliability.predictive-model | sources | `rel-predictive-readiness` | named by another container: page reliability-dashboard, page reliability-predictive, source rel-equipment-intelligence |
| reliability.rcm-analysis | sources | `rcm-draft-rcm-options` | named by another container: form rcm-add-decision |
| reliability.rcm-analysis | sources | `rcm-analysis-rows` | named by another container: source rcm-fmea-rcm-analyses |
| reliability.rcm-analysis | sources | `rcm-fmea-rcm-analyses` | named by another container: page rcm-fmea-class |
| reliability.rcm-analysis | sources | `rcm-class-rcm-counts` | named by another container: source equipment-figures, source rcm-fmea-readiness |
| reliability.rcm-decision | sources | `rcm-decision-rows` | named by another container: source rcm-fmea-decisions |
| reliability.rcm-decision | sources | `rcm-item-modes` | named by another container: source rcm-fmea-decisions |
| reliability.rcm-decision | sources | `rcm-fmea-decisions` | named by another container: page rcm-fmea-class |
| reliability.rcm-recommendation | sources | `rcm-strategies-own` | named by another container: source rcm-strategy-equipment |
| reliability.rcm-recommendation | sources | `rcm-strategies-assigned` | named by another container: source rcm-strategy-equipment |
| reliability.rcm-recommendation | sources | `rcm-strategy-equipment` | named by another container: source equipment-readiness, source equipment-strategy-counts, source rcm-evidence-due |
| services.accommodation-inspection-line | sources | `services.accommodation-inspection-line.accommodation-conformity` | named by another container: screen/core/services.report.json |
| services.accommodation-inspection-line | sources | `services.accommodation-inspection-line.accommodation-inspection-results` | named by another container: screen/core/services.accommodation-inspection.detail.json |
| services.accommodation-inspection-line | actions | `services.accommodation-inspection-line.create` | named by another container: screen/core/services.accommodation-inspection-line.form.json |
| services.accommodation-inspection-line | actions | `services.accommodation-inspection-line.delete` | named by another container: module/core/services.json, screen/core/services.accommodation-inspection.detail.json |
| services.accommodation-inspection-line | actions | `services.accommodation-inspection-line.edit` | named by another container: screen/core/services.accommodation-inspection-line.form.json |
| services.cleaning-checklist-line | sources | `services.cleaning-checklist-line.cleaning-by-item` | named by another container: screen/core/services.general-dashboard.json |
| services.cleaning-checklist-line | sources | `services.cleaning-checklist-line.cleaning-checklist-totals` | named by another container: screen/core/services.cleaning-checklist.detail.json |
| services.cleaning-checklist-line | sources | `services.cleaning-checklist-line.total-cleaning` | named by another container: screen/core/services.general-dashboard.json, screen/core/services.report.json |
| services.cleaning-checklist-line | actions | `services.cleaning-checklist-line.create` | named by another container: screen/core/services.cleaning-checklist-line.form.json |
| services.cleaning-checklist-line | actions | `services.cleaning-checklist-line.delete` | named by another container: module/core/services.json, screen/core/services.cleaning-checklist.detail.json |
| services.cleaning-checklist-line | actions | `services.cleaning-checklist-line.edit` | named by another container: screen/core/services.cleaning-checklist-line.form.json |
| services.day-labour-request | sources | `services.day-labour-request.day-labour-by-status` | named by another container: screen/core/services.general-dashboard.json, screen/core/services.report.json |
| services.day-labour-request | sources | `services.day-labour-request.total-day-labour` | named by another container: screen/core/services.general-dashboard.json, screen/core/services.report.json |
| services.day-labour-worker | sources | `services.day-labour-worker.day-labour-request-totals` | named by another container: screen/core/services.day-labour-request.detail.json |
| services.day-labour-worker | sources | `services.day-labour-worker.total-day-labour-amount` | named by another container: screen/core/services.general-dashboard.json |
| services.day-labour-worker | actions | `services.day-labour-worker.create` | named by another container: module/core/services.json, screen/core/services.day-labour-worker.form.json |
| services.day-labour-worker | actions | `services.day-labour-worker.delete` | named by another container: module/core/services.json, screen/core/services.day-labour-request.detail.json |
| services.day-labour-worker | actions | `services.day-labour-worker.edit` | named by another container: module/core/services.json, screen/core/services.day-labour-worker.form.json |
| services.flight-request | sources | `services.flight-request.flights-by-result` | named by another container: screen/core/services.report.json, screen/core/services.travel-dashboard.json |
| services.flight-request | sources | `services.flight-request.total-flights` | named by another container: screen/core/services.travel-dashboard.json |
| services.grounds-log | sources | `services.grounds-log.grounds-by-activity` | named by another container: screen/core/services.general-dashboard.json |
| services.grounds-log | sources | `services.grounds-log.total-grounds-logs` | named by another container: screen/core/services.general-dashboard.json |
| services.kitchen-inspection-line | sources | `services.kitchen-inspection-line.inspection-conformity` | named by another container: screen/core/services.report.json |
| services.kitchen-inspection-line | sources | `services.kitchen-inspection-line.kitchen-inspection-results` | named by another container: screen/core/services.kitchen-inspection.detail.json |
| services.kitchen-inspection-line | actions | `services.kitchen-inspection-line.create` | named by another container: screen/core/services.kitchen-inspection-line.form.json |
| services.kitchen-inspection-line | actions | `services.kitchen-inspection-line.delete` | named by another container: module/core/services.json, screen/core/services.kitchen-inspection.detail.json |
| services.kitchen-inspection-line | actions | `services.kitchen-inspection-line.edit` | named by another container: screen/core/services.kitchen-inspection-line.form.json |
| services.meal-count-line | sources | `services.meal-count-line.meal-count-totals` | named by another container: screen/core/services.meal-count.detail.json |
| services.meal-count-line | sources | `services.meal-count-line.meals-by-unit` | named by another container: screen/core/services.report.json |
| services.meal-count-line | actions | `services.meal-count-line.create` | named by another container: screen/core/services.meal-count-line.form.json |
| services.meal-count-line | actions | `services.meal-count-line.delete` | named by another container: module/core/services.json, screen/core/services.meal-count.detail.json |
| services.meal-count-line | actions | `services.meal-count-line.edit` | named by another container: screen/core/services.meal-count-line.form.json |
| services.menu-plan | actions | `services.menu-plan.approve` | named by another container: module/core/services.json, screen/core/services.menu-plan.approve.json |
| services.pantry-checklist-line | sources | `services.pantry-checklist-line.pantry-by-item` | named by another container: screen/core/services.general-dashboard.json |
| services.pantry-checklist-line | sources | `services.pantry-checklist-line.pantry-checklist-totals` | named by another container: screen/core/services.pantry-checklist.detail.json |
| services.pantry-checklist-line | sources | `services.pantry-checklist-line.total-pantry` | named by another container: screen/core/services.general-dashboard.json, screen/core/services.report.json |
| services.pantry-checklist-line | actions | `services.pantry-checklist-line.create` | named by another container: screen/core/services.pantry-checklist-line.form.json |
| services.pantry-checklist-line | actions | `services.pantry-checklist-line.delete` | named by another container: module/core/services.json, screen/core/services.pantry-checklist.detail.json |
| services.pantry-checklist-line | actions | `services.pantry-checklist-line.edit` | named by another container: screen/core/services.pantry-checklist-line.form.json |
| services.quota-delivery-line | sources | `services.quota-delivery-line.quota-by-item` | named by another container: screen/core/services.report.json |
| services.quota-delivery-line | sources | `services.quota-delivery-line.quota-delivery-totals` | named by another container: screen/core/services.quota-delivery.detail.json |
| services.quota-delivery-line | actions | `services.quota-delivery-line.create` | named by another container: module/core/services.json, screen/core/services.quota-delivery-line.form.json |
| services.quota-delivery-line | actions | `services.quota-delivery-line.delete` | named by another container: module/core/services.json, screen/core/services.quota-delivery.detail.json |
| services.quota-delivery-line | actions | `services.quota-delivery-line.edit` | named by another container: module/core/services.json, screen/core/services.quota-delivery-line.form.json |
| services.quota-delivery | actions | `services.quota-delivery.edit` | named by another container: screen/core/services.quota-delivery.form.json |
| services.shuttle-log | sources | `services.shuttle-log.shuttle-by-route` | named by another container: screen/core/services.travel-dashboard.json |
| services.shuttle-log | sources | `services.shuttle-log.total-shuttle` | named by another container: screen/core/services.travel-dashboard.json |
| services.sport-activity-plan | sources | `services.sport-activity-plan.sport-by-activity` | named by another container: screen/core/services.report.json, screen/core/services.sport-dashboard.json |
| services.sport-activity-plan | sources | `services.sport-activity-plan.sport-by-status` | named by another container: screen/core/services.sport-dashboard.json |
| services.sport-activity-plan | sources | `services.sport-activity-plan.sport-by-venue` | named by another container: screen/core/services.sport-dashboard.json |
| services.sport-activity-plan | sources | `services.sport-activity-plan.total-sport` | named by another container: screen/core/services.report.json, screen/core/services.sport-dashboard.json |
| services.sport-activity-plan | actions | `services.sport-activity-plan.log` | named by another container: module/core/services.json, screen/core/services.sport-activity-plan.log.json |
| services.sport-registration | sources | `services.sport-registration.sport-activity-plan-registrations` | named by another container: screen/core/services.sport-activity-plan.detail.json |
| services.sport-registration | sources | `services.sport-registration.sport-registrations-by-discipline` | named by another container: screen/core/services.sport-dashboard.json |
| services.sport-registration | sources | `services.sport-registration.total-sport-registrations` | named by another container: screen/core/services.sport-dashboard.json |
| services.sport-registration | actions | `services.sport-registration.accept` | named by another container: module/core/services.json, screen/core/services.sport-registration.accept.json |
| services.sport-registration | actions | `services.sport-registration.create` | named by another container: module/core/services.json, screen/core/services.sport-registration.form.json |
| services.sport-registration | actions | `services.sport-registration.delete` | named by another container: module/core/services.json, screen/core/services.sport-activity-plan.detail.json |
| services.sport-registration | actions | `services.sport-registration.edit` | named by another container: module/core/services.json, screen/core/services.sport-registration.form.json |
| services.staff-evaluation-line | sources | `services.staff-evaluation-line.staff-evaluation-by-criterion` | named by another container: screen/core/services.general-dashboard.json, screen/core/services.report.json |
| services.staff-evaluation-line | sources | `services.staff-evaluation-line.staff-evaluation-totals` | named by another container: screen/core/services.staff-evaluation.detail.json |
| services.staff-evaluation-line | actions | `services.staff-evaluation-line.create` | named by another container: screen/core/services.staff-evaluation-line.form.json |
| services.staff-evaluation-line | actions | `services.staff-evaluation-line.delete` | named by another container: module/core/services.json, screen/core/services.staff-evaluation.detail.json |
| services.staff-evaluation-line | actions | `services.staff-evaluation-line.edit` | named by another container: screen/core/services.staff-evaluation-line.form.json |
| services.staff-evaluation | sources | `services.staff-evaluation.total-staff-evaluations` | named by another container: screen/core/services.general-dashboard.json |
| services.taxi-leg | actions | `services.taxi-leg.create` | named by another container: screen/core/services.taxi-leg.form.json |
| services.taxi-leg | actions | `services.taxi-leg.delete` | named by another container: module/core/services.json, screen/core/services.taxi-request.detail.json |
| services.taxi-leg | actions | `services.taxi-leg.edit` | named by another container: screen/core/services.taxi-leg.form.json |
| services.taxi-request | sources | `services.taxi-request.total-taxi-requests` | named by another container: screen/core/services.travel-dashboard.json |
| services.travel-cost-line | sources | `services.travel-cost-line.total-travel-cost` | named by another container: screen/core/services.report.json, screen/core/services.travel-dashboard.json |
| services.travel-cost-line | sources | `services.travel-cost-line.travel-cost-by-kind` | named by another container: screen/core/services.travel-dashboard.json |
| services.travel-cost-line | sources | `services.travel-cost-line.travel-cost-claim-total` | named by another container: screen/core/services.travel-cost-claim.detail.json |
| services.travel-cost-line | actions | `services.travel-cost-line.create` | named by another container: screen/core/services.travel-cost-line.form.json |
| services.travel-cost-line | actions | `services.travel-cost-line.delete` | named by another container: module/core/services.json, screen/core/services.travel-cost-claim.detail.json |
| services.travel-cost-line | actions | `services.travel-cost-line.edit` | named by another container: screen/core/services.travel-cost-line.form.json |
| services.vehicle-request | sources | `services.vehicle-request.total-vehicle-requests` | named by another container: screen/core/services.report.json, screen/core/services.travel-dashboard.json |
| services.vehicle-request | sources | `services.vehicle-request.vehicle-requests-by-answer` | named by another container: screen/core/services.travel-dashboard.json |
| services.vehicle-request | sources | `services.vehicle-request.vehicle-requests-by-type` | named by another container: screen/core/services.travel-dashboard.json |
| services.vehicle-request | actions | `services.vehicle-request.allocate` | named by another container: module/core/services.json, screen/core/services.vehicle-request.allocate.json |
| supply.code | sources | `supply-code-bottleneck-options` | named by another container: form supply-expediting-report |
| supply.code | sources | `supply-code-committee-decision-options` | named by another container: form supply-award |
| supply.code | sources | `supply-code-evaluation-kind-options` | named by another container: form supply-supplier-evaluation |
| supply.code | sources | `supply-code-finding-severity-options` | named by another container: form supply-audit-finding |
| supply.code | sources | `supply-code-guarantee-state-options` | named by another container: form supply-guarantee |
| supply.code | sources | `supply-code-guarantee-type-options` | named by another container: form supply-guarantee |
| supply.code | sources | `supply-code-level-reason-options` | named by another container: form supply-supplier-level |
| supply.code | sources | `supply-code-overall-status-options` | named by another container: form supply-expediting-report, form supply-plan-package |
| supply.code | sources | `supply-code-supplier-level-options` | named by another container: form supply-supplier-level |
| supply.contract-review | sources | `contract-reviews` | named by another container: page contract-details |
| supply.contract-revision | sources | `contract-revisions` | named by another container: page contract-details |
| supply.demand | sources | `pre-procurement-queue` | named by another container: page pre-procurement |
| supply.demand | sources | `pre-procurement-detail` | named by another container: page pre-procurement-details |
| supply.demand | actions | `pre-procurement-accept` | named by another container: form pre-procurement-accept |
| supply.demand | actions | `pre-procurement-dismiss` | named by another container: form pre-procurement-dismiss |
| supply.demand | actions | `pre-procurement-convert-existing` | named by another container: form pre-procurement-convert-existing |
| supply.demand | actions | `pre-procurement-convert-new` | named by another container: form pre-procurement-convert-new |
| supply.expediting-report | sources | `supply-stats-expediting` | named by another container: page supply-dashboard |
| supply.guarantee | sources | `supply-stats-guarantees` | named by another container: page supply-dashboard |
| supply.material-requisition | sources | `mr-detail` | named by another container: page mr-details |
| supply.material-requisition | sources | `mr-disciplines` | named by another container: form mr-create |
| supply.material-requisition | sources | `mr-engineers` | named by another container: form mr-create |
| supply.material-requisition | sources | `mr-grid` | named by another container: page material-requisitions |
| supply.material-requisition | sources | `mr-items` | named by another container: page mr-details |
| supply.material-requisition | sources | `mr-letters` | named by another container: page mr-details |
| supply.material-requisition | sources | `mr-part-exact` | named by another container: action mr-create |
| supply.material-requisition | sources | `mr-part-exact-approved` | named by another container: source mr-part-exact |
| supply.material-requisition | sources | `mr-part-exact-stock` | named by another container: source mr-part-exact |
| supply.material-requisition | sources | `mr-part-lookup` | named by another container: form mr-create |
| supply.material-requisition | sources | `mr-parts-approved` | named by another container: source mr-part-lookup |
| supply.material-requisition | sources | `mr-parts-stock` | named by another container: source mr-part-lookup |
| supply.material-requisition | sources | `mr-parts-stock-text` | named by another container: source mr-part-lookup |
| supply.material-requisition | sources | `mr-projects` | named by another container: form mr-create |
| supply.material-requisition | sources | `mr-quotations` | named by another container: page mr-details, page mr-quotations |
| supply.material-requisition | sources | `equipment-mrs` | named by another container: page equipment-passport, source equipment-head |
| supply.material-requisition | actions | `mr-create` | named by another container: form mr-create |
| supply.material-requisition | actions | `mr-change-status` | named by another container: form mr-change-status |
| supply.mr-quotation | actions | `mr-add-quotation` | named by another container: form mr-add-quotation |
| supply.mr-quotation | actions | `mr-update-quotation` | named by another container: form mr-update-quotation |
| supply.purchase-route | sources | `supply-stats-routes` | named by another container: page supply-dashboard |
| supply.purchase-route | sources | `supply-stats-routes-by-level` | named by another container: page supply-dashboard |
| supply.supplier-evaluation | sources | `supply-stats-evaluations` | named by another container: page supply-dashboard |
| supply.supplier-evaluation | sources | `supply-stats-evaluations-by-level` | named by another container: page supply-dashboard |
| survey.answer | sources | `survey.answer.response-score` | named by another container: screen/core/survey.response.detail.json |
| survey.answer | sources | `survey.answer.results-by-campaign` | named by another container: screen/core/survey.questionnaire.detail.json, screen/core/survey.results.json |
| survey.answer | sources | `survey.answer.results-by-group` | named by another container: screen/core/survey.campaign.detail.json |
| survey.answer | sources | `survey.answer.results-by-question` | named by another container: screen/core/survey.campaign.detail.json |
| survey.answer | sources | `survey.answer.results-overall` | named by another container: screen/core/survey.campaign.detail.json |
| survey.answer | actions | `survey.answer.save-back` | named by another container: screen/core/survey.answer.form.json |
| survey.question | actions | `survey.question.save-back` | named by another container: screen/core/survey.question.form.json |
| survey.response | sources | `survey.response.by-campaign` | named by another container: screen/core/survey.results.json |
| tasks.item | actions | `tm-bulk-move` | named by another container: action tm-all-bulk-archive, action tm-all-bulk-assign, action tm-all-bulk-sprint and 5 more |
| tasks.member | sources | `task-admin-members` | named by another container: page task-admin-space |
| tasks.sprint | sources | `task-backlog-sprints` | named by another container: page task-backlog |
| tasks.sprint | sources | `tm-sprint-options-opts` | named by another container: form tm-create-item |
| tasks.sprint | sources | `tm-sprint-key-options-opts` | named by another container: form tm-all-bulk-sprint, form tm-bulk-sprint, form tm-set-sprint |
| tasks.status | sources | `task-admin-statuses` | named by another container: page task-admin-space |
| tasks.transition | sources | `task-admin-transitions` | named by another container: page task-admin-space |
| tasks.transition | actions | `tm-matrix-transition` | named by another container: page task-admin-space |
| tasks.type | sources | `task-admin-types` | named by another container: page task-admin-space |
| vdr.comment | sources | `vdr-comments` | named by another container: page vdr-details |
| vdr.comment | sources | `vdr-pins` | named by another container: page vdr-details |
| vdr.comment | actions | `vdr-comment-add` | named by another container: form vdr-comment-add |
| vdr.comment | actions | `vdr-comment-reply` | named by another container: form vdr-comment-reply |
| vdr.comment | actions | `vdr-comment-action` | named by another container: form vdr-comment-action |
| vdr.comment | actions | `vdr-comment-pin` | named by another container: page vdr-details |
| vdr.item | sources | `vdr-list` | named by another container: action vdr-export, page vdr |
| vdr.item | sources | `vdr-dashboard` | named by another container: page vdr |
| vdr.item | sources | `vdr-vendors-at-risk` | named by another container: page vdr |
| vdr.item | sources | `vdr-head` | named by another container: page vdr-details |
| vdr.item | sources | `widget-vdrsummary` | named by another container: source home-widget-values |
| vdr.item | sources | `equipment-vdr` | named by another container: page equipment-passport |
| vdr.item | actions | `vdr-create` | named by another container: form vdr-create |
| vdr.item | actions | `vdr-update-details` | named by another container: form vdr-update-details |
| vdr.item | actions | `vdr-intake-create` | named by another container: action intake-route |
| vdr.item | actions | `vdr-deactivate` | named by another container: form vdr-deactivate |
| vdr.item | actions | `vdr-export` | named by another container: module/core/core.json, page vdr |
| vdr.item | actions | `vdr-submit-review` | named by another container: form vdr-submit-review |
| vdr.item | actions | `vdr-discipline-approve` | named by another container: form vdr-discipline-approve |
| vdr.item | actions | `vdr-discipline-comment` | named by another container: form vdr-discipline-comment |
| vdr.item | actions | `vdr-discipline-reject` | named by another container: form vdr-discipline-reject |
| vdr.item | actions | `vdr-lead-review` | named by another container: form vdr-lead-review |
| vdr.item | actions | `vdr-return-to-vendor` | named by another container: form vdr-return-to-vendor |
| vdr.item | actions | `vdr-hold` | named by another container: form vdr-hold |
| vdr.item | actions | `vdr-release-hold` | named by another container: form vdr-release-hold |
| vdr.submission | sources | `vdr-submissions` | named by another container: page vdr-details |
| vdr.submission | sources | `vdr-files` | named by another container: page vdr-details |
| vdr.submission | sources | `vdr-preview` | named by another container: page vdr-details |
| vdr.submission | sources | `vdr-submission-options-opts` | named by another container: form vdr-comment-add, form vdr-submission-file |
| vdr.submission | actions | `vdr-submission-file` | named by another container: form vdr-submission-file |
| vdr.submission | actions | `vdr-comment-sheet` | named by another container: form vdr-comment-sheet |
| vdr.submission | actions | `vdr-reply-sheet` | named by another container: form vdr-reply-sheet |
| vdr.submission | actions | `vdr-upload-ftp` | named by another container: form vdr-upload-ftp |
| warehouse.import-row | sources | `material-item-imports` | named by another container: page material-item-details |
| warehouse.irn-disposition | sources | `irn-dispositions` | named by another container: page irn-details |
| warehouse.irn-history | sources | `irn-history` | named by another container: page irn-details |
| warehouse.irn-line | sources | `irn-lines` | named by another container: page irn-details |
| warehouse.irn-line | sources | `irn-osd` | named by another container: page irn-osd |
| warehouse.irn-line | actions | `irn-add-line` | named by another container: form irn-add-line |
| warehouse.irn-line | actions | `irn-receive-from-po` | named by another container: form irn-receive-from-po |
| warehouse.irn-line | actions | `irn-decide-rejection` | named by another container: form irn-decide-rejection |
| warehouse.irn | sources | `irn-grid` | named by another container: page irn-receipts |
| warehouse.irn | sources | `irn-detail` | named by another container: page irn-details, page irn-osd |
| warehouse.irn | sources | `irn-purchase-orders` | named by another container: form irn-create, form supply-expediting-report, form supply-guarantee and 1 more |
| warehouse.irn | sources | `irn-stock-materials` | named by another container: form irn-add-line |
| warehouse.irn | actions | `irn-create` | named by another container: form irn-create |
| warehouse.irn | actions | `irn-submit` | named by another container: form irn-submit |
| warehouse.irn | actions | `irn-cancel` | named by another container: form irn-cancel |
| warehouse.irn | actions | `irn-disposition` | named by another container: form irn-disposition |
| warehouse.irn | actions | `irn-disposition-line` | named by another container: form irn-disposition-line |
| warehouse.irn | actions | `irn-disposition-lines` | named by another container: form irn-disposition-lines |
| warehouse.irn | actions | `irn-approve` | named by another container: form irn-approve |
| warehouse.irn | actions | `irn-resolve-hold` | named by another container: form irn-resolve-hold |
| warehouse.material-item | sources | `material-items-grid` | named by another container: page material-items |
| warehouse.material-item | sources | `material-item-detail` | named by another container: page material-item-details |
| warehouse.movement | sources | `material-item-transactions` | named by another container: page material-item-details |
| warehouse.order-line | sources | `irn-po-lines` | named by another container: page irn-details |
| warehouse.order-line | sources | `purchase-order-receiving` | named by another container: page purchase-order-details |
| warehouse.replenishment | sources | `replenishment-list` | named by another container: page replenishment |
| warehouse.replenishment | sources | `replenishment-last-run` | named by another container: page replenishment |
| warehouse.replenishment | sources | `replenishment-notes-attribution` | named by another container: page replenishment |
| warehouse.replenishment | sources | `replenishment-notes-other` | named by another container: page replenishment |
| warehouse.replenishment | sources | `replenishment-detail` | named by another container: page replenishment-details |
| warehouse.replenishment | sources | `replenishment-sources` | named by another container: page replenishment-details |
| warehouse.replenishment | sources | `replenishment-history` | named by another container: page replenishment-details |
| warehouse.replenishment | sources | `replenishment-demand-line` | named by another container: action pre-procurement-send-recommendation |
| warehouse.replenishment | actions | `replenishment-run` | named by another container: page replenishment |
| warehouse.stock | sources | `material-item-stocks` | named by another container: page material-item-details |
| warehouse.store-requisition-history | sources | `store-requisition-history` | named by another container: page store-requisition-details |
| warehouse.store-requisition-line | sources | `store-requisition-lines` | named by another container: page store-requisition-details |
| warehouse.store-requisition-line | sources | `store-requisition-materials` | named by another container: form store-requisition-add-line |
| warehouse.store-requisition-line | actions | `store-requisition-add-line` | named by another container: form store-requisition-add-line |
| warehouse.store-requisition | sources | `store-requisition-warehouses` | named by another container: form store-requisition-create |
| warehouse.store-requisition | sources | `store-requisitions-grid` | named by another container: page store-requisitions |
| warehouse.store-requisition | sources | `store-requisition-detail` | named by another container: page store-requisition-details |
| warehouse.store-requisition | actions | `store-requisition-create` | named by another container: form store-requisition-create |
| warehouse.store-requisition | actions | `store-requisition-advance` | named by another container: form store-requisition-advance |
| warehouse.store-requisition | actions | `store-requisition-reject` | named by another container: form store-requisition-reject |
| warehouse.store-requisition | actions | `store-requisition-cancel` | named by another container: form store-requisition-cancel |
| warehouse.store-requisition | actions | `store-requisition-close-short` | named by another container: form store-requisition-close-short |
| warehouse.store-requisition | actions | `store-requisition-issue-all` | named by another container: form store-requisition-issue-all |
| warehouse.store-requisition | actions | `store-requisition-issue-line` | named by another container: form store-requisition-issue-line |
| warehouse.store-requisition | actions | `store-requisition-set-approved` | named by another container: form store-requisition-set-approved |
| work.pm-plan | sources | `maintenance-plan-list` | named by another container: page maintenance-plans |
| work.pm-plan | sources | `maintenance-plan-due` | named by another container: action maintenance-plan-generate-due |
| work.pm-plan | sources | `maintenance-plan-floating` | named by another container: action maintenance-plan-generate-due |
| work.pm-plan | actions | `maintenance-plan-deactivate` | named by another container: page maintenance-plans |
| work.pm-plan | actions | `maintenance-plan-generate-wo` | named by another container: action maintenance-plan-generate-due, form maintenance-plan-generate-wo |
| work.pm-plan | actions | `maintenance-plan-generate-due` | named by another container: form maintenance-plan-generate-due |
| work.pm-plan | actions | `maintenance-plan-follow-completion` | named by another container: action maintenance-plan-generate-due |
| work.work-order-material | sources | `work-order-intake-lines` | named by another container: action work-order-request-materials, source work-order-intake, source work-order-materials |
| work.work-order-material | sources | `work-order-direct-purchase-lines` | named by another container: action work-order-request-materials |
| work.work-order-material | sources | `work-order-material-rows` | named by another container: source work-order-materials |
| work.work-order-material | sources | `work-order-materials` | named by another container: page work-order-details |
| work.work-order-material | sources | `work-order-intake` | named by another container: page work-order-details |
| work.work-order | sources | `equipment-work-orders` | named by another container: page equipment-passport |
| work.work-request | sources | `equipment-work-requests` | named by another container: page equipment-passport, source equipment-head |
