# Stage 2: Physical-Document Completion — Implementation Plan

> **For agentic workers:** build inline, task by task, test first (write the test, see it fail, implement, see it pass), commit per task, push every 2–3 tasks. Do not spawn subagents unless the product owner asks (docs/HANDOFF.md). Steps use checkbox (`- [ ]`) syntax.

**Status:** reviewed by the product owner 2026-11-04; owner questions **[Q1]–[Q4]** answered — the stated default was chosen for all four (D-037). **Built 2026-11-04** (tasks 1–13; defaults chosen during the build are D-038; verification counts in docs/HANDOFF.md). Deviations from this text: admins may also edit signers while AwaitingSignatures; a Completed record refuses new versions; `qrcode-generator` replaced `qrcode` (no dependencies).

**Goal:** a paper-signed document can be followed from draft to a verified, complete record in the system: the department admin lists who must sign, prints a cover sheet with a reference QR code, uploads the signed scan, checks it against a written checklist, and either marks it verified or returns it for correction. Old paper documents can be imported with honest "unknown" values. Everyone sees their pending work in My actions / My requests.

**Source documents:** handoff `docs/design/DOCUMENT-MANAGEMENT-DESIGN.md` §3 "Physical signature path", §6 entity `PhysicalVerification`, §8 invariant I5, §10 Stage 2 gate; UI spec `docs/superpowers/specs/2026-11-03-document-management-ui-design.md` §4.5 (Physical / Already signed paths), §4.6 Verify scan (mockup 4A), §4.7 My requests (4B), §4.8 Confirm & release (4C); mockups https://claude.ai/artifact/Q8vrJbGsxXn7KEZmzxtwL5 frames 4A–4C. Decisions D-001…D-036 in `docs/DECISIONS.md` stay in force (notably D-022/D-036 history visibility, D-033 access exceptions, D-034 method choice).

**Stage 2 gate (handoff §10), restated as tests (Task 12):**
1. Uploading a signed scan alone never marks a document verified or complete.
2. A failed verification returns the document for correction; nothing is marked verified.
3. Imported records keep "signing date unknown" distinct from the known upload (received) date; the upload date is never shown or exported as a signing date (I5).
4. The completed record keeps the original PDF, every signed scan (including rejected attempts), every verification attempt and the full history.

**Out of scope (later):** electronic signing and routes (Stage 3); OCR of scans (scans are searchable by metadata only, UI spec §4.4); evidence-package export; bulk "set paper location" from the register; notifications/e-mail; cancelling a document; real scanner/IdP/SMB (still open with IT).

---

## What the owner will see (plain English)

1. **Registering a paper document:** the creator (or admin) lists who is expected to sign. The admin confirms the draft as *Physical* (D-034) and the document moves to **Waiting for signatures**.
2. **Cover sheet:** a printable page with the document reference, title, expected signers and a QR code. The QR code holds only a link with the reference; scanning it opens the document *after sign-in*, and only for people allowed to see it. The cover sheet is a separate page; the document itself is never altered.
3. **Signed scan:** after the paper is signed, the admin uploads the scanned PDF. The document moves to **Waiting for verification**. Uploading alone never completes anything.
4. **Verify:** the checker sees the original and the scan side by side and ticks a checklist: all pages present, scan matches the registered original, each expected signer *Present* or *Missing* (with the date written next to the signature, or "unknown"), who keeps the paper original and where. **Mark verified** is possible only when everything passes; any *Missing* signer forces **Return for correction** with a reason. The screen says plainly that this is a visual check, not proof of identity.
5. **Returned for correction:** the admin fixes the paper and uploads a new scan; earlier scans and checks are kept.
6. **Old documents (import):** an already-signed historical document is uploaded with its known facts; unknown signers or dates stay marked *unknown* — the system never fills in the upload date as a signing date.
7. **Work lists:** My actions gains **To verify** and **Returned for correction**; admins also see **Waiting for signatures**. My requests shows creators where each of their paper documents stands.

## Owner questions (answered 2026-11-04: the default in brackets was chosen for each, D-037)

- **[Q1] Same person upload + verify?** May the admin who uploaded a signed scan also verify it, or must a second person verify? [Default: a second person must verify when the department has another eligible checker; if the uploader is the only eligible checker, they may verify and the record is flagged "verified by uploader". Before Task 6.]
- **[Q2] Old imported documents:** must they also pass the verification checklist, or are they filed as "Imported — not verified"? [Default: filed as *Imported — not verified*; an admin may run the checklist later to mark them verified. Before Task 9.]
- **[Q3] Outside signers:** can expected signers be people outside the company (e.g. a contract counterparty), entered as a name? [Default: yes — either a person from the company directory or a typed name + organisation. Before Task 2.]
- **[Q4] Do expected signers get access?** Should a company person listed as an expected signer automatically be able to see the document in the system? [Default: no automatic access for paper documents; the admin shares it if needed. Stage 3 e-sign signatories will see assigned documents as the handoff requires. Before Task 2.]

## Defaults chosen by this plan (recorded as decisions when built)

- **Who uploads signed scans and verifies:** the department admin of the document's department, and records administrators (handoff §2: "Departmental admin … verifies physical scans"). MD/VP/IT exception managers (D-033) do **not** verify unless the owner says so. Both actions also require being able to view the document and not being excluded. New policy functions `CanSubmitSignedScan` and `CanVerifyPhysical`, separate from `CanManageAccess` (handoff §2: verifying is a separate permission).
- **Expected signatories** are required (at least one) before a *Physical* document can be confirmed; they can be edited while the document is Draft or Returned for correction; edits are audited. An internal person who is excluded from the document cannot be added (409 `principal_excluded`); excluding someone who is already an expected signer succeeds with warning `expected_signatory` (paper may already be with them).
- **Signed scan storage:** a `FileArtifact` with new role `SignedScan`, attached to the version that was signed, going through the same quarantine → malware scan → PDF checks → immutable store pipeline as uploads (D-010…D-013, D-019 25 MB limit). Signed scans are **not** part of the version's content manifest (D-014), so the version stays immutable (I4). Each upload is a `PhysicalSubmission` row; nothing is overwritten.
- **Version rule:** a scan is always for the current version. If a new content version is added while waiting for signatures or verification, the document goes back to *Waiting for signatures* for the new version (old scans/checks stay, marked as for the older version).
- **Dates (I5):** four separate fields, never substituted for each other: document date (written on the document), stated signing date per signer (nullable = unknown), scan received time (server), verification time (server).
- **Cover sheet:** a printable HTML page (browser print), QR generated in the browser from `https://<app host>/r/<reference>`; the route `/r/:reference` looks the reference up through the normal visibility check and answers the same not-found page for unknown and not-allowed references. QR library: `qrcode` (MIT) pinned to an exact version (D-027) — licence checked in Task 7.
- **Statuses** (new `DocumentStatus` values; existing values unchanged): `AwaitingSignatures = 2`, `AwaitingVerification = 3`, `ReturnedForCorrection = 4`, `Completed = 5`. Electronic documents stay `Registered` after confirmation until Stage 3. Imported already-signed documents go to `Completed` with `VerificationState = NotVerified` under the [Q2] default.

---

## State machine (physical and imported)

```
Draft ──confirm (Physical, ≥1 expected signer)──▶ AwaitingSignatures
AwaitingSignatures ──upload signed scan──▶ AwaitingVerification
AwaitingVerification ──verify: all checks pass──▶ Completed (Verified)
AwaitingVerification ──verify: any check fails / signer Missing──▶ ReturnedForCorrection
ReturnedForCorrection ──upload new signed scan──▶ AwaitingVerification
AwaitingSignatures | AwaitingVerification | ReturnedForCorrection ──new content version──▶ AwaitingSignatures
Draft ──confirm (AlreadySigned, imported)──▶ Completed (NotVerified)   [Q2 default]
Completed (NotVerified, imported) ──verify: pass──▶ Completed (Verified)
```

Every transition is one database transaction with its audit event and outbox message (I6), guarded by the document's concurrency token (D-015 pattern) and, for uploads, an idempotency key (I7). Any other transition answers 409 `invalid_state`.

## Data model (new migration `Stage2Physical`)

| Entity / change | Fields | Notes |
|---|---|---|
| `DocumentStatus` | + `AwaitingSignatures=2, AwaitingVerification=3, ReturnedForCorrection=4, Completed=5` | integer column, no data change |
| `Document` | + `VerificationState` (`None=0, NotVerified=1, Verified=2`), + `CurrentCustodian` (text ≤200, nullable), + `CurrentPaperLocation` (text ≤200, nullable) | current custody is a convenience copy of the latest custody event |
| `FileRole` | + `SignedScan = 2` | excluded from manifest hashing |
| `ExpectedSignatory` (new) | `Id, DocumentId, Order, UserId?` *or* `ExternalName?` + `ExternalOrganisation?`, `Position?` (≤100), `CreatedBy, CreatedAt, RemovedAt?, RemovedBy?` | exactly one of UserId / ExternalName; soft-removed, never deleted |
| `PhysicalSubmission` (new) | `Id, DocumentId, VersionId, ScanFileId, SubmittedBy, SubmittedAt, IdempotencyKey` | unique (SubmittedBy, IdempotencyKey) |
| `PhysicalVerification` (new, append-only) | `Id, DocumentId, VersionId, SubmissionId?` (null for imports checked without a submission), `CheckerId, CheckedAt, Outcome` (`Verified/Returned`), `ChecksJson` (each check key → ticked), `SignatoriesJson` (per expected signatory: Present/Missing + stated date or null), `Custodian, Location, Reason?` (required when Returned), `VerifiedByUploader` (bool) | no UPDATE/DELETE (trigger like audit_events) |
| `ImportFacts` (new, 1:1 with imported document) | `SignatoriesKnown` (bool), `StatedSignatories` (list of names, empty when unknown), `SigningDate?`, `SigningDateUnknown` (bool, must be true when date null), `Custodian`, `Location` | explicit unknowns, never inferred |
| `CustodyEvent` (new, append-only) | `Id, DocumentId, Custodian, Location, RecordedBy, RecordedAt, Source` (`Verification/Import/Manual`) | history of where the paper is |

Verification check keys (fixed list, translated in UI): `all_pages_present`, `matches_registered_original`, `legible`, `no_unexplained_changes`. Mark verified requires all four ticked, every expected signatory Present, custodian and location filled.

## API (all under `/api/v1`, CSRF-checked, neutral 404 for non-viewers)

| Method & path | Who | Body / result | Errors |
|---|---|---|---|
| `GET /documents/{id}/expected-signatories` | viewers | list (internal: name; external: name + organisation) | 404 |
| `POST /documents/{id}/expected-signatories` | creator (Draft only), dept/records admin (Draft, ReturnedForCorrection) | `{ userId }` or `{ externalName, externalOrganisation?, position? }` | 409 `principal_excluded`, `duplicate`, `invalid_state`; 422 |
| `DELETE /documents/{id}/expected-signatories/{sid}` | same | soft remove | 409 `invalid_state` |
| `POST /documents/{id}/confirm` (extended) | as today (D-033) | Physical requires ≥1 expected signatory → `AwaitingSignatures`; AlreadySigned → `Completed/NotVerified` | 422 `expectedSignatories: required` |
| `POST /documents/{id}/signed-scans` | `CanSubmitSignedScan` | multipart PDF + `Idempotency-Key` + `expectedVersion` → `AwaitingVerification` | 409 `invalid_state`, `concurrency`; 422 upload reasons; 503 `scanner_unavailable` |
| `GET /documents/{id}/physical` | viewers | expected signatories, submissions (file ids, received time, by whom), verifications (all attempts), import facts, custody history | 404 |
| `POST /documents/{id}/verifications` | `CanVerifyPhysical` | `{ submissionId, checks, signatories:[{id, present, statedDate?}], custodian, location, outcome, reason?, expectedVersion }` | 409 `invalid_state`, `stale_submission`, `concurrency`, `same_person` [Q1]; 422 `incomplete_checks`, `reason_required` |
| `POST /documents/{id}/custody` | dept/records admin | `{ custodian, location }` → CustodyEvent | 422 |
| `GET /r/{reference}` (SPA route) → `GET /documents/by-reference/{reference}` | any signed-in user | `{ id }` if visible, else neutral 404 | 404 |
| `GET /my/actions` (extended) | — | + kinds `verify_scan`, `returned_for_correction`, `awaiting_signatures` | — |
| `GET /my/requests` (extended) | — | buckets count new statuses (Not finished = all except Completed/Cancelled) | — |

Registration of an import (`provenance: Imported`, `signatureMethod: AlreadySigned`) gains optional `importFacts` in the metadata part, validated: signing date given **xor** `signingDateUnknown: true`; signatories list **xor** `signatoriesUnknown: true`; custodian and location required.

Activity summaries (D-036 allow-list) gain: `status`, `outcome`, `submissionId`, `checker`, `custodian`, `location`. Verification reasons are shown to viewers (same reasoning as D-036: cross-checking).

---

## Tasks

### Task 1 — Domain: statuses, entities, transition rules (pure)
**Files:** `BplDocs.Domain/Documents/Enums.cs`, new `Documents/ExpectedSignatory.cs`, `PhysicalSubmission.cs`, `PhysicalVerification.cs`, `ImportFacts.cs`, `CustodyEvent.cs`, new `Documents/PhysicalWorkflow.cs` (pure transition function).
- [ ] Tests `PhysicalWorkflowTests`: every allowed transition in the state machine above succeeds; every other (status × action) pair returns `invalid_state`; `Verify(pass)` with any unticked check or Missing signer is refused (`incomplete_checks`); a Returned outcome without reason is refused; new version from any waiting state goes to AwaitingSignatures.
- [ ] Implement `PhysicalWorkflow.Next(status, action) → (status, error)` and `VerificationRules.Validate(...)`.
- [ ] Commit `feat(domain): physical workflow states and verification rules`.

### Task 2 — Policy: who submits, verifies, edits expected signatories  *(needs [Q3], [Q4])*
**Files:** `Access/DocumentAccessPolicy.cs`, `Domain.Tests/ActionPolicyTests.cs`, `AccessPolicyMatrixTests.cs`.
- [ ] Tests: dept admin own dept / records admin may submit and verify; other-dept admin, creator, MD, VP, tech admin, D-033 exception holders may not (unless the owner decides otherwise); excluded admin may not; all require view. Expected-signatory edit: creator in Draft; admins in Draft/ReturnedForCorrection. Under the [Q4] default expected signatories do **not** enter `SignatoryUserIds` (no visibility change) — test that an internal expected signer without other rights cannot view.
- [ ] Implement `CanSubmitSignedScan`, `CanVerifyPhysical`, `CanEditExpectedSignatories`.
- [ ] Update `VisibilityParityTests` fixture only if visibility changes (it must not under the [Q4] default).
- [ ] Commit.

### Task 3 — Persistence: migration `Stage2Physical`
**Files:** `Persistence/ModelConfiguration.cs`, `BplDocsDbContext.cs`, new migration, `ManifestHasher` caller.
- [ ] Integration tests: rows round-trip; `physical_verifications` and `custody_events` reject UPDATE/DELETE (same trigger approach as `audit_events`); unique (SubmittedBy, IdempotencyKey); check constraint "exactly one of user_id / external_name"; manifest hash of a version is unchanged after a SignedScan file is added (I4).
- [ ] Generate migration with `backend/.tools/dotnet-ef`; update `docs/operations/BACKUP-RESTORE.md` restore checks to include the new tables.
- [ ] Commit.

### Task 4 — Expected signatories API
**Files:** new `Endpoints/PhysicalEndpoints.cs` (or `ExpectedSignatoryEndpoints.cs`), `Contracts/PhysicalContracts.cs`.
- [ ] Tests (`PhysicalApiTests`): add internal / external; excluded user → 409 `principal_excluded`; duplicate → 409; not allowed in AwaitingVerification/Completed → 409 `invalid_state`; creator cannot edit after confirmation; non-viewer → 404; each change writes `physical.signatory_added/removed` audit events visible in history; excluding an expected signer returns warning `expected_signatory`.
- [ ] Implement; extend `AccessRules.AddEntryAsync` for the warning.
- [ ] Commit.

### Task 5 — Confirm & release for Physical and imports
**Files:** `DocumentCommandEndpoints.cs` (confirm), tests in `SigningMethodApiTests` / `PhysicalApiTests`.
- [ ] Tests: Physical without expected signatories → 422 `expectedSignatories: required`; with → `AwaitingSignatures`; AlreadySigned import → `Completed` + `NotVerified`; Electronic → `Registered` (unchanged); outbox message `PhysicalReleased`.
- [ ] Implement.
- [ ] Commit.

### Task 6 — Signed-scan upload  *(needs [Q1] for the flag)*
**Files:** `Uploads/UploadService.cs` (new `SubmitSignedScanAsync` reusing the pipeline), `Endpoints/PhysicalEndpoints.cs`.
- [ ] Tests: upload in AwaitingSignatures → AwaitingVerification, file stored with role SignedScan, received time = server time; upload in ReturnedForCorrection → AwaitingVerification, earlier scan kept; upload in Draft/Completed → 409 `invalid_state`; retry with same idempotency key → same submission, no duplicate (I7); stale `expectedVersion` → 409 `concurrency`; malware/active content/encrypted → 422, state unchanged; scanner not configured → 503, state unchanged; **document is not verified and not completed after upload (gate 1)**; download of the scan follows view rules (excluded VP 404, MD 200).
- [ ] Implement; audit `physical.scan_submitted`.
- [ ] Commit.

### Task 7 — Cover sheet and reference QR
**Files:** frontend `pages/CoverSheetPage.tsx`, route `/documents/:id/cover-sheet` and `/r/:reference`; backend `GET /documents/by-reference/{reference}`; `package.json` (+ `qrcode` exact version, licence file in `frontend/licenses`).
- [ ] Backend tests: visible reference → id; unknown, malformed and not-visible reference → identical 404 body; excluded VP → 404; no title or other metadata in the 404.
- [ ] Frontend tests: cover sheet shows reference, title, department, expected signers, print date, QR whose encoded text is exactly `<origin>/r/<reference>` (no other data); print stylesheet hides the app chrome; `/r/:reference` redirects to the document or shows the standard not-found page.
- [ ] Check `qrcode` licence and that it needs no inline styles (CSP D-032: no `style=`); render as `<img src="data:image/svg+xml…">` (allowed by `img-src 'self' data:`).
- [ ] Commit.

### Task 8 — Verification API  *(needs [Q1])*
**Files:** `Endpoints/PhysicalEndpoints.cs`, `Contracts/PhysicalContracts.cs`.
- [ ] Tests: all checks + all Present + custody → Completed/Verified, custody event recorded, `Document.CurrentCustodian/Location` set; one unticked check with outcome Verified → 422 `incomplete_checks`; a Missing signer with outcome Verified → 422; outcome Returned without reason → 422 `reason_required`; Returned → ReturnedForCorrection (**gate 2**); verifying an older submission after a newer one exists → 409 `stale_submission`; stated date blank stays null ("unknown"), never copied from received time (I5); [Q1] same-person rule and `VerifiedByUploader` flag; non-verifier → 403, non-viewer → 404; every attempt is kept (two Returned + one Verified = three rows, **gate 4**); audit `physical.verified` / `physical.returned` with reason visible in history.
- [ ] Implement; outbox `PhysicalScanVerified` / `PhysicalReturned`.
- [ ] Commit.

### Task 9 — Historical import with explicit unknowns  *(needs [Q2])*
**Files:** `DocumentCommandEndpoints.cs` (register), `UploadService.cs`, `Contracts/DocumentContracts.cs`.
- [ ] Tests (**gate 3**): import with `signingDateUnknown: true` stores null and detail shows "unknown" while `receivedAt` is the upload time; date **and** unknown → 422; neither → 422; signatories unknown vs listed; custodian/location required; no workflow events are invented (history has only `document.registered` + `document.confirmed`); under the [Q2] default the record is Completed/NotVerified and can later be verified (Completed/Verified).
- [ ] Implement.
- [ ] Commit.

### Task 10 — Work lists: My actions, My requests, register filters
**Files:** `DocumentQueryEndpoints.cs`, `Contracts/DocumentContracts.cs`.
- [ ] Tests: verifier sees `verify_scan` items for AwaitingVerification documents they can verify (not those they uploaded when [Q1] forbids it); dept admin sees `awaiting_signatures` and `returned_for_correction`; excluded admins see nothing for that document; creators' My requests buckets treat Completed as finished and the new statuses as not finished; register `status` filter accepts the new values; list counts remain permission-filtered.
- [ ] Implement.
- [ ] Commit.

### Task 11 — Frontend screens
**Files:** `RegisterDocumentPage.tsx` (Physical: expected signers; Already signed: import facts with explicit unknown checkboxes, custodian, location), `DocumentDetailPage.tsx` (status chip for new statuses; "Paper signing" panel: expected signers, cover-sheet button, upload signed scan, submissions and verification history, custody), new `pages/VerifyScanPage.tsx` (mockup 4A: original and scan side by side via the existing `<object>` preview D-028, checklist, Present/Missing per signer with date, custodian/location, Mark verified disabled until complete, Return for correction with reason, "visual check, not proof of identity" notice), `MyActionsPage.tsx` (To verify / Returned / Waiting for signatures tabs), `MyRequestsPage.tsx` (4B cards), i18n TH/EN (Thai reviewed by a native speaker before pilot).
- [ ] Component tests for each screen (states: empty, loading, error, no permission); Mark verified stays disabled with any unticked item; unknown dates render as *Unknown*; no inline `style=` (CSP).
- [ ] Commit per screen.

### Task 12 — Stage 2 gate test and e2e
**Files:** `Integration.Tests/Api/Stage2GateTests.cs`, `frontend/e2e/stage2.spec.ts`.
- [ ] API gate test covering gates 1–4 in one scenario plus an import.
- [ ] Playwright: creator registers a contract (Physical), lists an internal and an external signer → admin confirms → prints cover sheet (QR text asserted) → uploads scan → second admin returns it with reason → admin uploads new scan → verifies → record shows original PDF, both scans, both verifications, full history; excluded VP cannot open the `/r/<reference>` link.
- [ ] Commit.

### Task 13 — Docs and verification
- [ ] `docs/DECISIONS.md`: record the defaults above and the owner's answers to [Q1]–[Q4] (D-037…).
- [ ] `docs/PERMISSION-MATRIX.md`: new actions (edit expected signatories, submit scan, verify, custody, by-reference lookup) for every actor row.
- [ ] `docs/INVARIANTS.md`: I5 enforcement locations and tests; I4 note for SignedScan outside the manifest; I6/I7 for the new transitions.
- [ ] `docs/THREAT-MODEL.md`: QR/reference enumeration (neutral 404, no metadata), forged scans (visual check only), large scans vs 25 MB limit (D-019).
- [ ] Run everything: `dotnet test`, `npm test`, `npm run typecheck`, `npx playwright test`; record counts in `docs/HANDOFF.md`. Push.

## Risks and limits to state honestly

- **Verification is visual.** It records what a person checked; it does not prove who signed (handoff §3). The UI and history say so.
- **Scan size:** 25 MB upload limit (D-019). A long document scanned at high resolution may exceed it; streaming upload would be needed. The error message tells the admin to scan at lower resolution.
- **Scanner / storage / sign-in** remain the Stage 1 development stand-ins (D-011, D-012, D-017); Stage 2 does not make the system production-ready.
- **Paper location** is whatever the admin types; the system cannot confirm the paper is really there.
- **QR on paper** reveals the reference number to anyone holding the paper; the link itself reveals nothing without sign-in and access.

## Estimated size

13 tasks; roughly the size of Stage 1's backend tasks 12–19 plus three screens. Each task ends with a passing test run and a commit.
