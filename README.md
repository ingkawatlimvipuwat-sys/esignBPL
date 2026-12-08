# BPL eSign — internal document register and signing

Status: Stage 0–1 (foundations and central register), Stage 2 (paper signing) and Stage 3 (electronic signing: signing routes in stages, signature spots on the page, signing on phone/tablet/computer, return / reject / hand over, final PDF with an evidence page) implemented and verified locally with synthetic data. **Not production-ready**; see "Status" below.

- Requirements: `docs/design/DOCUMENT-MANAGEMENT-DESIGN.md`
- UI spec: `docs/superpowers/specs/2026-11-03-document-management-ui-design.md`
- Plans: `docs/superpowers/plans/2026-11-03-stage-0-1-register.md`, `docs/superpowers/plans/2026-11-04-stage-2-physical.md`, `docs/superpowers/plans/2026-11-04-stage-3-electronic.md`
- Decisions: `docs/DECISIONS.md`
- **Open items at IT handover (EN/TH): `docs/OPEN-ITEMS.md`**

## Status

### Runs locally and is verified

Everything below runs on a developer machine with synthetic data. Verified at the commit that added this section:

| What | Command | Result |
|---|---|---|
| Backend build, warnings as errors | `cd backend && dotnet build -nologo -warnaserror` | 0 warnings, 0 errors |
| Backend tests (domain policy matrix, PostgreSQL integration, API, storage, uploads) | `cd backend && dotnet test` | 485 passed, 0 failed (2026-11-17) |
| Frontend types, component tests, production build | `cd frontend && npm ci && npm run typecheck && npm test && npm run build` | typecheck clean; 93 tests passed (19 files); build succeeded (2026-11-17) |
| End-to-end in Chromium: Stage 1 (register, confirm, exclude a VP, share, download), Stage 2 (paper signing) and Stage 3 (route, signing on a phone-sized screen, lost connection, return, correction, re-sign, completion) | `cd frontend && npx playwright test --trace off` | 3 passed (2026-11-17; one earlier run had a single unexplained failure in the Stage 2 scenario) |
| Built app under the production Content-Security-Policy (document viewer, signature spots) | `cd frontend && npm run build && npx playwright test --config playwright.csp.config.ts` | 1 passed (2026-11-17) |
| Backup and verified restore (database + files, SHA-256 per file) | `scripts/backup.sh`, `scripts/restore-verify.sh` | `docs/operations/BACKUP-RESTORE.md` has the real output, including the corruption negative test |

What exists: synthetic identities and switcher, central authorization (MD, VP, exclusions, grants, department and records administration), versioned immutable PDF storage with a recoverable upload protocol, metadata and text search, access management with exclusion requests, append-only audit history, Thai/English UI, admin screens, paper signing (Stage 2) and electronic signing (Stage 3).

Enforcement and evidence: `docs/PERMISSION-MATRIX.md` (actors x actions with the proving tests), `docs/THREAT-MODEL.md`, `docs/INVARIANTS.md` (handoff section 8 with runnable commands), `docs/DECISIONS.md`.

### Mocked or local-only (must not be mistaken for production)

- **Authentication:** development login (pick a synthetic user), enabled only in the Development environment with `Auth:DevLogin:Enabled=true`, and only for loopback callers (D-031). The OIDC sign-in/out plumbing (`GET /auth/login`, `POST /api/v1/auth/logout`, claims mapping, cookie settings) exists, but **OIDC and MFA login have never been exercised against a real identity provider**: IT must configure the provider and the flow must be tested end to end (including unknown-account, expired-session and logout behaviour) before any pilot. Outside Development the host refuses to start without OIDC settings.
- **Malware scanning:** `DevSignatureScanner` only recognises the EICAR test string. Outside Development the `NotConfiguredScanner` rejects every upload (fail closed).
- **Document storage:** a local directory (`.data/storage`), not the SMB share. Atomic no-overwrite publication is proven locally only (D-012, D-029).
- **Database:** one development role owns everything (`scripts/dev-db.sh`, dev-only password).
- **Data:** all documents, people and departments are synthetic.

### Needs IT or policy decisions before any real-data pilot

- Identity provider with MFA (preferably passkeys), account provisioning, offboarding and recovery; issuer/subject mapping rules.
- SMB share and its service identity; validation of atomic no-replace writes, hard-link support, permissions and latency on that mount.
- A private malware-scanning service (no public analysis services) behind `IMalwareScanner`.
- HTTPS, DNS and VPN routing; remote off-site access is undecided and out of scope (D-004).
- Backup encryption, retention, off-site copies, RTO and RPO (none are assumed here).
- Production database roles: separate migration owner and a runtime role limited to INSERT/SELECT on `audit_events` (D-009), independent evidence copies for tamper detection, operator access controls.
- Scheduling and alerting for the upload reconciler (implemented and tested but not run by anything yet, D-030).
- Sponsor decisions in handoff section 12: who may change exclusions and assign the MD role, classification effects, secretary role, retention.
- Not built yet: notifications, machine clients, OCR, a certificate seal on the final signed PDF.
- Electronic signing (Stage 3): identity confirmation is simulated in development and untested with a real identity provider or MFA (D-042); real phones, tablets and the VPN are untested (`docs/operations/DEVICE-TEST-CHECKLIST.md`); signature records are detectable-if-edited but not protected against a database administrator (`docs/THREAT-MODEL.md`); Thai wording needs a native review.

### Not production-ready

This is a Stage 0-1 local build. No real documents, accounts or network exposure are supported. The application does not and cannot stop a privileged host or database administrator from reading or altering data (`docs/THREAT-MODEL.md`).

## Local development (synthetic data only)

Prerequisites: .NET SDK 10.0.1xx, Node 22, PostgreSQL 16 (Chromium for Playwright is pre-installed; do not run `playwright install`).

```bash
scripts/dev-db.sh                     # once: dev role + database (dev-only password)
cd backend && dotnet test             # unit + integration tests (needs Postgres; no extra flags)
cd frontend && npm ci && npm test     # component tests
cd frontend && npx playwright test    # end-to-end; reuses API :5080 / UI :5173 if running, else starts them
scripts/dev-up.sh                     # run API http://127.0.0.1:5080 and UI http://127.0.0.1:5173
```

Run the API by hand with `cd backend && ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5080 dotnet run --no-launch-profile --project src/BplDocs.Api`.
`--no-launch-profile` is required, otherwise `launchSettings.json` overrides `ASPNETCORE_URLS`.
The Playwright HTML report is written to `frontend/playwright-report/` (git-ignored); open it with `npx playwright show-report`.

Development login is a synthetic-user switcher in the sidebar, available only in the Development environment when `Auth:DevLogin:Enabled` is true (set in `appsettings.Development.json`) and only from loopback addresses. Any other environment refuses to start without OIDC configuration.

### Building the UI for same-origin hosting

Outside Development the API serves the built SPA itself (D-032), so the browser sees one origin (cookies and CSRF need no cross-site setup):

```bash
cd frontend && npm run build   # writes backend/src/BplDocs.Api/wwwroot (git-ignored, emptied on every build)
```

Then run the API with a non-Development environment and OIDC settings. HTML responses carry a Content-Security-Policy, `X-Frame-Options: DENY` and `Referrer-Policy: no-referrer`. During development keep using Vite on :5173, which proxies `/api` to the API.

Backup and restore: see `docs/operations/BACKUP-RESTORE.md`.
