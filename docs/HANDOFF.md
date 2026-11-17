# Handoff — BPL eSign (read this first in a new session)

Updated 2026-11-17. Branch: `claude/exciting-sagan-kw3dz8` (continues `claude/beautiful-fermat-5rfdjy`, which is fully contained in it; push only, no PR unless asked).

## Working with the product owner
- Speak plain, non-technical English. Short answers. Ask before long answers.
- Ground claims in what was actually run; never claim tests passed without running them.
- **Cost:** do the work inline. Do NOT spawn subagents/reviewers unless the owner asks. Review your own diffs.
- Every commit ends with the session's attribution trailer lines; no model names elsewhere.

## Where things are
- Requirements (the original handoff): `docs/design/DOCUMENT-MANAGEMENT-DESIGN.md`
- UI spec (approved): `docs/superpowers/specs/2026-11-03-document-management-ui-design.md`
- UI mockups (approved, private): https://claude.ai/artifact/Q8vrJbGsxXn7KEZmzxtwL5 — frames 4A (verify scan), 4B (my requests), 4C (confirm draft) cover Stage 2.
- Stage 0–1 plan (done): `docs/superpowers/plans/2026-11-03-stage-0-1-register.md`
- Decisions: `docs/DECISIONS.md` (D-001…D-042). Security: `docs/THREAT-MODEL.md`, `docs/PERMISSION-MATRIX.md`, `docs/INVARIANTS.md`. Ops: `docs/operations/BACKUP-RESTORE.md`. IT brief (Thai): `docs/IT-BRIEFING-TH.md`.
- Brand assets: `frontend/public/brand/`. Brand guide PDF was uploaded in chat (not in repo): colours Black Grey #201B18, Grey #A3A0A1, Snow #F2F2F2, Deep Red #59091E, Blood Red #C7233E (primary action), Light Red #EE2645 (large accents only); fonts Inter / Noto Sans Thai SemiCondensed / Sarabun.

## State (verified 2026-11-17)
- Stage 0, 1, 2 (paper signing) and **Stage 3 (electronic signing)** are built and tested locally with synthetic data. Run 2026-11-17: backend 485 tests (173 domain + 312 integration), `dotnet build -warnaserror` clean; frontend 93 tests, typecheck clean, `npm run build` OK; Playwright 3 scenarios (Stage 1, 2, 3); the built app checked under the production CSP (`npx playwright test --config playwright.csp.config.ts`, 1 passed); backup then restore verified with Stage 3 tables and files (44 files, signature records and their append-only trigger present).
- One Playwright run of the three scenarios failed once in the paper scenario right after a build; four later runs passed. Cause not found; treat as a possible timing flake.
- Stage 3 in one paragraph: the admin lists signers in stages and places each signature spot on the page; signers read, draw (or reuse) a signature, tick intent, confirm identity and sign; each signature is its own append-only, hash-chained record bound to the exact version; return / reject / hand over / replace / late additions are supported; when a final route is fully signed a background job builds the final PDF (signatures in their spots + evidence page) and an evidence JSON, and only then is the document Completed. Details: D-040, D-041, D-042; `docs/PERMISSION-MATRIX.md` "Stage 3"; `docs/THREAT-MODEL.md` "Stage 3".
- **Not done / cannot be done here:** gate 7 device tests (`docs/operations/DEVICE-TEST-CHECKLIST.md`, never run); identity confirmation against a real identity provider and MFA (D-042, simulated in development); company seal on the final PDF [IT2]; notifications [IT3].
- **Needs a Thai reader:** every Stage 3 string in `frontend/src/i18n/th.json` (`route.*`, `sign.*`, `place.*`, `signature.*`, `viewer.*`, new `activity.*`, `myActions.*`), the Thai intent sentence in `SigningEndpoints.IntentTexts`, and the Thai lines on the evidence page (`FinalPdfBuilder`), plus the earlier Stage 2 strings. Also look at a real evidence page: tone marks are placed by a simple rule (D-040).
- Not production-ready: no real IdP/MFA tested, dev scanner only, local disk instead of SMB share, reconciler not scheduled (D-030), DB role split not enforced (D-009), signature records not protected against a database administrator (threat model). See README "Status".

## Run locally (container facts)
```bash
scripts/dev-db.sh                                   # starts Postgres 16 + dev DB (needed after every container restart)
cd backend && dotnet build -nologo && dotnet test   # NEVER pass -nologo to dotnet test
cd backend && ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5080 dotnet run --no-launch-profile --project src/BplDocs.Api
cd frontend && npm ci && npm test && npm run typecheck && npx playwright test --trace off
cd frontend && npm run dev -- --host 127.0.0.1      # :5173, proxies /api to :5080
```
- .NET 10 SDK comes from Ubuntu apt (`apt-get update && apt-get install -y dotnet-sdk-10.0`; the update is needed first) if missing. dotnet-ef: `backend/.tools/dotnet-ef` (gitignored; reinstall with `dotnet tool install --tool-path .tools dotnet-ef --version 10.0.14`).
- `dotnet run` ignores ASPNETCORE_URLS without `--no-launch-profile`.
- Playwright Chromium: if launch fails use `/opt/pw-browsers/chromium-1243/chrome-linux64/chrome`.
- Kill processes by PID (`lsof -ti tcp:5080 -sTCP:LISTEN`), never broad pkill.
- curl to localhost needs `--noproxy '*'`.

## Owner answers received 2026-11-04 (now in DECISIONS)
- D-022 changed: everyone who can view a document sees its exclusion list (cross-checking). Done in code + tests.
- D-033: MD-role assignment and cross-department access exceptions → system admins (IT), MDs, VPs. **Done** (new capability `ManageAccessExceptions`; also confirm drafts; IT may self-grant, flagged; MD/VP/IT may assign only the MD role).
- D-034: department admin ticks Electronic or Physical at confirm time when the type allows both. **Done** (no default; physical-only types get Physical; imported already-signed keep AlreadySigned).
- D-036 (owner answers 2026-11-04): nobody can give themselves the MD role; access changes are visible in the document history to everyone who can view it; last records admin is protected.
- D-035: Secretary role stays off until these are answered (owner said 2026-11-04: on hold, not known yet — don't ask again unless they raise it):
  1. Whose documents does a secretary see — one executive's, a department's, or everything that executive can see?
  2. Can a secretary register/upload documents on an executive's behalf?
  3. Can a secretary build or change signing routes, release stages, or send reminders?
  4. Can a secretary see exclusion lists and activity history?
  5. Should a secretary be able to download, or view only?
  (A secretary never signs for anyone — already fixed in the handoff.)

## Next work
1. Stage 3 is built (plan `docs/superpowers/plans/2026-11-04-stage-3-electronic.md`, all tasks ticked). **Show the owner D-041** (defaults chosen while building; the main one: a route is final by default so the last signature completes the document) and walk through the signing screens.
2. Owner / IT answers still open: [IT1] identity provider and MFA for the sign-in-again step (D-042), [IT2] company seal, [IT3] notifications; D-035 secretary role (on hold, do not ask again unless raised).
3. Candidates for what is next (ask the owner): Thai review; device tests on real phones/tablets; a production-like run with the real identity provider; scheduling the upload reconciler (D-030); independent copy of signature records (threat model).
4. Owner feedback 2026-11-04 still applies: keep screens to one clear next step; prefer removing options over adding them. In Stage 3 the per-signer admin actions sit under one "Change" control, and signer extras under "Other options".
5. Local helpers: `Finalisation:WorkerEnabled=false` stops the background finalisation (tests use it); `Finalisation:PollSeconds` sets how often it looks (default 5).
