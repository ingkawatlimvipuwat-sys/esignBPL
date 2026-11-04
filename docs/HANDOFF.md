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
- Stage 0, Stage 1 and **Stage 2 (paper signing)** complete and tested locally with synthetic data, plus D-033/D-034: backend 316 tests, frontend 70 tests, Playwright e2e 2 (Stage 1 and Stage 2 scenarios), `dotnet build -warnaserror` clean, `npm run build` OK — all run 2026-11-04. Backup→restore verified earlier (Stage 1; not re-run with Stage 2 tables).
- Thai UI strings added since D-033 (admin MD assignment, signing method, all `paper.*`, `verify.*`, `cover.*`, `form.import.*`, `importErrors.*` keys in th.json) were written without a native-speaker check; have someone read them.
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

## Next work
1. ~~D-033, D-034~~ done. ~~Stage 2 plan~~ (`docs/superpowers/plans/2026-11-04-stage-2-physical.md`, owner answers D-037) and ~~Stage 2 build~~ done (D-038 lists the defaults chosen while building; show them to the owner).
2. Stage 3 plan drafted: `docs/superpowers/plans/2026-11-04-stage-3-electronic.md` (owner answered Q1-Q4 = D-039: exact signature spots, signer may hand over; IT dependencies IT1-IT3 still open; PDFsharp 6.5+ is AGPL — stay on PdfPig or PDFsharp 6.2.4 MIT). Next: owner answers, then build from Task 1. Earlier note: ask the owner what is next. Candidates: Stage 3 plan (electronic signing; first an engineering decision on the signature/evidence mechanism, handoff §3); re-run backup/restore with Stage 2 tables; Thai review; owner walkthrough of the paper-signing screens.
3. Owner feedback 2026-11-04: worried the flow is complex for end users — keep screens to one clear next step (the paper card does this); prefer removing options over adding them.
