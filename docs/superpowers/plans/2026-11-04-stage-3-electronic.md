# Stage 3: Electronic Signing — Implementation Plan

> **For agentic workers:** build inline, task by task, test first (write the test, see it fail, implement, see it pass), commit per task, push every 2–3 tasks. Do not spawn subagents unless the product owner asks (docs/HANDOFF.md). Steps use checkbox (`- [ ]`) syntax.

**Status: built 2026-11-16/17** (all tasks; as-built differences and defaults are D-040, D-041, D-042; gate 7 is a manual checklist not yet run). Originally reviewed by the product owner 2026-11-04 (answers D-039: Q1 **exact spots**, Q2 default, Q3 **signer may also hand over**, Q4 default). IT/policy dependencies **[IT1]–[IT3]** keep their stated defaults until IT answers.

**Goal:** an internal memo or report whose type allows e-signing (D-034) can be routed to the right people in stages, signed on a phone, tablet or computer with a finger, pen or mouse, returned for correction or rejected, and completed into a final PDF with an evidence record, without ever showing "signed" or "completed" before the server has durably recorded it.

**Source documents:** handoff `docs/design/DOCUMENT-MANAGEMENT-DESIGN.md` §2 (signatory visibility, excluded signatory conflict), §3 "Electronic signature path" and "Signing transaction", §6 entities (WorkflowRevision/Stage, SignatoryAssignment, SignatureEvidence), §7, §8 invariants I2, I3, I6, I7, §10 Stage 3 gate, §11 scenarios, §12 open decisions, "Known weak points: PDF signature implementation"; UI spec §4.2 (Route tab), §4.3 signing flow (mockups 2B/2C), §4.5 Electronic path, §4.7–4.9, §6 signature capture rules, §9 offline. Decisions D-002 (stored signatures allowed), D-028 (preview), D-033, D-034, D-036–D-038 stay in force.

**Stage 3 gate (handoff §10), restated as tests (Task 15):**
1. Two signers in the same stage signing at the same moment both end up recorded; neither overwrites the other.
2. The MD (who can see everything) cannot sign an assignment that has not been released.
3. Adding a signer after completion cannot silently change the completed record; it needs an explicit new workflow revision.
4. A signer whose page is out of date (the content changed) cannot sign the changed content; nothing is signed.
5. A content correction requires fresh signatures; earlier signatures stay attached to the earlier version.
6. A lost connection never produces a false "signed": retrying is safe and the screen says the signature is not confirmed.
7. (Manual, needs hardware and IT) real target devices and the VPN — a checklist, not an automated test.

**Out of scope (later):** e-mail/LINE notifications and reminders [IT3]; certificate-backed PDF signatures or a company digital seal [IT2]; signing on someone else's behalf (never allowed — handoff §2; a handover moves the assignment to the other person, who signs as themselves); OCR; evidence-package export beyond the final PDF and the evidence JSON.

---

## What the owner will see (plain English)

1. **Set up the signing route (admin, at confirmation):** the creator may suggest signers in the draft. After ticking *Electronic* (D-034), the admin lists who signs, in stages: e.g. stage 1 the manager, stage 2 two VPs side by side, stage 3 the MD. They choose how stages open: **one after another** (default), **all at once**, or **the admin opens each stage by hand**. People who are excluded from the document cannot be added. **Placing signatures:** for each signer the admin taps "Place signature", then taps the spot on the page where it goes (a box they can move or resize). The route cannot start until every required signer has a spot.
2. **Signers see it in My actions → To sign** when their stage opens. Being on the route lets them see the document straight away, but they can only sign once their stage is open ("Assigned — not yet your turn").
3. **Signing on a phone:** read the whole document (your spot is highlighted) → tap **Sign** → draw a signature on a large pad (or use a saved one) → a confirmation sheet shows exactly what is being signed (document, version, your role) and the signature as it will appear → tick "I intend to sign this document" → confirm your identity again → **Sign**. The screen says "Not signed until the server confirms" until it does.
4. **Other choices for a signer:** **Return for correction** or **Reject** (both with a reason), or **Hand over** to another company person with a reason (e.g. "on leave; Khun Wipa signs for Finance"). The new person signs as themselves in the same spot; the route and history show the handover.
5. **Corrections:** the admin uploads a corrected version; everyone signs again; earlier signatures stay on the earlier version for the record.
6. **Late additions:** the admin can add a signer while the route is still open. A route is only finished when the admin marks it **final**; until then the screen says "All current signatures collected; route not final".
7. **Completion:** when everyone required has signed a final route, the system builds the final PDF: each signature drawn in its spot on the original pages, plus a short **evidence page** at the end listing each signature with name, role, date and time, any handover, the document reference and the version fingerprint. It shows "Finalising…" until that file is safely stored, then "Completed".
8. **Saved signature (D-002):** under Account › Signature, draw once and reuse. Using it still requires the intent tick and identity confirmation each time.

## Owner answers (2026-11-04, D-039)

- **[Q1] Exact spots.** Signatures are drawn where the admin placed them on the original pages; an evidence page is still added at the end (the human-readable part of the evidence, not an alternative placement). Every required assignment needs a confirmed spot before its stage can be released. After a correction (new version) the old spots are copied as suggestions and the admin must confirm them, because pages may have moved.
- **[Q2] Default:** the department admin sets up and changes the route; the creator can suggest signers in the draft.
- **[Q3] Signer may also hand over.** Besides the admin replacing a signer, an assigned signer who has not yet signed may hand their place to another active company person with a written reason. Rules: the new person must not be excluded or already on the route; the spot and stage stay the same; the original assignment is closed as "handed over" (the original signer keeps view access only if they have it for another reason); route, history and evidence page show both people. This is not delegation: nobody signs as someone else.
- **[Q4] Default:** a signer can **Return for correction** or **Reject**, each with a written reason.

## IT / policy dependencies (defaults in brackets)

- **[IT1] Identity confirmation at signing** (handoff §3 "reauthenticate according to the approved security policy"). [Default: the server accepts a signature only if the person signed in again within the last 5 minutes (`auth_time` from the company identity provider via an OIDC `max_age` prompt). In development this is simulated by a "confirm it's you" dev step. Needs IT's identity provider and MFA setting before any real use.]
- **[IT2] Company certificate / digital seal on the final PDF.** [Default: none. The final PDF is not certificate-signed and the product does not claim legal compliance; the evidence is the server's records (below). If IT provides a company certificate later, a seal can be applied to the final PDF as a separate task.]
- **[IT3] Notifications.** [Default: none; work appears in My actions.]
- **Legal/policy (handoff §12):** which documents may legally be e-signed and what evidence is required is a company-policy decision; D-034 covers the internal memos/reports the owner named. Nothing here is a compliance assessment.

---

## The engineering decision: how signatures are recorded and the final PDF is made

Handoff §3 forbids drawing each signer straight into a shared PDF and says a picture in a PDF is not enough evidence; the mechanism must be decided before Stage 3.

| Option | What it is | Verdict |
|---|---|---|
| A. Independent evidence records + deterministic final PDF | Each signature is its own append-only database record bound to the exact version fingerprint (base PDF + attachment manifest hashes, D-014), the assignment, the route revision, the signer, server time, identity-confirmation time and the intent statement. The drawn signature is stored as pen strokes (numbers, not an image upload). When the route completes, a background job builds the final PDF *once*: original pages + signature page(s) drawn from the strokes, plus an evidence JSON file; both are stored immutably and their SHA-256 recorded. Records are chained per document (each evidence row stores the hash of the previous one) so a gap or edit is detectable by the application. | **Recommended.** Concurrent signers never touch the same file; works without IT; honest about what it proves. |
| B. A + company seal (PAdES) on the final PDF | Option A, then the final PDF is signed with a company certificate so PDF readers show it is unaltered since sealing. | Later, when [IT2] supplies a certificate and someone assesses it. |
| C. Each person signs with a personal certificate | Every signer needs a certificate and key management. | Out of scope; heavy for a pilot. |

**What A proves and does not prove** (to be shown on the signature page and in docs): the server recorded that this account, after confirming identity at the stated time, intended to sign this exact version. It does not prove handwriting, and it is not protected against a privileged database/host administrator (handoff §7; independent evidence copies remain IT work, threat-model row 21).

**Libraries (licence checked 2026-11-04):**
- Final PDF: **PdfPig** (already used, Apache-2.0) — its writer can merge PDFs and draw pages with lines and embedded fonts. Task 1 is a spike to confirm merging keeps the original pages byte-for-byte equivalent in appearance and that Thai text renders correctly with the embedded Noto Sans Thai font (Thai combining marks need correct placement). Fallback: **PDFsharp 6.2.4** (the last MIT release; 6.5.0 and 7.0 previews are AGPL-3.0 — do not upgrade past 6.2.4 without a licence decision).
- Page display for signing on phones: the browser's built-in viewer (D-028) is unreliable on iPhone for multi-page PDFs. Use **pdf.js** (`pdfjs-dist`, Apache-2.0) pinned to an exact version at least two weeks old (6.4.299 at the time of writing), served from our own origin, with scripting and `eval` disabled; CSP gets `worker-src 'self'` only. Task 9 checks it under the existing CSP (D-032).

## State machine (electronic)

```
Draft ──confirm (Electronic, route with ≥1 required signer)──▶ InProgress        (stage 1 or all stages released per mode)
InProgress ──signature── stays InProgress; next stage released when the current one is fully signed (ordered mode)
InProgress ──all required signed, route NOT final──▶ InProgress + banner "All current signatures collected; route not final"
InProgress ──all required signed AND route final──▶ Finalising ──final PDF + evidence durable──▶ Completed
Finalising ──job fails── stays Finalising (retried; shown "Signatures collected; finalisation pending")
InProgress ──return for correction (signer or admin)──▶ ReturnedForCorrection (outstanding assignments paused)
ReturnedForCorrection ──new content version──▶ InProgress for the new version (fresh assignments; old signatures kept on old version)
ReturnedForCorrection ──admin resumes without content change──▶ InProgress (same version, existing signatures still valid)
InProgress | ReturnedForCorrection ──reject (signer, [Q4])──▶ Rejected (final; history kept)
Completed ──admin starts a new workflow revision (late addition)──▶ InProgress on a new revision; the earlier completion record and final PDF stay as they were (gate 3)
```

New `DocumentStatus` values: `InProgress = 6`, `Finalising = 7`, `Rejected = 8` (existing values unchanged; `ReturnedForCorrection` and `Completed` are shared with Stage 2). Every transition is one transaction with its audit event and outbox message (I6), guarded by concurrency tokens and idempotency keys (I7).

## Data model (migration `Stage3Electronic`)

| Entity | Key fields | Rules |
|---|---|---|
| `WorkflowRevision` | `Id, DocumentId, VersionId, Number, Mode (Ordered/AnyOrder/Manual), IsFinal, CreatedBy/At, ClosedAt?, ClosedReason?` | one open revision per document (partial unique index); a revision is bound to one version; closed revisions are history |
| `RouteStage` | `Id, RevisionId, Order, Name?, ReleasedAt?, ReleasedBy?` | released once, never un-released |
| `SignatoryAssignment` | `Id, StageId, RevisionId, UserId, Required, Status (Assigned/Signed/Paused/Removed/Replaced/HandedOver/Returned/Rejected), ReplacedById?, HandedOverFromId?, ChangeReason?, FieldPage, FieldX, FieldY, FieldW, FieldH (0–1 of the page, null until placed), FieldConfirmed, CreatedBy/At` | one active assignment per (revision, user); excluded users refused (409 `principal_excluded`); assignment grants view (fills `DocumentAccessFacts.SignatoryUserIds` and the SQL filter — parity tests) |
| `SignatureEvidence` (append-only, trigger) | `Id, AssignmentId (unique), DocumentId, VersionId, RevisionId, SignerId, SignedAt (server), BasePdfSha256, ManifestSha256, AuthTime, AuthMethod, IntentText, IntentLanguage, Source (Drawn/Stored), StrokesJson (bounded), StrokesSha256, IdempotencyKey, PreviousEvidenceSha256?, EvidenceSha256` | unique per assignment = no double signing; hashes computed server-side from stored values |
| `StoredSignature` | `UserId, StrokesJson, CreatedAt, ReplacedAt?` | one current per user; history kept |
| `FileRole` | + `FinalPdf = 3, EvidenceJson = 4` | outside the content manifest, like `SignedScan` |
| `FinalisationJob` | `Id, DocumentId, RevisionId, Status, Attempts, LastError?, NextAttemptAt` | outbox-driven background worker; idempotent (I7) |

Strokes JSON limits (fail closed): at most 50 strokes, 5,000 points in total, coordinates 0–1 with the pad aspect ratio, so the server can draw them without accepting image uploads.

## API (all `/api/v1`, CSRF-checked, neutral 404 for non-viewers)

| Method & path | Who | Notes / errors |
|---|---|---|
| `GET /documents/{id}/route` | viewers | revisions, stages, assignments with status ("released · waiting", "assigned · not yet released"), mode, final flag, what the caller may do |
| `POST /documents/{id}/route` (draft) / `PUT .../route` | dept admin [Q2]; creator may *suggest* in Draft | stages + people + mode; 409 `principal_excluded`, `duplicate`; 422 `route_empty` |
| `POST /documents/{id}/confirm` (extended) | as today | Electronic requires a route with ≥1 required signer → InProgress, releases stage 1 (Ordered/Manual) or all (AnyOrder) |
| `POST /documents/{id}/route/stages/{sid}/release` | dept admin (Manual mode) | 409 `invalid_state` |
| `POST /documents/{id}/route/assignments` (late addition) | dept admin | adds to open revision; on Completed → 409 `new_revision_required` |
| `POST /documents/{id}/route/revisions` | dept admin | explicit new revision after completion (gate 3); old completion untouched |
| `POST /documents/{id}/route/assignments/{aid}/replace` | dept admin [Q3] | `{ userId, reason }`; audited `route.signer_replaced` |
| `POST /documents/{id}/route/finalise` | dept admin | sets `IsFinal`; may trigger finalisation |
| `PUT /documents/{id}/route/assignments/{aid}/field` | dept admin | `{ page, x, y, w, h }` (0–1, inside the page, minimum size); 422 `field_out_of_page`; release refused with 409 `field_missing` while a required assignment has no confirmed spot |
| `POST /documents/{id}/route/assignments/{aid}/hand-over` | the assigned signer (not yet signed, not paused) [Q3] | `{ userId, reason }`; new person active, not excluded, not on the route (409 `principal_excluded` / `duplicate`); audited `route.handed_over`; the new person sees it in To sign |
| `POST /documents/{id}/signatures` | the assigned signer | `{ assignmentId, versionId, revisionId, manifestSha256, strokes \| useStored, intentConfirmed, expectedVersion }` + `Idempotency-Key`; checks in order: view, active assignment for caller, stage released, revision current, version current and hashes equal (409 `stale_version` — gate 4), fresh identity confirmation (401 `reauthentication_required` [IT1]), intent ticked, strokes valid; replay returns the same evidence (gate 6) |
| `POST /documents/{id}/return` | assigned signer or dept admin | `{ reason }` → ReturnedForCorrection, pauses assignments |
| `POST /documents/{id}/reject` | assigned signer [Q4] | `{ reason }` → Rejected |
| `POST /documents/{id}/resume` | dept admin | ReturnedForCorrection → InProgress (no content change) |
| `GET/PUT/DELETE /me/signature` | self | stored signature |
| `GET /my/actions` (extended) | — | `to_sign` (released), `assigned_not_released`, `route_not_final` (admins), `finalising_failed` (admins) |

Excluding a person who holds an active assignment: 409 `active_signatory` with a hint to replace or remove them from the route first (handoff §2 "require an atomic route adjustment"); the UI offers "Remove from route and exclude" as one confirmed action (single transaction).

---

## Tasks

### Task 1 — Spike: final PDF with PdfPig (decide library)
- [x] Throwaway test project: (a) draw signature strokes onto chosen spots of existing pages of a synthetic multi-page PDF (incl. a rotated page and a page with a crop box) without changing the original content; (b) append an evidence page with Thai + English text using embedded Noto Sans Thai; check page count and text extraction, and inspect visually by rasterising with Chromium.
- [x] (recorded as D-040) Record the result and the chosen library as D-039 (PdfPig, or PDFsharp 6.2.4 MIT if PdfPig fails on Thai or merging). No production code.

### Task 2 — Domain: route and workflow rules (pure)
- [x] `ElectronicWorkflowTests`: every allowed transition above; release rules for Ordered/AnyOrder/Manual; completion only when final + all required active assignments on the current revision/version are signed; MD/VP with no assignment cannot sign; unreleased assignment cannot sign (gate 2); paused assignments cannot sign; replaced/removed ones cannot sign.
- [x] `EvidenceHasherTests`: canonical serialisation, previous-hash chaining, deterministic output.
- [x] `StrokeRulesTests`: limits, coordinate bounds, empty signature refused.

### Task 3 — Policy: signatory visibility and action rights
- [x] Active assignments make the user a signatory in `DocumentAccessFacts`; exclusions still win; SQL `VisibleTo` and `VisibilityParityTests` extended (I1).
- [x] `CanEditRoute`, `CanReleaseStage`, `CanSign(assignment)`, `CanReturn`, `CanReject`, `CanReplaceSigner`, `CanFinaliseRoute` with matrix tests for MD, VP, excluded VP, dept admin, creator, assigned signer, unrelated employee, disabled user.

### Task 4 — Persistence: migration `Stage3Electronic`
- [x] Tables, partial unique indexes (one open revision per document; one active assignment per user per revision; one evidence per assignment), append-only trigger on `signature_evidence`, check constraints; restore doc updated.

### Task 5 — Route API (build, edit, release, late addition, replace, finalise)
- [x] Tests for every endpoint and error above, including excluded person refused, late addition on Completed → `new_revision_required`, replacement audited, Manual release by admin only, route edits racing with signing (409 `concurrency`).

### Task 6 — Confirm & release for Electronic
- [x] Electronic confirm requires a route; releases per mode; outbox `StageReleased`.

### Task 7 — Signing transaction  *(needs [IT1] default)*
- [x] Tests: happy path; idempotent replay returns the same evidence; different body with same key → 409; stale version / changed manifest → 409 `stale_version`, nothing recorded (gate 4); unreleased → 409 (gate 2, including the MD); missing/old identity confirmation → 401 `reauthentication_required`; intent not ticked → 422; two same-stage signers in parallel both succeed (gate 1, run concurrently against PostgreSQL); stage released automatically after the last required signature (Ordered); evidence hash chain intact; audit `signature.recorded`, outbox `SignatureRecorded`.
- [x] Dev identity confirmation: `POST /dev/reauth` sets a fresh `auth_time` claim (Development only, same three guards as D-031); production path reads `auth_time` from the OIDC ticket and challenges with `max_age=300`.

### Task 8 — Return, reject, resume, correction with fresh signatures
- [x] Tests: return pauses outstanding assignments; new content version closes the revision and opens a new one for the new version with fresh assignments (gate 5); old evidence stays on the old version and appears in Versions; reject is final; resume without change keeps valid signatures.

### Task 9 — Page viewer with pdf.js
- [x] Pin `pdfjs-dist` (exact version ≥ 2 weeks old, Apache-2.0 licence file), copy the worker to `public/` at build, `isEvalSupported: false`, no scripting, no annotations layer; CSP adds `worker-src 'self'` only; test that a PDF with JavaScript is still rejected at upload (D-010) and the viewer renders all pages on a phone viewport.

### Task 9b — Signature spots (placement)  *(Q1)*
- [x] Backend: field endpoint and validation; confirm/release refuse missing spots (409 `field_missing`); a new version copies spots as unconfirmed suggestions.
- [x] Frontend: in the route builder, "Place signature" per signer → tap the pdf.js page to drop a box, drag to move, handles to resize; keyboard alternative (page number + position presets); on the signer's screen their own spot is highlighted.
- [x] Tests: coordinates normalised to page size (rotation, crop box), boxes outside the page refused, phone and desktop placement give the same normalised result.

### Task 10 — Finalisation worker  *(library from Task 1)*
- [x] Background service consuming `FinalisationJob`: builds final PDF (signatures drawn in their spots on the original pages + evidence page) and evidence JSON, stores both through `IFileStore` (never overwrite), records hashes, then sets Completed in one transaction. Tests: worker crash between file write and commit → retried, no duplicate files accepted, document stays Finalising (I3); missing artifact never Completed (§11 "no completed record points at a missing artifact"); deterministic output for the same inputs.

### Task 11 — Signature pad and stored signature (frontend)
- [x] UI spec §6: pointer events relative to the pad, normalised points, no CSS rotation, rescale on orientation change, crop to ink bounds; works with mouse, finger, pen; Account › Signature (draw, replace, remove).
- [x] Tests: strokes normalised; rotation mid-signature rescales; empty pad keeps Next disabled.

### Task 12 — Signing flow screens (2B/2C)
- [x] Read (all pages via Task 9) → Sign → pad (saved or new) → confirm sheet (document, version fingerprint, role/stage, preview, intent tick, identity notice) → sending ("Not signed until the server confirms") → result (server time; "Finalising" when applicable; network failure says not confirmed and retry is safe; stale version says nothing was signed and opens the new version). Return/Reject under "Other options".
- [x] Keep to one decision per screen (owner feedback 2026-11-04).

### Task 13 — Route tab, confirm-panel route builder, My actions, My requests
- [x] Route tab (stages, people, states, mode, "route not final" banner, Add signer, Finalise); confirm panel for Electronic shows the route builder inline (same pattern as paper signers); My actions "To sign" and "Not yet your turn"; My requests shows who has it now and what is missing.

### Task 13b — Hand over  *(Q3)*
- [x] Tests: signer hands over with reason; the new person gets the assignment (same stage and spot) and sees To sign; the original signer can no longer sign; excluded/duplicate/inactive targets refused; no handover after signing or while paused; handover shown in route, history and evidence page; nobody can hand over someone else's place.
- [x] UI: "Hand over" under Other options with a person picker and reason; one confirmation step.

### Task 14 — Excluded-signatory conflict and access changes during signing
- [x] Excluding an active signatory → 409 `active_signatory`; "Remove from route and exclude" is one transaction; permission change racing with signing (excluded between page load and Sign) → 404/403, nothing recorded.

### Task 15 — Stage 3 gate test and e2e
- [x] `Stage3GateTests` for gates 1–6; Playwright: admin routes a memo (stage 1 one signer, stage 2 two parallel signers, final), signers sign on a phone viewport with the mouse-drawn pad, one returns, admin corrects, all re-sign, document finalises and completes; MD tries to sign an unreleased assignment and cannot; offline simulation during Sign shows "not confirmed" and the retry succeeds once.
- [x] Manual device checklist (gate 7) written into `docs/operations/DEVICE-TEST-CHECKLIST.md`: iPhone Safari, iPad + Pencil, Android + stylus, Windows pen, mouse; portrait/landscape; rotation mid-signature; VPN on mobile. Cannot be run from this environment.

### Task 16 — Docs and verification
- [x] DECISIONS (D-039 library, owner answers, IT defaults), PERMISSION-MATRIX (route and signing actions per actor), INVARIANTS (I2, I3, I6, I7 enforcement and tests), THREAT-MODEL (replayed signatures, stale content, privileged tampering of evidence, CSP change for pdf.js), HANDOFF; run all suites and record counts.

## Risks and limits to state honestly

- **Evidence strength:** the server's own records plus hashes; no certificate seal until [IT2]; not protected against privileged administrators (threat-model row 21). The signature page must say what the signature means and does not mean.
- **Identity confirmation** is only as strong as the company identity provider and MFA [IT1]; development simulates it.
- **Phones and VPN** are untested until the pilot devices are available (handoff weak point "Mobile VPN usability").
- **Thai text in generated PDFs** depends on Task 1; if PdfPig cannot place Thai marks correctly, PDFsharp 6.2.4 (MIT, no longer updated under MIT) is the fallback, which is a maintenance risk.
- **Signature spots** add setup work for admins on every document and make the build larger (Task 9b); pages that change between versions need the spots re-confirmed.
- **Handover** lets a signer pass their place to anyone in the company; the safeguard is visibility (route, history, evidence page), not approval. If that proves too loose, admin approval of handovers can be added.
- **Scope:** this is the largest stage (18 tasks). Each task ends with passing tests and a commit; the owner can review after Tasks 7 (signing works through the API) and 13 (screens).
