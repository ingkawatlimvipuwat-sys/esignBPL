# BPL eSign — UI Design Spec

**Date:** 2026-11-03 · **Status:** Approved by product owner (UI). Not implemented.
**Source requirements:** [`docs/design/DOCUMENT-MANAGEMENT-DESIGN.md`](../../design/DOCUMENT-MANAGEMENT-DESIGN.md) (the handoff design, "the handoff"). Section references like §2 point there.
**Visual reference:** Design canvas "BPL eSign UI" — https://claude.ai/artifact/Q8vrJbGsxXn7KEZmzxtwL5 (private; share from its Share menu). Frame IDs (1A, 2B…) below refer to it.

This spec covers the user interface only. Backend rules in the handoff (authorization, versioning, evidence, storage) are unchanged and always win: the UI hides or disables actions as *presentation only*; the server enforces everything (§13.5).

---

## 1. Decisions made during UI design

| Decision | Status |
|---|---|
| One responsive app, role-adaptive navigation (not separate exec/admin apps) | Confirmed |
| UI languages: Thai and English, user toggle | Confirmed |
| Follow Bargain Point Brand Guidelines (2023-07-04) | Confirmed |
| Executive devices: mixed/unknown → design phone-first, scale up | Confirmed |
| Volume assumption: 100–1,000 documents/month → table register with saved views and bulk filing | Confirmed |
| Stored (saved) signatures are allowed; each use still requires reauthentication and intent confirmation | Confirmed |
| Landscape signing supported but **not forced**; capture rules in §6 prevent misalignment | Confirmed |
| Creators may only **request** exclusions; department admins apply or decline them | Confirmed |
| Thai UI shows Buddhist-era years (พ.ศ.); English UI shows CE; references stay `DOC-<CE year>-NNNNNN` | Proposed default |
| Document detail uses a focused layout (breadcrumb bar, no sidebar) | Proposed default |
| Stored-signature permission exposed per document type in Admin settings (default: allowed) | Proposed default |
| Admin settings are desktop/tablet only in the first release | Proposed default |

## 2. Information architecture

Primary destinations (handoff §4):

| Destination | Who sees it | Notes |
|---|---|---|
| My actions (home) | Everyone | Tabs by work type: To sign · To verify · Returned for correction. Separate "Assigned, not yet released" list. |
| My requests | Creators | Status, current responsible person/stage, missing signatures, deadline |
| Document register | Everyone (permission-filtered) | Search, filters, saved views, bulk actions for admins |
| Admin settings | Records/department admins | Document types, route templates, roles & departments |
| Document detail | Anyone with view access | Focused page reached from any list |

Navigation shows only destinations the user's permissions allow. This is presentation; every endpoint still enforces authorization.

**Layouts**
- Desktop/tablet ≥ 768px: dark sidebar (Black Grey) with white BPL mark, nav, language toggle, user block. Content max fluid; side menu stacks above content on narrow widths.
- Phone < 768px: header + bottom tab bar (งานของฉัน · คำขอของฉัน · ทะเบียน · บัญชี). Admin settings are not offered on phone in the first release.
- Focused pages (document detail, register document, verify, confirm draft, admin): black top bar with mark + breadcrumb back link.

## 3. Brand foundations (design tokens)

### 3.1 Colour

Brand colours were **sampled from the guideline swatches** because the guideline's printed hex codes for D/E/F (`#B5AFFF`, `#E2E0FF`, `#F4F3FF`) do not match the swatches (they are lavenders). Page 9 of the guideline independently states `#EE2A44`, which matches the sampled Light Red.

| Token | Hex | Use |
|---|---|---|
| `brand.black-grey` | `#201B18` | Primary text, sidebar, top bar, selected chips |
| `brand.grey` | `#A3A0A1` | Borders, input outlines, text **on dark only** (6.6:1 on Black Grey; fails on white) |
| `brand.snow-grey` | `#F2F2F2` | App background |
| `brand.deep-red` | `#59091E` | Pressed/hover of primary, Rejected, exclusions |
| `brand.blood-red` | `#C7233E` | **Only** primary action colour, current-stage marker, badges (white text 5.6:1) |
| `brand.light-red` | `#EE2645` | Large accents ≥24px only (white text 4.2:1 fails small text) |
| `ui.text-secondary` | `#5F5A5B` | Secondary text (≥5.7:1 on Snow Grey) |
| `ui.divider` / `ui.border` | `#E6E3E3` / `#D9D6D6` | Lines, card borders |
| `ui.sidebar-active` | `#3A3431` | Active nav item / dark segmented control |

Functional status colours (not in the brand; required because red is the action colour). Every status always shows **icon + text label**; colour is never the only signal.

| Status | Text | Tint |
|---|---|---|
| Draft, Cancelled (struck through) | `#5F5A5B` | `#EDEBEB` |
| In progress · Awaiting verification · Signatures collected/finalising | `#1F5FAD` | `#E8F0FA` |
| Returned for correction · due-soon text | `#8A4B00` | `#FBEFDF` |
| Completed | `#1E6B3A` | `#E6F2EA` |
| Rejected | `#59091E` | `#F6E6EA` |

### 3.2 Typography (Google Fonts, per guideline)
- English headings: **Inter** 600/700.
- Thai headings: **Noto Sans Thai** SemiCondensed (`font-stretch: 87.5%`, wdth axis) 600/700. One heading stack serves both languages: `Inter, 'Noto Sans Thai', sans-serif` (Inter has no Thai glyphs, so Thai falls through).
- Body, both languages: **Sarabun** 400/500/600 (the guideline spells it "Saraban"). EN body 15px, TH body 16px, line-height 1.5.
- References, dates, hashes, counts: Inter with `font-variant-numeric: tabular-nums`.
- Self-host the fonts in production (no runtime Google Fonts dependency inside the VPN); commit font licence files (OFL).

### 3.3 Shape, spacing, controls
- Radii: 6–8px controls, 10–12px cards/panels, 18px phone bottom-sheet top corners.
- Touch targets ≥44px everywhere; phone primary actions 52px tall, full width.
- Buttons: Primary (Blood Red fill), Secondary (Black Grey outline), Tertiary (light border), Disabled (`#EDEBEB` / `#5F5A5B`).
- Icons: line icons, ~1.6–1.8px stroke, matching guideline p.10. Use an open-source line set (e.g. Lucide) rather than hand-drawn SVGs.
- Logo: full-colour on light grounds, white on dark grounds (guideline p.4–5); minimum 40px mark / 60px full logo. Never use the colour logo on dark.

## 4. Screens

Each screen lists the handoff rules it must visibly honour.

### 4.1 My actions — 1A (desktop), 1B (phone)
- Tabs with counts; each row: type chip, reference, mini route bars (done/current/pending), title, meta (from, stage, parallel status), due (orange when ≤2 days), single primary action.
- "Assigned to you, not yet released": dashed card, lock icon, "View document" only. Being assigned grants visibility, not signing (§3).
- Phone shows only tabs the role has (MD: รอลงนาม · ยังไม่ถึงขั้นของฉัน).

### 4.2 Document detail — 2A
- Header: status chip with stage, type, method, classification label; actions Download · Return for correction · More.
- Left: server-rendered preview (no active content), version + manifest hash, page controls, signature fields (signed = green, waiting = red outline).
- Right tabbed panel:
  - **Route:** stages with role, person, state ("Released · waiting", "Assigned · can view, not yet released"), parallel stages, route mode/revision. Banner when `route_finalized = false`. Actions: Add signatory, Finalise route.
  - **Details:** document date, received-by-system time, due, classification ("label only"), source filename, tags ("never grant access"). Dates are distinct fields (§3, I5).
  - **Activity:** audit events with actor, UTC-stored / ICT-displayed time; "opened" is labelled an access event, not proof of reading. Export evidence package.
  - **Versions:** every version with manifest hash and signature count; superseded versions keep their signatures, not carried over (I2, I4).
  - **Access — "Who can access this document?":** by policy (MD always; VPs by default; dept admins; creator; signatories), Shared with (person/group picker), Excluded (with reason, author, date; remove), "Preview effective viewers (n)".

### 4.3 Signing flow — 2B (phone portrait), 2C (phone landscape)
1. **Read:** full document, stage progress, the signer's own field highlighted, attachments link; sticky "ลงนาม" plus "ตัวเลือกอื่น" (return / reject).
2. **Signature (full screen):** segmented choice *Use saved signature* (default when one exists) / *Draw new*. Draw pad fills the screen (≥300px tall minimum; ~520px on 390×844). "Save for next time" checkbox. Next disabled until a signature exists.
3. **Confirm (bottom sheet):** document, version + hash, signing role/stage, signature source, signature preview exactly as it will appear in the field, intent checkbox, reauthentication notice. Sign disabled until intent ticked.
4. **Sending:** explicit "not signed until the server confirms" (§4).
5. **Result:** success shows server time and "finalising" until the final artifact is durable (I3); network failure says not confirmed and that retry is safe (idempotent, I7); stale version says nothing was signed and opens the new version (I2).

### 4.4 Document register — 3A (desktop), 3B (phone)
- Search across title, reference, tags and extracted text; highlighted excerpts; scans awaiting OCR say they're searchable by metadata only.
- Saved views (chips) + "Save current view"; filters: department, type, status, method, document date, owner, tags.
- Table (desktop) with sortable columns and horizontal scroll; cards (phone). Unknown dates render as *Unknown*, imported records are labelled.
- Admin bulk bar: add tags, set paper location, export list (CSV).
- Counts read "documents you can access". Results, excerpts, counts and facets are permission-filtered server-side (§4).

### 4.5 Register document — 3C
1. **File:** upload with visible server checks (received time, private malware scan, PDF validation, SHA-256); material attachments with "changing later creates a new version".
2. **Details:** title, department, type (shows e-sign eligibility), document date ("date written on the document"), optional due, classification label ("does not change access"), description.
3. **Signing method:** Electronic (disabled with reason when type not eligible) · Physical (expected signatories, printable cover sheet with reference QR that only resolves after sign-in) · Already signed (imported provenance; unknown signing date/signatories as explicit checkboxes; paper custodian + location).
   - Electronic shows route template, release mode (ordered / manual / any order), stage list with pickers, excluded-person conflict message, and "Route is final" (default off).
4. **Access:** policy summary, share, **request** exclusion, preview viewers.
- Submit to department admin; drafts autosave.

### 4.6 Verify physical scan — 4A
- Side-by-side registered original vs signed scan, page by page.
- Checklist: completeness checks, each expected signatory Present/Missing with stated date (blank = Unknown), paper custodian and location.
- "Mark verified" only when every check passes; a Missing signature forces Return for correction. Copy states it is a visual check, not proof of identity. Verification records exactly which checks were ticked (§3 physical path, I5).

### 4.7 My requests — 4B
- Tabs: Not finished · Finished · All. Cards for Returned (reviewer comment, signatures kept but fresh signatures needed), In progress (who has it now), **"All currently assigned signatures collected; route not finalised"**, Draft (awaiting admin confirmation).

### 4.8 Confirm & release draft — 4C
- Admin confirms classification, owner, type/method, route, attachments one by one (change or confirm); release locked until all confirmed.
- Exclusion requests from creators shown with Apply / Decline-with-note; decision recorded.

### 4.9 Admin settings — 4D
- **Document types:** e-sign eligibility switch, stored signatures, default route template, default label. Changes affect newly registered documents only; audited.
- **Route templates:** role-based stages, release mode; documents can still be adjusted.
- **Roles & departments:** role → visibility and actions; MD assignment restricted and audited; Secretary disabled until scope decided; Technical administrator has no document visibility; department admins list.

## 5. Shared components

App shell (sidebar / bottom tabs / focused top bar) · Language toggle · Status chip · Type chip · Route mini-bars · Route stage list · Action row/card · Tabs (pill, underline, segmented) · Filter button + saved-view chip · Data table with bulk bar · Document preview frame · Signature field marker · Signature pad · Bottom sheet / full-screen sheet · Checklist item · Present/Missing segmented control · Banner (info, warning, conflict) · Access panel · Empty, loading, and error states for each list.

## 6. Signature capture rules

1. Capture strokes as vectors with pointer events (touch, pen, mouse) relative to the pad element's own bounding box. **Never rotate the pad with CSS transforms.** This keeps "up" equal to what the signer sees.
2. Store points normalised to the pad (0–1) with pad aspect ratio; re-render on resize/orientation change so a mid-signature rotation rescales instead of corrupting strokes.
3. On completion, crop to ink bounds and fit into the target field preserving aspect ratio.
4. The confirm step shows the fitted result exactly as it will be placed.
5. Do not rely on `screen.orientation.lock()` (unsupported in iOS Safari; Android requires fullscreen). Landscape is offered, never forced.
6. Stored signature: saved per user from a drawn signature, managed under Account › Signature, replaceable/removable. Applying it is a visual choice only; evidence comes from reauthentication + intent per signing (§3 signing contract). Evidence records the signature source (stored vs drawn).
7. Pen input must not be required; mouse and finger must work.

## 7. Language, dates, formatting
- All UI strings in resource files (TH, EN); no hard-coded copy. Role names come from configuration (§2), not code.
- Thai: `th-TH` with Buddhist calendar (e.g. 5 พ.ย. 2569, 14:32 น.). English: `en-GB`-style day-month-year (5 Nov 2026, 14:32 ICT).
- Store UTC; display the user's selected timezone (default Asia/Bangkok, labelled ICT).
- Long Thai titles wrap; headings use the condensed Thai face to control length.

## 8. Accessibility
- WCAG 2.2 AA contrast for all text (verified pairs in §3.1). Status = icon + label.
- Real `button`, `a`, `input`, `label`, `fieldset/legend`; tablists with `aria-selected`; switches with `role="switch"`; dialogs with `aria-modal`.
- Visible focus rings (add in implementation; mockups omit them).
- 44px minimum targets; no hover-only actions.

## 9. Offline and caching (UI consequences)
- No offline signing. Never show "signed" until the server confirms.
- No sensitive PDFs in service-worker or persistent caches; previews served with `Cache-Control: no-store`.

## 10. Screen-to-stage mapping

| Stage (§10) | Screens |
|---|---|
| Stage 1 — Central register | App shell, language toggle, Register (3A/3B), Register document with *direct upload/metadata* (3C steps 1, 2, 4), Document detail (Details, Activity, Versions, Access tabs), Admin: roles & departments, document types (labels only) |
| Stage 2 — Physical completion | 3C "Physical" and "Already signed" paths, cover sheet, Verify scan (4A), My actions "To verify", My requests (4B), Confirm & release (4C) |
| Stage 3 — Electronic signing | 3C "Electronic" path, Route tab, Signing flow (2B/2C), stored signature, My actions "To sign" / "Not yet released", Admin: e-sign eligibility, route templates |

## 11. UI verification

- Device matrix (pilot): iPhone (Safari), iPad + Apple Pencil, Android phone + stylus, Windows pen laptop, desktop mouse. Portrait and landscape; iPhone with portrait-orientation lock on; rotate mid-signature.
- Thai/English toggle on every screen; Thai long-title wrapping.
- Each screen has empty, loading, error, and no-permission states.
- Excluded users never see titles in lists, counts, search excerpts, notifications (test via API as well as UI).

## 12. Open decisions (UI-affecting)

| Decision | Owner | Affects |
|---|---|---|
| **Remote access for off-site signing**: how approved executive devices reach the app from outside the office (VPN with device trust, identity-aware access proxy, or other) without weakening data security or audit position. Until settled, the app is designed and piloted for office/existing-VPN use; mobile layouts are built but off-site use is not claimed as supported. | IT/security + sponsor | Stage 3 remote pilot; device test matrix (§11); possibly an approved-device check at sign-in |
| Reauthentication method before signing (passkey vs MFA prompt) | IT/security | Signing flow step 3 copy and interaction |
| Who may assign the MD role and grant cross-department access | Sponsor | Admin › Roles |
| Secretary visibility scope | Sponsor | Admin › Roles; navigation |
| Exact e-sign-eligible report types | Policy owner | Admin › Document types defaults |
| Notification channel | IT + product | Badges, reminders |
| Product name ("BPL eSign" used as placeholder) | Product owner | Shell, titles |
