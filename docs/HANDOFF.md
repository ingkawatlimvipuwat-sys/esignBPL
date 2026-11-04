# Handoff — BPL eSign (read this first in a new session)

Updated 2026-11-04. Branch: `claude/beautiful-fermat-5rfdjy` (push only, no PR unless asked).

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
- Decisions: `docs/DECISIONS.md` (D-001…D-036). Security: `docs/THREAT-MODEL.md`, `docs/PERMISSION-MATRIX.md`, `docs/INVARIANTS.md`. Ops: `docs/operations/BACKUP-RESTORE.md`. IT brief (Thai): `docs/IT-BRIEFING-TH.md`.
- Brand assets: `frontend/public/brand/`. Brand guide PDF was uploaded in chat (not in repo): colours Black Grey #201B18, Grey #A3A0A1, Snow #F2F2F2, Deep Red #59091E, Blood Red #C7233E (primary action), Light Red #EE2645 (large accents only); fonts Inter / Noto Sans Thai SemiCondensed / Sarabun.

## State (verified 2026-11-04)
- Stage 0 + Stage 1 complete and tested locally with synthetic data; D-033 and D-034 implemented on top: backend 251 tests, frontend 60 tests, Playwright e2e 1 (Stage 1 gate scenario, now ticks a signing method) — all passing. Backup→restore verified earlier (not re-run).
- Thai UI strings added for D-033/D-034 were written without a native-speaker check; have someone read them (search th.json for `helpAssigner`, `self_assignment`, `methodNote`, `methodRequired`, `methodPhysicalOnly`, `methodAlreadySigned`, `ManageAccessExceptions`).
- Not production-ready: no real IdP/MFA tested, dev scanner only, local disk instead of SMB share, reconciler not scheduled (D-030), DB role split not enforced (D-009). See README "Status".

## Run locally (container facts)
```bash
scripts/dev-db.sh                                   # starts Postgres 16 + dev DB (needed after every container restart)
cd backend && dotnet build -nologo && dotnet test   # NEVER pass -nologo to dotnet test
cd backend && ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5080 dotnet run --no-launch-profile --project src/BplDocs.Api
cd frontend && npm ci && npm test && npm run typecheck && npx playwright test
cd frontend && npm run dev -- --host 127.0.0.1      # :5173, proxies /api to :5080
```
- .NET 10 SDK comes from Ubuntu apt (`dotnet-sdk-10.0`) if missing. dotnet-ef: `backend/.tools/dotnet-ef` (gitignored; reinstall with `dotnet tool install --tool-path .tools dotnet-ef --version 10.0.14`).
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

## Next work (owner chose Stage 2; IT is busy)
1. ~~D-033, D-034~~ done (commits 740addb, 9891f17).
2. ~~Write the Stage 2 plan~~ drafted: `docs/superpowers/plans/2026-11-04-stage-2-physical.md` (owner questions Q1–Q4 inside; defaults stated). Original brief: write the Stage 2 plan (`docs/superpowers/plans/…-stage-2-physical.md`) from handoff §3 "Physical signature path", §10 Stage 2 gate, UI spec §4.5 (Physical / Already-signed paths), §4.6 (verify scan), §4.7–4.8. Key items: expected signatories, printable cover sheet with reference QR (QR = reference only, resolves after sign-in), signed-scan upload, verification checklist (visual check, not proof of identity), return for correction, paper custodian/location, historical import with explicit unknowns, "To verify" in My actions. Gate: upload alone never marks verified; failed verification returns for correction; imported records keep unknown dates distinct from upload dates; final record keeps original PDF + signed scan + verification + history.
3. Show the owner the plan in plain English before building. Build inline, test-first, commit per task, push.
