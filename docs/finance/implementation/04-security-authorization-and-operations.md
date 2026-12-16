# PEMS Finance — Security, Authorization, and Operations

**Status:** Design proposal for owner review; not an implementation approval.  
**Baseline:** Single legal entity at launch; strict offline export/import for tax and bank services.  
**Scope:** Authorization, segregation of duties, approval and exception handling, sensitive data, audit evidence, deployment responsibilities, and recovery for `mod.finance`.

This document reconciles the Finance security proposals with current PEMS rules and the owner dispositions recorded in [`../12-consolidated-review-and-correction-register.md`](../12-consolidated-review-and-correction-register.md). It does not replace PEMS identity, permission, workflow, row-level security, file-storage, or deployment engines. It defines what Finance must require from those shared capabilities and what remains a product or operations decision.

## 1. Authority and decision status

The labels below separate policy requirements from proposed implementation choices:

- **PEMS requirement** — already required by repository guidance and applies to Finance.
- **Recorded owner direction** — recorded in the Finance review register; the original architecture documents still need reconciliation before implementation.
- **Design proposal** — recommended control behavior for review; it is not an owner-approved role or policy matrix.
- **Open decision** — cannot be safely inferred by this document.

### 1.1 Recorded owner directions

| Topic | Recorded direction | Security and operations consequence |
|---|---|---|
| Initial company scope | Start with one legal entity; add multi-company later (`COR-03`, disposition 2B). | Enforce one configured entity throughout Finance. Do not claim multi-company isolation is ready. A second entity is blocked by the gate in §3. |
| Tax and bank connectivity | Strict offline export/import (`COR-14`, disposition 1A). | No outbound calls to TSPs, banks, or other external services. Manual, controlled file exchange is the boundary. |
| Approval configuration | DoA thresholds and approval matrix are described as effective-dated `ReferenceData` (`D5`, doc 04). | Treat this as the recorded configuration direction; exact administrators, source validation, approval, and change-control workflow remain open. |
| Finance implementation | Finance pages, forms, actions, and workflows use the shared definition and workflow engines (doc 04; PEMS guideline 04 §7). | No Finance-specific authorization engine or per-screen permission bypass. Finance domain operations enforce business controls server-side. |

The review register explicitly says that approval policy, real identity mapping, delegation, service accounts, emergency payments, and `Veto/Verify` semantics remain unresolved (`COR-10`). The proposed rules below are a safe starting design, not evidence that these decisions have been approved.

## 2. Security objectives and boundaries

Finance security must preserve these properties:

1. A user can perform only the Finance operations granted by the shared PEMS permission system and only within the active Finance scope.
2. A user cannot create, alter, approve, post, export, reconcile, or close the same sensitive transaction where maker-checker separation is required.
3. Posted accounting evidence is immutable. Corrections use a new, linked reversal or correction entry; they do not edit or delete the original.
4. Sensitive actions and exports leave attributable evidence, including the effective user, any delegate, permission/policy version, target entity, business object, outcome, and reason where required.
5. Offline files cannot silently become trusted accounting evidence. Imports are validated, scoped, deduplicated, reviewed, and reconciled.
6. Operations and database administration do not silently confer Finance business approval rights.

### 2.1 Threats in scope

The design covers accidental or malicious misuse by a normal user, a user with multiple roles, a delegated approver, an emergency operator, a compromised service identity, a privileged administrator, a duplicate or tampered file, a replayed request, a concurrent approval/payment, and recovery after partial system or storage failure.

It does not claim that application controls alone defeat a database administrator who can also access the HMAC/signing keys, nor that an HMAC by itself proves legal non-repudiation. That boundary must be explicit in the deployment threat model.

## 3. Entity scope and future multi-company gate

### 3.1 Launch scope: one entity

**Recorded owner direction:** Finance launches with one legal entity. The initial deployment must:

- provision exactly one active Finance legal entity and make it the server-resolved Finance context;
- reject a client-supplied `LegalEntityId` that differs from that configured entity;
- apply the same scope to commands, reads, search, counts, reports, exports, attachments, workflow actions, background jobs, and AI-assisted reads;
- avoid user-selectable company switching and intercompany processing;
- fail closed if the configured entity is missing, inactive, or ambiguous.

This is a product-scope boundary, not a claim that the current Finance schema has complete multi-company isolation. The owner-selected direction supersedes the older multi-company-from-day-one language in docs 03–08 for the next reconciled baseline.

### 3.2 Gate before enabling a second entity

No second entity may be enabled until all of the following are reviewed and accepted:

1. An ownership matrix identifies the authoritative entity for every PEMS source object used by Finance, including vendors, purchase orders and lines, receipts, contracts, projects, warehouses, assets, work orders, payroll inputs, files, and imported statements.
2. Financial headers, lines, child rows, attachments, workflow instances, outbox records, and audit events have enforced entity ownership. Use tenant-aware composite foreign keys or an equally strong invariant where ordinary foreign keys are not enough.
3. Query filters are defense in depth. Every query, command, report, export, file download, background job, and AI tool call enforces scope independently of UI filters.
4. Cross-entity reads and writes are denied by default. Any approved consolidation or intercompany capability has its own permission, workflow, evidence, and accounting rules.
5. Migration, import, backup, restore, and support procedures preserve entity ownership and cannot silently move records between entities.
6. Security acceptance cases in §12 pass for two entities, including attempts to cross-read, cross-write, export, reconcile, approve, and access attachments.

**Open decision:** the owner must approve the ownership matrix and the exact migration path before multi-company is introduced. Until then, `CROSS_COMPANY_*` controls are future controls and should not be represented as operationally complete.

## 4. Identity, permissions, and roles

### 4.1 Shared authorization model

**PEMS requirement:** Use the shared permission and authorization engine, `DefinitionGrants`, `[PemsOperation]`, `PemsWorkflowContracts`, and central row-level security. A definition may hide an unavailable action, but the operation/service must still authorize and validate every request. Controllers, views, and job handlers must not become alternative policy engines.

Permissions should name the operation, not a job title. The Finance documents already use permission names such as `Finance.Journal.Post`, `Finance.Payment.Approve`, `Finance.Budget.Manage`, `Finance.SecurityAlerts.Manage`, and `Finance.Auditor.ReadOnly`. Before implementation, inventory the existing PEMS permission and grant model and map Finance permissions into it; do not assume these strings are already registered.

### 4.2 Proposed permission groups

The following is a **design proposal** for permission bundles, not an approved RACI or final role catalogue. Bundle permissions into roles only after the owner approves the RACI and toxic-combination matrix.

| Permission group | Intended boundary | Separation that still applies |
|---|---|---|
| Finance setup and policy | Maintain chart mappings, posting rules, thresholds, and effective-dated policies. | The person who changes a rule must not approve or post transactions governed by that change without independent review. Changes require version, reason, effective date, and approval evidence. |
| Journal maker | Create and submit draft/manual journals and attach support. | Cannot approve or post a journal they created or materially changed. |
| Journal approver/poster | Review and post eligible journals under the approved workflow. | Must be a distinct human identity from the maker; posted journals and lines are not editable/deletable. |
| Procurement/engineering reviewer | Perform only their required source or technical review (for example PO, receipt, IPC discipline sign-off). | A source review is not Finance posting authority. Reviewers cannot waive Finance accounting or period controls. |
| Treasury maker | Prepare payment orders, bank files, cheque records, and reconciliations. | Cannot independently approve and release the same payment or validate their own bank reconciliation override. |
| Treasury approver | Approve payment orders and permitted treasury actions under DoA. | Must satisfy amount, payee, bank-account, entity, and SoD checks at approval and again at export. |
| Vendor-bank finance reviewer | Validate beneficiary documentation and approve the finance review state. | Cannot be the requester/creator or the security approver for the same change if the three-actor model is selected. |
| Security reviewer | Review bank-account changes and investigate assigned security alerts. | Cannot clear their own related-party alert; critical false-positive closure requires independent second approval as proposed in doc 08. |
| Finance auditor | Read-only access to authorized entity-scoped evidence and reports. | No create, edit, approve, post, export-payment, resolve-alert, or permission-administration action. Every sensitive read/export is attributable. |
| Platform/IAM/DB operator | Administer the platform, identity grants, database, storage, backup, or deployment as separately assigned. | No Finance business permission by default. Privileged break-fix access is time-limited, approved, logged, and reviewed; an operator must not self-grant business rights. |
| Background service identity | Execute a narrowly scoped, registered job such as an approved posting rule, reconciliation scan, or notification. | Non-interactive, least privilege, unique identity per job purpose; cannot satisfy a human maker-checker step or act as a human approver. |

### 4.3 Identity attribution

Use the platform's canonical authenticated user identity as the principal for authorization and actor-distinctness checks. An employee/person record may be linked for organizational reporting, but it is not a substitute for a stable authenticated user ID. Record both only when the relationship is verified.

Doc 12 (`COR-02`, `COR-10`) identifies a mismatch between the draft Finance actor fields and the current PEMS `BaseEntity` fields/types. Before implementation, confirm the actual identity types and audit hooks in source. Do not compare `EmployeeId` to a string user ID or depend on a nonexistent `LastUpdatedBy` field. Service accounts must have an explicit principal type and cannot be counted as one of the distinct human actors.

### 4.4 Permission checks and denial behavior

- Check authentication, permission, entity scope, document state, approval policy, and SoD at the server operation boundary.
- Recheck mutable conditions at the final sensitive transition, not only when the form opened.
- Return the platform's standard forbidden/not-visible result without disclosing whether a hidden record exists. Do not include bank details, national identifiers, or internal evidence in an authorization error.
- Keep `allowedActions` and UI visibility aligned with the policy, while treating them as presentation only.
- Log a denied high-risk operation as a security event without logging secrets or unnecessary personal data.

## 5. Segregation of duties and approval lifecycle

### 5.1 Common approval invariants

The following are proposed baseline invariants for the Finance workflows:

1. Every approval is tied to an immutable document version or content hash, amount, payee, currency, entity, source document, and effective approval-policy version.
2. Any material change after approval (including amount, beneficiary, bank account, currency, source allocation, relevant posting rule, or legal entity) invalidates affected approvals and requires a fresh review.
3. Approvals are recorded as append-only workflow events: actor, effective identity, direct/delegated authority, permission and policy version, action, timestamp, decision, reason, and step-up evidence reference.
4. The system evaluates all direct and effective delegated grants for toxic combinations at action time. Holding more than one role does not make one user two distinct actors.
5. A veto or rejection blocks the transition until the defined correction/re-review path completes. It is not silently overridden by a later approval.
6. A service identity may perform only an automated step explicitly allowed by the workflow. It cannot provide an independent human approval.

### 5.2 Proposed maker-checker matrix

| Sensitive operation | Proposed minimum separation | Current status |
|---|---|---|
| Manual journal post | Creator/material editor differs from approving poster. | Hard SoD is proposed in doc 05; actor field and platform identity mapping must be corrected (`COR-02`). |
| Posting-rule or chart/policy change | Maker differs from independent approver; new policy version has an effective date. | Maker-checker and step-up are proposed in doc 05; authorized policy owner and exact threshold governance remain open. |
| Payment order | Creator differs from approver; payee/bank account and amount are rechecked at export. Urgent payment follows a separate documented approval path. | DoA and step-up are proposed in doc 07; exact approvals and urgent-payment authority need owner disposition (`COR-10`). |
| Vendor bank-account change | New or changed account starts pending; finance and security reviews are separate; active details are never edited in place. The draft's three-distinct-actor rule (creator, finance approver, security approver) is a safe proposal. | Doc 07 proposes three distinct actors; doc 12 still requires an owner decision on the executable SoD matrix. Do not call the count approved until resolved. |
| Budget creation/amendment/transfer | Requester/maker differs from the approver; transfer records both source reduction and destination increase under one authorized workflow. | Workflow and permissions are proposed in doc 07; amount tiers, emergency overrides, and exact role map are open. |
| Period close/reopen | Close/reopen request is distinct from approval; reopening requires reason, affected periods, impact report, and elevated review. | Step-up/dual control is proposed in docs 05 and 08; approver matrix and permitted reopening conditions are open. |
| Contractor IPC posting/retention release | Technical, procurement/contract, and financial duties remain distinct; release needs required legal evidence and a separate financial approval. | Workflow/step-up are proposed in doc 07; legal prerequisites require current source validation (`COR-13`). |
| Asset disposal/scrap | Engineering, finance, and security evidence are distinct; disposal cannot be finalized by the requester alone. | Three-review model and step-up are proposed in doc 08; exact RACI and emergency path remain open. |
| Critical alert false-positive closure | Assigned investigator differs from second approver; related employee/vendor cannot close their own alert. | Proposed in doc 08; define the exact alert severity policy and review deadline. |
| Bank-statement manual match/override | Importer differs from the user who confirms material manual matches or adjustments. | Needs explicit workflow and amount/materiality thresholds before implementation. |

This matrix is the recommended minimum control set for owner review. It does not assign individual employees, decide approval tiers, or replace a formal finance RACI.

### 5.3 DoA and reference-data governance

The design places annual procurement thresholds and DoA rules in effective-dated `ReferenceData` (docs 04 and 07). Before these values govern a live transaction:

- each threshold/rule has an identified source, jurisdiction/entity applicability, effective period, calculation basis, and source-validation status;
- only an approved policy-maintainer can draft a new version; an independent approver activates it;
- historical transactions retain the policy version used at request and approval time;
- an in-flight workflow does not silently inherit changed thresholds; the policy must state whether it continues under its start version or is re-evaluated;
- invalid, missing, expired, or conflicting rules fail closed for the affected sensitive transition and surface an actionable configuration error;
- no person can raise their own DoA limit or approve the policy that grants their own authority.

**Open decision:** identify the policy owner, independent approver, source-of-truth for annual limits, required step-up, and treatment of in-flight approvals after a policy update.

### 5.4 Delegation

Delegation is a design proposal requiring owner approval. If enabled, it must be:

- explicit, time-bound, revocable, entity- and operation-scoped, and limited to the delegator's authority;
- approved by an independent person where the delegation grants a sensitive approval permission;
- evaluated together with the delegate's existing roles and other active delegations for SoD conflicts;
- recorded with both the authenticated delegate and the authority source; the delegate remains accountable for the action taken;
- invalidated immediately on expiry or revocation; no backdating or retrospective approval;
- unable to delegate permission administration, security-key administration, audit-log control, or the right to approve the delegation itself unless a separate owner-approved policy explicitly says otherwise.

If the platform cannot resolve current delegation state at the sensitive transition, it must deny the action. The workflow should require re-review where a delegated approval has expired or been revoked before the transaction is finalized.

### 5.5 Break-glass and urgent transactions

“Urgent/out-of-queue” and “break-glass” are not blanket control bypasses. The proposal is:

- require a named emergency reason, business impact, requested operation, amount, payee, and supporting evidence;
- use a separate permission available only to a small, owner-approved group and a fresh WebAuthn step-up bound to the exact operation and transaction version;
- require an independent second approver for payment release; alert Security and the finance owner immediately and record the queue bypass;
- keep the normal beneficiary verification, entity scope, accounting-period, sanctions/eligibility (where applicable), and immutable journal controls in force;
- prohibit self-approval, policy editing, changing the bank account, or weakening limits within the same break-glass action;
- require post-event review by an independent reviewer within an owner-set time limit; failure to review remains an open incident, not an automatic closure.

If the required authentication factor, permission service, approval service, or audit store is unavailable, the default is to stop the sensitive action. Any alternative manual procedure must be separately approved, documented, numbered, and reconciled back into PEMS.

**Open decision:** allowed emergency operation types, eligible approver roles, maximum amount, monthly limit, after-hours coverage, review deadline, and whether any manual fallback is acceptable.

## 6. WebAuthn step-up for sensitive actions

The Finance design references WebAuthn Step-Up for payment approval, guarantee release, retention release, period actions, and asset disposal (docs 05, 07, 08). Treat step-up as an additional proof at the final sensitive transition, not a replacement for authorization or maker-checker.

Proposed acceptance conditions:

- the challenge is fresh, single-use, and bound to the authenticated user, exact action, entity, target document version, amount/payee where relevant, and approval policy version;
- changing the document after a challenge or approval invalidates the challenge and affected approvals;
- the audit event stores a reference/result and verification time, never an authenticator secret or private key;
- replay, expired challenge, mismatched actor, unavailable verification, or credential revocation denies the action;
- step-up failure does not fall back silently to password-only approval.

**Open decisions:** which actions require step-up, freshness window, enrollment/recovery policy, supported authenticators, lost-device handling, and whether a separately approved break-glass procedure exists. Verify actual shared PEMS WebAuthn capabilities before treating the Finance document's `stepUp` declarations as implemented.

## 7. Vendor bank data and payment-file controls

### 7.1 Vendor-bank lifecycle

Use the doc 07 status lifecycle (`PendingFinance`, `PendingSecurity`, `Active`, `Rejected`, `Suspended`) as a proposal. A change to an active IBAN must create a new pending version; never overwrite the account details that a previously approved payment used.

Before a payment order can be approved or exported:

1. Confirm the beneficiary is the intended vendor or employee in the same configured entity.
2. Confirm the bank account is active and has all required independent approvals.
3. Snapshot the beneficiary/account identifier and the minimum details required for the payment instruction onto the immutable payment version.
4. Revalidate account status, ownership, approval version, amount, and document state immediately before file generation/export.
5. If any value changed or the account became suspended/rejected, invalidate approval and stop export pending a new review.

The database relationship must prove that the selected bank account belongs to the same payee and entity. A UI dropdown filter or a composite relationship not backed by a verified invariant is insufficient (`COR-08`). Do not put full IBAN, national ID, or account number in routine logs or broad dashboards; mask by default and reveal only with an authorized, audited purpose.

### 7.2 Offline bank and tax exchange

**Recorded owner direction:** no online connector. The Finance boundary is controlled offline export/import, including any bank payment file or tax/TSP payload. “Offline” means the application does not send the file or data to an external endpoint; it does not mean the exported file is safe to disclose.

Recommended lifecycle:

`Prepared → Validated → Approved → Exported → Manually transferred outside PEMS → Response/imported → Reconciled`

- Each export/import batch records a stable batch ID, format/schema version, entity, source document IDs, row count, total amount/currency, creator, approver, timestamps, file hash, and outcome.
- Generate the file only from a fully approved immutable batch. A changed order requires a new approval and file version.
- Store files through the shared protected file-storage service; do not place them in `wwwroot` or expose a public URL. Use existing upload policy/guard controls on import.
- Validate format, encoding, schema version, entity, row-level totals, duplicate identifiers, malware policy, and size before accepting an import. Invalid or partially parsed files are quarantined and cannot post or settle anything.
- Imports are idempotent. Re-importing the same file or bank response cannot create a second payment, statement match, tax submission, journal, or settlement.
- An imported status is not proof of settlement. Reconcile bank responses/statements and exceptions to the original approved batch; keep unmatched and rejected lines visible until resolved.
- Show a user the destination and sensitivity of an export before download. Restrict export permission separately from read permission and log each download.
- Encrypt export files using an owner-approved offline transfer method when they leave the controlled host. Do not package the decryption secret alongside the file.
- No HTTP client, callback, telemetry, cloud OCR/LLM, CDN, or online license/update check is permitted in the production Finance path (PEMS guideline 01 §5; `COR-14`).

**Open decisions:** accepted bank file formats and versions, approved transfer media/procedure, encryption and key exchange method, retention/destruction rules, who may export/import, and response-file acceptance criteria.

## 8. Data protection, secrets, and cryptographic evidence

### 8.1 Data classification and minimization

Finance data includes payment instructions, IBANs, national/economic identifiers, tax IDs, payroll-derived values, contracts, attachments, and security investigations. Until the owner adopts a full classification scheme, treat these as confidential and apply least privilege.

- Collect and retain only fields needed for the documented finance, legal, or audit purpose.
- Mask bank and national identifiers in ordinary list/report views; require an explicit permission and audit event for full display or export.
- Limit access to `EvidenceJson`, conflict-of-interest matches, payment files, payroll inputs, and investigation notes to designated roles.
- Do not put secrets, private keys, full bank details, personal identifiers, or confidential evidence in logs, error responses, Jira, or chat (PEMS guideline 01 §§4, 6).
- Apply the shared central row-level filter to reads and AI tools; local AI remains on-premises and must use the same permission/scope as a human-readable report.

### 8.2 Encryption and secret handling

**PEMS requirement:** environment-specific non-secret settings belong in `env/<name>.env`; secrets belong in ignored `env/<name>.secrets.env` or environment variables. No real secret or key may be committed or logged.

**Design proposal:** encrypt protected database backups, file storage, and offline transfer files using keys managed outside the Finance database and outside the exported data package. Protect internal connections with the deployment's approved transport security. Do not invent a key vault or platform capability: select the key-protection mechanism based on each supported on-premises deployment model.

For HMAC or signing keys used by ledger, audit, or alert evidence:

- store only key version/reference and the resulting MAC/signature in Finance records, never the secret key;
- provision separate keys per environment, restrict access to a separate operations/security function, and document generation, rotation, revocation, backup, and restoration;
- retain historical verification keys for the required audit-retention period, with access logged and tested;
- include the key version and canonicalization/schema version with evidence;
- treat a failed verification as a high-severity integrity incident: preserve the evidence, block affected posting/export/closure, and require independent investigation;
- never claim that a database-local HMAC prevents a privileged database administrator from tampering if that administrator can also obtain the key or rewrite the evidence.

**Open decisions:** cryptographic algorithm/key custody for each deployment, key custodian and approver, rotation cadence, historical key retention, field-level encryption needs, and how the independent integrity anchor is protected. The design documents mention SQL Ledger and `RowHmac` as alternatives; select one documented threat model and do not imply they are interchangeable.

## 9. Audit trail and incident evidence

### 9.1 Required event evidence

For every create, material change, approval, rejection, posting, reversal, payment export, import, reconciliation override, period lock/reopen, policy change, delegation change, privilege grant, alert disposition, and protected-file access, preserve an attributable event containing as applicable:

- canonical actor ID; effective employee mapping if verified; delegate and delegation ID if used; service identity if automated;
- action and result, timestamp in UTC, PEMS trace ID, entity scope, document ID/version, and source-event identity;
- permission, workflow, DoA/policy, and rule versions used for the decision;
- required reason and controlled evidence references (file key and hash; avoid copying file contents into the event);
- step-up verification reference/result for actions that require it;
- prior and resulting state references sufficient to reconstruct the state transition without storing unnecessary personal data.

Do not silently edit or delete these events. Corrections append a superseding/correction event with an actor, reason, and link to the original. Posted journals and lines are neither hard-deleted nor soft-deleted; reversals are new linked entries (`COR-02`).

### 9.2 Integrity and privileged-access boundary

Append-only application behavior, SQL Server Ledger, HMAC, protected logs, and independent signed/hash checkpoints have different threat coverage. The implementation must state which mechanism is chosen, who controls its keys, whether a DBA can alter both data and evidence, and how tampering is detected after restore. A hash chain without an independently protected anchor can be rewritten by a sufficiently privileged operator.

Privileged database, storage, identity, and key-management access must be individually attributable and reviewed. Where the platform supports it, use separate admin identities, time-limited elevation, dual approval for emergency access, and exportable local evidence. Application audit events are not a substitute for host/database security logs.

### 9.3 Security alerts and investigations

`FinControlAlerts` is proposed to be append-only and to hold evidence, owner, status, and resolution. Before implementation, define a case lifecycle, response owner, severity-based handling time, evidence visibility, false-positive review, escalation, retention, and audit closure. A related employee/vendor cannot resolve their own alert. Critical false-positive closure requires an independent second approver as proposed in doc 08; the first reviewer cannot approve their own closure.

An alert, anomaly score, OCR extraction, or AI output is a review signal only. It cannot approve, post, block a lawful transaction permanently, or close an investigation without the authorized human workflow. Record model/rule version and evidence for any analytic finding. Avoid labeling a person or vendor as guilty based solely on a match or score.

## 10. Backup, recovery, and continuity

### 10.1 Required recovery coverage

The recoverable Finance service comprises more than SQL rows. A recovery plan must account for:

- Finance database and transactionally consistent journal/subledger/outbox/approval state;
- protected files and attachments referenced by their file keys, including import/export evidence;
- application definitions and Finance reference-data versions required to interpret historical records;
- audit/log evidence and integrity keys or key references required to verify it;
- environment configuration and secrets needed to restore service, managed outside source control;
- job schedules/leases and integration/import queues, with safe replay behavior.

A database restore without its corresponding protected attachments or verification keys is not a complete Finance recovery. A file restore without matching database manifests and hashes must be quarantined pending reconciliation.

### 10.2 Backup and restore controls

**PEMS requirement:** real-data update paths take a database backup before migration and stop if the backup fails (PEMS guideline 01 §3). Finance release procedures must also preserve the related protected files and demonstrate the recovery path before production use.

**Design proposal:** encrypt backups, store a copy separately from the primary application/database failure domain, restrict restore rights, record backup job results locally, and perform scheduled restore exercises. Verify ledger/audit integrity and reconcile file manifests after restore. Restore to an isolated environment first; do not point restored code at a live bank/tax transfer directory or enable automatic replay before duplicate-safety checks pass.

Outbox and import jobs must resume idempotently after recovery. Sensitive payment/tax exports must not be re-exported automatically simply because the service was restored. Require a human reconciliation of the export batch's prior status before retrying an external manual transfer.

**Open decisions:** RPO, RTO, backup frequency, retention, off-site/on-site media, restore-test interval, key custody/escrow, manual continuity steps, recovery approver, and the authority to resume payment exports after an incident. No numeric target is assumed here.

## 11. Deployment and operating responsibilities

The following responsibility split is a **proposal** for owner and operations review. It is intended to keep Finance business approval separate from platform administration.

| Responsibility | Proposed accountable function | Required separation/evidence |
|---|---|---|
| Finance policy, chart, posting, DoA, and accounting-rule approval | Finance policy owner / designated controller | Approved, effective-dated version; independent maker-checker for changes; source references for legal rules. |
| Finance role catalogue and permission mapping | Product/IAM owner with Finance and Security review | Tested toxic-combination matrix; grant/revoke history; no self-grant by an operator. |
| User lifecycle and delegation | IAM administrator | Time-bound grants, separate approval for sensitive permissions/delegations, periodic access review. |
| Vendor-bank verification and alerts | Finance reviewer plus Security reviewer | Distinct actor evidence; assigned case owner; unresolved alerts remain visible. |
| Application release and migration | PEMS release/operations function | Approved package, migration backup, change record, offline artifact validation; deployment never changes passwords. |
| Database/file storage/keys/backups | Separate operations custodians | Least privilege, time-limited elevation, independent audit evidence, tested restore; no routine Finance posting permission. |
| Incident response and return to service | Security lead with Finance owner and platform operations | Preserve evidence, contain affected permissions/exports, reconcile outstanding files and outbox, approve controlled resumption. |
| Independent audit access | Designated independent auditor | Read-only and entity-scoped access, export/download audit, no role or policy administration. |

The exact named owners, on-call coverage, approval thresholds, escalation contacts, and support access rules are **open decisions**. Do not expose a shared administrator account as a substitute for this operating model.

### 11.1 Release and configuration controls

- Use only on-premises/offline-compatible dependencies and assets; no CDN, external runtime call, telemetry, or online validation (PEMS guideline 01 §5).
- Keep environment-dependent values in the environment files and secrets only in the corresponding ignored secrets file or environment variables. Confirm the required environment keys exist for each supported deployment without exposing values.
- Validate that the selected Finance entity, chart/template, effective-dated rules, permission grants, workflows, file policies, and key references are present before enabling Finance operations.
- Disable or fail closed for incomplete configuration; do not seed broad production roles, credentials, or approval thresholds as a hidden fallback.
- Before migration on a real-data deployment, create the required backup and stop if it fails. Never change passwords or accounts as part of deployment (PEMS guideline 01 §3–6).
- Roll back by the documented release/database recovery process. Do not restore only the database while leaving file storage or cryptographic evidence at a different point in time.

### 11.2 Operational monitoring without telemetry

Use local, access-controlled operational logs and dashboards. Monitor at least: failed backups/restores; database or file-store capacity; integrity-verification failures; outbox dead letters and age; failed imports; duplicate/rejected file batches; stale approvals; failed step-up; expired/delegated grants; critical open alerts; repeated authorization denials; unreconciled bank lines; pending manual external transfers; and job failures.

Monitoring must not transmit telemetry outside the deployment. Logs use PEMS trace IDs and structured events; secrets, full account details, national identifiers, payroll data, and raw sensitive file payloads are excluded or masked. Define local retention and access review before production.

## 12. Security acceptance cases

These are design acceptance cases for the future implementation and QA plan. They are not claimed as executed tests. Each case must be implemented in the appropriate service, database, API/file, and workflow test layers; browser checks are additional where a user-visible flow is involved.

| ID | Given / when | Expected result |
|---|---|---|
| SEC-ACC-01 — Server authorization | A signed-in user lacks `Finance.Payment.Approve`; they call the approval operation directly rather than using the UI. | The service denies the operation; no state or journal changes; no sensitive record details leak; the denial is attributable in protected logs. |
| SEC-ACC-02 — Single-entity boundary | The deployment is configured for entity A; a caller supplies entity B in a form, API, report, export, background job payload, or attachment request. | The server rejects the mismatch or resolves only A; no data from B is read, written, counted, exported, or attached. Missing/ambiguous configured entity fails closed. |
| SEC-ACC-03 — Future entity gate | Two legal entities exist in a test fixture; a source document, financial row, child row, report, or file belongs to B while the request is scoped to A. | Cross-entity read/write/export/workflow/reconciliation is denied; database or equivalent integrity rules reject mismatched references; the second-entity feature cannot be enabled before all gate evidence is approved. |
| SEC-ACC-04 — Maker cannot approve own journal | The same canonical user creates or materially edits a manual journal and attempts to submit/post it, even through a second role or employee profile. | The post is blocked by service/workflow SoD; UI visibility does not change the result; actor identities are compared using the verified canonical user mapping. |
| SEC-ACC-05 — Service identity is not a second person | A background service posts an event and the workflow tries to count that service account as the independent human approver. | The workflow rejects it; service identities can execute only the separately granted automated step. |
| SEC-ACC-06 — Delegation expiry/revocation | A delegate submits an approval after expiry or revocation, or their combined direct/delegated grants create a toxic combination. | The operation is denied at transition time; delegation history and denial are retained; no approval is backdated. |
| SEC-ACC-07 — Break-glass boundary | An emergency user requests an out-of-queue payment but lacks second approval, required step-up, valid beneficiary, or required audit store. | No payment export/post occurs; normal SoD, beneficiary, entity, period, and journal invariants remain active. A valid exception records reason, actor, second approver, step-up evidence, alert, and required retrospective review. |
| SEC-ACC-08 — Payment mutation after approval | A payment amount, payee, bank account, currency, allocation, or entity changes after approval/step-up. | The previous approval/challenge is invalidated; export is blocked until revalidated and reapproved. |
| SEC-ACC-09 — Vendor bank account ownership and race | A payment targets another vendor's account, an account from another entity, an inactive account, or an account suspended after approval but before export. | Database/service checks reject the target; export revalidation catches the state change; no file is generated. |
| SEC-ACC-10 — Vendor bank checker separation | A creator or one reviewer attempts to perform the other approval stage for the same account change. | The action is rejected according to the owner-approved actor count; all stages are attributable. If the three-actor model remains undecided, this case blocks production enablement. |
| SEC-ACC-11 — Offline boundary | Finance creates a TSP/bank export or imports a response while external networking is unavailable or monitored. | The workflow uses only local file generation/import; no external request is attempted; a rejected/duplicate import cannot post or settle a transaction. |
| SEC-ACC-12 — Malformed/tampered file | An uploaded file has an invalid schema/version, changed checksum, wrong entity, duplicate batch, malformed totals, disallowed size/type, or malware finding. | The file is rejected or quarantined before processing; no partial posting occurs; the response reveals no sensitive parser details; the attempt is auditable. |
| SEC-ACC-13 — Duplicate bank response | The same response file or transaction identifier is imported twice, including after process restart/timeout. | Processing is idempotent; no duplicate payment, settlement, journal, or reconciliation match is created. |
| SEC-ACC-14 — Protected data | A user without explicit sensitive-data/export permission requests full IBAN, national ID, payroll detail, alert evidence, or attachment. | Access is denied or values remain masked; an authorized reveal/download is logged with purpose and actor; the file remains in protected storage. |
| SEC-ACC-15 — Integrity key unavailable or evidence changed | HMAC/signature validation fails, the key version is unavailable, or a chain/checkpoint does not verify. | A high-severity incident is raised; affected posting/export/close is blocked according to policy; evidence is preserved; no automatic rewrite or “repair” hides the mismatch. |
| SEC-ACC-16 — Posted record immutability | A user, API, import, admin UI, or cleanup job attempts hard delete, soft delete, or update of a posted journal or line. | The attempt is denied by service and persistence constraints; a correction uses a linked reversal/correction event; audit history remains available. |
| SEC-ACC-17 — Alert conflict | An employee/vendor named in a critical alert attempts to clear it, or an investigator attempts to approve their own false-positive closure. | The action is denied; an independent second reviewer is required; all evidence and disposition versions remain auditable. |
| SEC-ACC-18 — Recovery consistency | The database is restored but referenced files or verification keys are missing/mismatched, or outbox/import jobs resume after restore. | Finance remains restricted until reconciliation; files are quarantined as needed; jobs resume idempotently; payment exports do not automatically repeat. |
| SEC-ACC-19 — Secret/log exposure | A failed payment, upload, authorization, or restore produces logs/errors. | No passwords, keys, connection strings, full bank details, national IDs, or raw confidential payloads appear in logs or client errors; trace ID remains available for support. |
| SEC-ACC-20 — Operator separation | An infrastructure/database operator attempts a Finance approval or self-grants that permission. | The action is denied; elevated access requires the approved, time-limited path and is independently reviewed; administrative access is attributable. |

## 13. Open decision register

The following decisions should be closed before security-sensitive Finance workflows are baselined:

| ID | Decision required | Suggested default for review |
|---|---|---|
| SEC-D01 | Approve the Finance RACI and exact permission/role catalogue. | Permission groups map to shared PEMS permissions; one accountable owner per outcome; no role name bypass. |
| SEC-D02 | Approve actor counts and SoD combinations for payments, vendor bank changes, manual journals, budget changes, period reopen, IPC/retention, asset disposal, and alert closure. | Maker-checker for all material actions; vendor-bank creator/finance/security are three distinct people if operationally feasible; any alternative needs documented compensating control. |
| SEC-D03 | Define identity source and employee-to-user mapping for actor distinctness. | Canonical authenticated user ID is authoritative; employee ID is a verified attribute, not a second identity. |
| SEC-D04 | Approve DoA source, maintainers, independent approvers, annual versioning, and in-flight transaction behavior. | Source-backed, effective-dated rule versions; two-person activation; missing/stale rule fails closed. |
| SEC-D05 | Decide whether delegation and break-glass are in launch scope; define limits, approvals, expiration, and retrospective review deadline. | Time-bound and narrow; no bypass of entity, beneficiary, posting-period, audit, or human second-approval control. |
| SEC-D06 | Decide which actions require WebAuthn step-up and the enrollment/recovery/lost-device path. | Require at final transition for payment release, bank-account activation/change, journal/period controls, guarantee/retention release, and disposal; fail closed if unavailable. |
| SEC-D07 | Select key custody, HMAC/ledger mechanism, rotation, archival verification, and DBA threat boundary. | Keep integrity keys outside the database; document an independent anchor and tested historical verification. |
| SEC-D08 | Approve data classification, masking, export/download grants, retention, and investigation-evidence access. | Treat financial identifiers and alert evidence as confidential; least privilege; logged full-value reveal/download. |
| SEC-D09 | Approve offline file formats, transfer method, encryption/key exchange, import authority, and retention/destruction. | Export/import only; separate approval from transfer; immutable batch manifest and hash; encrypted transfer where files leave controlled storage. |
| SEC-D10 | Set backup frequency/retention, RPO/RTO, restore-test interval, key escrow, and recovery authority. | No numeric targets until operations and Finance agree them; test DB, files, keys, definitions, and safe queue replay together. |
| SEC-D11 | Assign named operational owners and on-call escalation for security, Finance, IAM, release, storage, database, and recovery. | Separate Finance approval from platform/DB operations; no shared admin accounts. |
| SEC-D12 | Approve security incident severity, response times, evidence access, and resumption criteria after suspected fraud or key compromise. | Stop affected exports/posting, preserve evidence, reconcile outstanding files, require independent approval before resumption. |

## 14. Traceability

| Control area | Finance design references | Review register / PEMS rules |
|---|---|---|
| Single entity now; multi-entity later | `04-pems-architecture-and-roadmap.md` D3; `05-phase1-technical-design.md`; `07-phase2-technical-design.md` | `12-consolidated-review-and-correction-register.md` COR-03; PEMS guideline 01 §1 central RLS |
| Server-side permission and scope | `04-pems-architecture-and-roadmap.md` definitions and `[PemsOperation]`; docs 05–08 | PEMS guideline 01 §§1, 6; guideline 08 REST API rules 13–15 |
| Journal immutability/actor identity | `05-phase1-technical-design.md` §§3–5 | COR-02; PEMS guideline 01 §§2, 6 |
| Posting idempotence/recovery | `05-phase1-technical-design.md` Outbox; `11-taskforce-upgrade-proposals.md` UPG-PLAT-01 | COR-05 |
| DoA, vendor bank, payments, cheque/guarantee, IPC | `07-phase2-technical-design.md` §§3–6 | COR-08, COR-10, COR-13 |
| Alerts, executive/auditor access, asset disposal | `08-phase3-phase4-technical-design.md` §§3–6 | COR-10, COR-16, COR-17 |
| Strict offline export/import | `04-pems-architecture-and-roadmap.md` D4; `08-phase3-phase4-technical-design.md` tax exports | COR-14; PEMS guideline 01 §5 |
| Settings/secrets, files, backups, deployment | Finance export/attachment and HMAC designs | PEMS guideline 01 §§3–6; guideline 05 deployment/database recovery |

## 15. Baseline reconciliation notes

This document records the intended security/operations baseline for the next Finance design pass. It does not modify docs 04–08. Before implementation planning, reconcile those documents so they no longer state multi-company-from-day-one or optional outbound TSP connectivity, and so their actor fields, SoD rules, bank-account invariants, audit protections, and operations assumptions match the decisions in this file and the correction register.

The Finance review register says this review is not implementation approval. Security acceptance cases in §12 remain design cases until converted into issue-linked tests and QA evidence through the PEMS work-block process.
