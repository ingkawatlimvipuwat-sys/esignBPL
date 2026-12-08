# Internal Document Management and Electronic Signing

**Agent handoff design — 2026-11-03 — Draft v1**

Status: planned, not implemented or deployment-verified. This document is the design record for the initial build. It consolidates the product discussion; no existing application or server configuration has been inspected.

Provenance: **Confirmed** means explicitly supplied or accepted by the user in the planning conversation. **Proposed** means an implementation default supplied by the assistant. **Open** means a decision still needs an owner. Do not treat proposed technology or policy as an approved production configuration.

## 1. Outcome and scope

Build a central register for company documents with controlled access, searchable metadata, preserved versions, and a traceable activity history. Support both uploaded scans of physically signed documents and electronic signing of eligible internal memos and reports.

Executives must be able to review and sign away from their desks, including on phones and pen-enabled tablets. Departmental admins own filing and physical-document verification. Lexagle is a capability and UX reference, not a requirement to reproduce its complete contract-management feature set.

Deliver the archive first, the physical-document workflow second, and electronic signing third. Preserve an integration boundary for a future homegrown company platform.

### Confirmed context

- Most source documents already exist as PDFs.
- Only internal memos and some reports are approved for electronic signatures. Other document types require physical signatures.
- Signed documents currently lack a central location and consistent sorting or evidence history.
- Normal signing practice is lowest to highest, for example admin → supervisor → manager → VP → MD. Actual routes must remain adjustable.
- Senior signatories may be added later or released for signature after earlier approvals.
- The MD must see all documents, without document-level exceptions.
- VPs see documents by default unless explicitly excluded by person or group.
- Creators and signatories gain document visibility, subject to exclusions; additional sharing can target a person or role.
- Departmental admins manage filing and verification.
- A Windows Server is available for storage only. A VPN already exists.
- No current company identity platform is available. A homegrown platform is in development; technology selection is free.
- Approved-device restriction and security keys/authenticators were raised as options, not finalized requirements.

### Initial exclusions from scope — proposed

No document authoring suite, contract negotiation, native mobile apps, offline signing, automated legal-validity claims, external signatories, AI classification, or migration of unidentified historical archives. Support direct archive upload for historical documents. Do not enable electronic signing for every document type by default.

## 2. Roles and authorization

Separate permission to view from permission to upload, edit metadata, change access, manage routes, verify physical scans, sign, export evidence, or administer the system. Role names are configurable; business permissions must not depend on hardcoded display titles.

| Actor | Visibility | Operational responsibilities |
|---|---|---|
| MD | All documents after authentication | Signing and other actions require their corresponding permissions |
| VP | All documents unless explicitly excluded | Signs assigned documents when released |
| Departmental admin | Own department unless restricted | Registers, classifies, routes, files, verifies physical scans |
| Creator | Created documents unless excluded | Submits and tracks requests |
| Signatory | Assigned documents unless excluded | Signs only an active assignment for the correct version |
| Explicitly shared person/group | Granted documents unless excluded | View by default; other actions granted separately |
| Secretary/future role | Configurable; exact breadth is open | Coordination and visibility do not imply signing on another person's behalf |
| Technical administrator | No automatic business visibility | Operates infrastructure and account administration |

### Proposed access evaluation order

1. Require an active authenticated account. Fail closed if identity or policy evaluation is unavailable.
2. An authenticated MD is allowed to view every document, regardless of exclusions.
3. For every other account, a matching individual or group exclusion denies access.
4. Otherwise allow view for a VP, authorized departmental administrator, creator, assigned signatory, or explicit person/group grant.
5. Deny if no grant applies.
6. Independently check the requested action, document state, assignment, and version.

MD access is a business-view exception, not a bypass of authentication, disabled-account checks, or signing requirements. Restrict and audit who can assign the MD role.

Use the same policy for search, counts, dashboards, previews, thumbnails, text extraction results, downloads, exports, notifications, and API calls. Do not reveal excluded titles through notification payloads or search facets. Resolve current access before delivering a notification. Do not cache authorization indefinitely in a login session.

### Sharing and classification

Provide a dedicated “Who can access this document?” panel with person/role pickers and a separate exclusion list. Search tags never grant access. Comment mentions must not silently grant access.

Classification labels are proposed: General internal, Department restricted, Confidential, Highly restricted. The final relationship between classification and baseline grants is **open**. Until settled, use classifications as labels and explicit ACLs as the access authority; do not silently make “General internal” visible to all staff. No classification can hide a document from the MD.

Only users with delegated sharing authority can modify grants or exclusions. Default proposal: departmental admins manage their own department's documents; a designated records administrator handles cross-department exceptions. Final sharing authority needs confirmation.

An excluded person cannot hold an active signing assignment. Reject attempts to add them with an explanatory conflict. If access is removed from a pending signatory, require an atomic route adjustment or pause the request. Preserve prior signatures and historical actions. Revocation cannot retrieve already downloaded copies.

## 3. Document workflows and states

### Registration common to both paths

1. Employee/admin uploads a PDF, title, department, type, document date, confidentiality label, and optional description/deadline.
2. Assign immutable internal ID and readable reference, for example DOC-2026-000123. Keep source filename as metadata.
3. Quarantine and validate the upload before making it available. Record server timestamp, uploader, byte length, media type, and SHA-256 checksum.
4. Departmental admin confirms classification, owner, signature method, required participants, and attachments.
5. Release the appropriate workflow. Incomplete records remain drafts.

Readable references need unique generation under concurrency; do not promise gapless numbering. Store timestamps in UTC and display the selected timezone. Keep document date, claimed signing date, upload time, and verification time distinct.

### Physical signature path

Draft → Awaiting physical signatures → Scan uploaded → Awaiting verification → Completed.

Register before printing where practical. Print a reference/QR identifier without altering required form content. A QR must resolve through authenticated access and must not embed confidential metadata.

An admin uploads the signed scan, records stated signatories/signing dates, checks completeness and correspondence to the paper, and records the original's custodian and storage location. Verification failure returns it for correction. Record exactly what was checked; do not represent visual inspection as cryptographic proof of signer identity.

Allow “Upload existing signed document” for historical records. Mark provenance as imported; unknown dates and signatories remain explicitly unknown. Do not fabricate prior workflow events. Upload timestamp proves receipt by the system, not the actual paper-signing time or authenticity.

### Electronic signature path

Draft → In progress → Completed, with Returned for correction, Rejected, and Cancelled branches.

Configure eligible types centrally. For mixed document packages, include every material attachment in the frozen version manifest. Changing substantive attachments requires a new approval version just like changing PDF content.

Support three route modes:

- **Ordered stages (default proposal):** all required people in a stage must sign before the next stage opens; a stage may contain multiple parallel signatories.
- **Manual release:** an authorized coordinator releases the next stage.
- **Any order:** all assignments are released immediately.

The usual stage template is admin → supervisor → manager → VP → MD, but do not require all ranks or infer an individual's authority from a title string. Being assigned grants visibility immediately; it does not release the signing action.

Allow later signatory additions with an audited route revision. An explicit `route_finalized` flag prevents premature completion: a document completes only when the route is finalized and all required active assignments for the current version are signed. Before that, display “All currently assigned signatures collected; route not finalized.” Adding a participant to an already completed document requires an explicit new workflow revision; never silently rewrite the completion record.

Returning for correction pauses outstanding assignments. Content revision creates a new version and requires fresh signatures; retain all earlier versions and signatures. Rejection stops the request. Reassignment records the actual replacement signer and authority; nobody signs using another person's identity. Final delegation policy is open.

### Signing transaction — proposed contract

The server verifies identity, current permission, eligibility, active assignment, released stage, document version, and current workflow revision. The user previews the complete document, enters a pen/finger/mouse signature, and explicitly confirms signing. Use idempotency keys and concurrency checks to prevent duplicate actions or signing stale content.

Bind evidence to the base PDF and material-attachment manifest hashes, assignment, actual signer, server time, authentication context, intent confirmation, and route revision. Reauthenticate according to the approved security policy.

Do not render each concurrent signer directly into a shared PDF. Capture independent signature evidence and generate a deterministic final artifact, or select a proven PDF-signature implementation that serializes incremental signing correctly. The final mechanism is an open engineering decision before Stage 3. An image placed in a PDF alone is not sufficient evidence. Do not claim certificate-backed PDF signatures, trusted timestamps, or legal compliance unless actually implemented and assessed.

If final PDF generation fails, show “Signatures collected; finalization pending,” retry safely, and do not claim completion until the final artifact and evidence manifest are durable.

## 4. User experience

Responsive browser application; test actual iPhone/iPad, Apple Pencil, Android stylus, Windows pen, mouse, and touch devices selected for the pilot. Specific device compatibility has not yet been verified. Do not require a pen to navigate or sign.

Primary screens:

1. **My actions:** ready-to-sign items, correction requests, admin verification work.
2. **My requests:** status, current responsible person/stage, missing signatures, deadlines.
3. **Document register:** permission-filtered search and saved views by department, type, date, owner, signature method, status, and tags.
4. **Document detail:** PDF preview, metadata, attachments, signing route, activity history, versions, and access panel.
5. **Admin settings:** document types, eligibility, route templates, departments, roles, and membership.

On mobile, make the document readable, signature fields navigable, and controls usable by touch. Provide a large signature area and a clear confirmation. Do not label a request as signed while it is only queued locally. Initial release requires connectivity; keep sensitive documents out of persistent browser caches and offline service-worker caches.

Search starts with metadata and extracted PDF text. Add OCR for scans through background jobs. Permission filtering must happen before search results, excerpts, counts, or facets reach the client. Notifications should link to the app rather than attach PDFs.

## 5. Deployment architecture — proposed

```text
Office/VPN-connected browser
          | HTTPS
          v
Application host: React UI + ASP.NET Core API + background worker
          |                     |
          v                     v
PostgreSQL database      Private Windows Server file share
          |
Identity-provider integration; future company-platform integration

Separate protected backups cover database, files, identity configuration,
application configuration, and recoverable cryptographic key material.
```

Existing Windows Server remains storage-only. Provision an additional application host/VM; OS, sizing, deployment packaging, internal DNS, certificate issuance, and VPN routing require IT confirmation. PostgreSQL must use suitable database storage, not the document SMB share.

Suggested stack: React/TypeScript frontend, ASP.NET Core backend, PostgreSQL database, established OpenID Connect identity provider, filesystem storage adapter targeting the private share. Select supported versions at implementation time and commit lockfiles. These are recommendations, not installed components.

Use a modular monolith with Identity/Access, Register/Storage, Workflow/Signing, Evidence, and Integration modules. Domain logic must not depend directly on SMB paths or a particular identity vendor. Use explicit interfaces and versioned API contracts. No microservices requirement.

VPN is network access, not user authentication or proof of an approved device. Test remote access on target executive devices. Do not expose the SMB share or database publicly.

## 6. Storage and data model

### Storage contract

Use server-generated opaque keys, for example `documents/<document-id>/<version-id>/<file-id>.pdf`. Do not put access rules, employee names, or user-controlled paths in storage keys. Keep originals immutable; previews and extracted text are derived artifacts. Store final output as a new file entry.

Only the service account and designated storage operators access the application share directly. Keep storage outside the web root. Downloads go through the application's current authorization checks; do not return raw share paths or reusable public URLs.

Database commits and SMB writes are not one atomic transaction. Implement a recoverable upload protocol: pending record → quarantined write → validation/checksum → immutable final file → ready record. Do not expose pending files. Reconciliation jobs detect incomplete records and orphaned files; retries must be idempotent. Never mark a file durable before its write is successfully completed.

### Core entities — proposed

| Entity | Key contents |
|---|---|
| User / IdentityLink | Stable user ID; provider issuer + subject; active status; historical display snapshot |
| Department / Role / Membership | Current organization structure and assigned permissions |
| Document | ID, reference, creator, owner/admin, department, type, dates, classification, method, status |
| DocumentVersion | Immutable revision, base PDF, attachment manifest, hashes, created by/at |
| FileArtifact | Opaque storage key, original filename, media type, size, checksum, processing status |
| AccessEntry | Person/group grant or exclusion, scope, author, timestamp, reason |
| WorkflowRevision / Stage | Route mode, stages, release state, finalized flag, concurrency token |
| SignatoryAssignment | Actual user, stage, version, required flag, release/status, reassignment history |
| SignatureEvidence | Assignment, signer, version hashes, intent/auth context, signature artifact, server time |
| PhysicalVerification | Scan, checker, checks performed, outcome, stated dates, paper custodian/location |
| AuditEvent | Actor/service, event, object/version, timestamp, correlation ID, permitted change summary |
| Outbox / Job | Durable events, retries, idempotency key, processing status |

Do not use email addresses as primary identity. Preserve historical attribution when a user is disabled, renamed, or moves departments. Current group membership drives current access; changes must be audited. Decide whether historical metadata needs additional display masking before broad rollout.

## 7. Security and evidence requirements

- Use an established identity provider with MFA. Prefer phishing-resistant passkeys/security keys where target devices and provider support them. Provider and recovery process remain open.
- Integrate the future platform through OpenID Connect and stable issuer/subject mappings. Never automatically link accounts solely because email addresses match.
- Approved-device enforcement, if selected, needs actual enrollment/device trust and revocation. Browser fingerprinting or “remember this browser” is not sufficient.
- Validate file type and structure, size, and allowed content. Scan uploads using a private scanning service; do not upload confidential PDFs to public malware-analysis services. Isolate PDF rendering/OCR and disable executable/active content in previews.
- Protect state-changing requests against CSRF where cookie authentication is used; apply secure session cookies, rate limits, and secure secret handling. Encrypt network connections and protect storage/backups according to IT policy.
- Record uploads, downloads, access changes, route changes, signature actions, verification, cancellation, and exports. Opening a document is an access event, not proof it was read.
- Application users cannot edit or delete audit records. Protect copies outside the application's ordinary write authority and define a checkpoint/export mechanism to detect retrospective alteration. A checksum stored beside a file is not protection against an administrator changing both.
- Infrastructure administrators may technically access underlying data; do not claim the application prevents a privileged host administrator from doing so. Limit operator access and audit it separately.
- Disable destructive retention deletion for the initial release. Define retention, recovery, and purge authority before enabling deletion. Cancellation hides neither evidence nor history.

## 8. Load-bearing design contract

All entries below are **planned and currently unenforced**. No repository or tests exist in this handoff. The implementing agent must replace “unimplemented” with actual enforcement locations and runnable test commands; do not invent passing test results.

| ID | Falsifiable invariant | Planned enforcement / acceptance evidence | Failure impact |
|---|---|---|---|
| I1 | An active MD can view every document; an excluded non-MD cannot access its file or metadata | Central authorization policy; complete actor/endpoint matrix tests — unimplemented | Confidentiality breach or MD visibility failure |
| I2 | A signature is bound to exactly one immutable content/attachment version and actual signer | Immutable version records; signing transaction; stale-version and concurrency tests — unimplemented | Signature attributed to changed content |
| I3 | Completion requires finalized route, all required signatures, and durable final artifact | State transition validation; premature-completion and worker-failure tests — unimplemented | Incomplete request presented as approved |
| I4 | New content never overwrites an earlier stored version | Storage adapter and unique file keys; revision/recovery tests — unimplemented | Evidence lost or silently changed |
| I5 | Physical upload time is never presented as verified paper signing time | Separate fields, labels, exports; provenance tests — unimplemented | Misleading evidence |
| I6 | Access grants, exclusions, and route changes leave durable attributable events | Transactional event/outbox writes; rollback and audit tests — unimplemented | Unexplainable access or signing route |
| I7 | Retry of the same upload/signing operation cannot create duplicate accepted effects | Idempotency constraints and concurrency tokens; retry tests — unimplemented | Duplicate signatures or inconsistent state |

## 9. APIs and future-platform integration

Provide authenticated API capabilities for document creation/list/detail, file upload/download, metadata/version management, access management, route release/finalization, signature submission, physical verification, and evidence export. Publish an OpenAPI contract. Derive actor identity from authentication, not a submitted user ID.

Use pagination, consistent errors, optimistic concurrency, and idempotency for consequential mutations. Return neutral not-found responses where appropriate to avoid document enumeration. Machine clients have scoped identities, not blanket MD access.

Publish versioned events through an outbox, such as DocumentRegistered, StageReleased, SignatureRecorded, PhysicalScanVerified, and DocumentCompleted. Future webhooks need authenticated delivery, retry/backoff, event IDs, and minimal payloads; receiving an event must not confer document access.

## 10. Implementation plan and acceptance gates

### Stage 0 — Foundations and local development

Inspect the target repository and its instructions if one is supplied. Establish modules, database migrations, configuration, local test identity, and a local filesystem adapter. Use synthetic documents. Produce an initial threat model and permission matrix. Keep development-only accounts/storage clearly distinct from production.

Gate: local development is reproducible, no secrets are committed, and central authorization has executable tests. IT dependencies may remain mocked locally, but production readiness cannot be claimed.

### Stage 1 — Central register

Deliver identity/MFA integration, department administration, upload/quarantine, metadata, preview/download, version preservation, access rules, search, audit history, and backup/restore procedure.

Gate: an admin registers a PDF; an allowed user finds and downloads it; an excluded VP cannot discover it through any surface; the MD can view it; a tested restore recovers both metadata and file hashes. Validate actual SMB storage before a real-data pilot.

### Stage 2 — Physical-document completion

Deliver expected signatories, signed-scan upload, verification checklist/outcome, paper custody/location, direct historical import, and pending-work dashboards.

Gate: upload alone cannot mark the document verified. A failed verification returns for correction. Imported records distinguish unknown signing dates from known upload dates. The final record retains original PDF, signed scan, verification, and history.

### Stage 3 — Electronic signing

Select and document the signature/evidence mechanism. Deliver eligibility rules, signature fields, stage templates, manual release, late additions, finalized routes, pen/touch input, retries, and final evidence package.

Gate: concurrent same-stage signing preserves both signatures; the MD cannot sign an unreleased assignment; late additions cannot silently revise completion; a stale page cannot sign changed content; corrections require fresh signatures; poor connectivity never produces false success. Test actual target devices and VPN.

### Stage 4 — Pilot and integration

Pilot one department with representative memos/reports and physical records. Gather task completion and filing feedback. Confirm device policy, retention, notifications, operational ownership, and recovery objectives. Add future-platform integration only when its identity/API contract exists.

## 11. Required verification scenarios

Test positive and negative access for MD, VP, excluded VP, group-excluded participant, creator, department admin, unrelated employee, disabled user, and secretary with explicit scope. Cover direct API URLs and derivatives as well as UI visibility.

Exercise individual exclusion overriding group grant, MD exception, role/membership changes during a session, access revocation during notification delivery, signatory/exclusion conflict, and permission changes racing with signing.

Exercise duplicate requests, two signers acting concurrently, route edits racing with signing, interrupted uploads, unavailable storage, worker restarts, invalid PDFs, oversized files, and failed finalization. Ensure no completed record points at a missing artifact.

Restore into a clean test environment and verify database relationships, file checksums, identity mappings, and evidence history. Set production recovery time/recovery point objectives with IT; no values are assumed here.

## 12. Open decisions and ownership

| Decision | Owner | Needed before |
|---|---|---|
| Application host, OS, capacity, SMB service identity, HTTPS/DNS/VPN routing | IT | Deployment |
| User/document volumes, languages, typical/max file sizes, OCR need | Product + admins | Capacity planning and upload limits |
| Identity provider, MFA recovery, account provisioning/offboarding | IT/security | Real-user pilot |
| Approved-device restriction vs strong login alone; personal-device support | Sponsor + security | Production security sign-off |
| Who may change exclusions, assign MD role, and grant cross-department access | Sponsor | Production authorization |
| Classification effects beyond labels | Sponsor + records owner | Classification-driven grants |
| Secretary visibility and management powers | Sponsor | Enabling secretary role |
| Exact e-sign-eligible report types; required signature evidence and jurisdictional needs | Company policy owner | Electronic-signing rollout |
| Delegation and replacement signer policy; post-completion additions | Sponsor + records owner | Enabling those actions |
| Retention, legal holds, deletion authority, recovery objectives | Records owner + IT | Production operations |
| Notification channel and delivery infrastructure | IT + product | Reminders |

These do not block implementing the register locally with conservative defaults. Do not silently resolve them by weakening access controls or representing mocks as production features.

## 13. Instructions to the implementing agent

1. Treat confirmed requirements as the product baseline. Treat proposed choices as defaults to evaluate, not facts about existing infrastructure.
2. Start with Stages 0 and 1. Do not build a decorative dashboard and call it a completed document system.
3. Implement the authorization policy and immutable document/version model before broad UI development.
4. Use synthetic fixtures for roles, departments, restricted PDFs, physical scans, and staged routes.
5. Keep all data access through backend services. Frontend role checks are presentation only.
6. Record exact setup/test commands and completed checks in the repository. Replace the planned invariant entries with actual enforcement references as they are built.
7. Report what runs locally, what was verified against Windows storage/VPN, and what still needs infrastructure or policy decisions.
8. Do not connect to production shares, import company documents, provision paid services, or publish an externally accessible deployment merely because this design describes them. Obtain the appropriate deployment details and authorization.

Suggested kickoff request: “Implement Stages 0 and 1 of this design in the supplied repository. Preserve the confirmed business rules, create a runnable local environment using synthetic data, implement backend authorization and versioned storage, and verify the acceptance scenarios. Document assumptions and production dependencies. Do not claim production readiness from local tests.”

## 14. References and provenance

Product requirements derive from the planning conversation ending 2026-11-03. Earlier assistant proposals are explicitly marked proposed/open here. Sources below were consulted during that conversation; they are references, not a verified compliance assessment or a current dependency-version selection:

- [Lexagle features](https://www.lexagle.com/en-sg/features) and [audit trail overview](https://www.lexagle.com/blog-en-sg/contract-audit-trail): product capability reference; live application UX was not inspected.
- [OWASP File Upload Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/File_Upload_Cheat_Sheet.html): private storage and upload protection guidance.
- [OWASP Authorization Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html): server-side authorization guidance.
- [NIST authenticator guidance](https://pages.nist.gov/800-63-4/sp800-63b/authenticators/): authentication-method reference.
- [PostgreSQL backup documentation](https://www.postgresql.org/docs/current/backup.html): recovery planning reference.

## Known weak points

- **Storage/database consistency:** separate systems cannot commit atomically. First symptom: pending rows or orphaned files after interruption. Implement reconciliation and failure-injection tests before live uploads.
- **Privileged tampering:** application append-only rules alone do not constrain host/database administrators. First symptom: audit gaps or hash/checkpoint mismatches. Define independently protected evidence copies and operational access controls before claiming tamper evidence.
- **Permission breadth:** VP defaults and future group changes can expose more documents than a sender expects. First symptom: a preview of effective viewers includes an unintended person. Provide an access explanation and test membership changes.
- **Physical provenance:** scans cannot prove the history of paper before registration. First symptom: missing/contradictory signing dates. Keep unknowns explicit and record verification scope.
- **Mobile VPN usability:** device enrollment, network switching, and session recovery are untested. First symptom: executives cannot reach the inbox or receive uncertain signing results. Test real devices before expanding the pilot.
- **PDF signature implementation:** the cryptographic/evidence mechanism is undecided. First symptom: a generated PDF shows marks but cannot substantiate signer/version binding. Resolve and test this before Stage 3 release.
- **Infrastructure and workload unknowns:** host resources, share behavior, scale, language/OCR, and recovery objectives are not inspected. First symptom: slow previews, growing job queues, or unacceptable restore times. Measure representative workloads before production sizing.
