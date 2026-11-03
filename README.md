# BPL eSign — internal document register and signing

Status: Stage 0–1 in development. Local only; not production-ready.

- Requirements: `docs/design/DOCUMENT-MANAGEMENT-DESIGN.md`
- UI spec: `docs/superpowers/specs/2026-11-03-document-management-ui-design.md`
- Plan: `docs/superpowers/plans/2026-11-03-stage-0-1-register.md`
- Decisions: `docs/DECISIONS.md`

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

Development login is a synthetic-user switcher in the sidebar, available only in the Development environment. Any other environment refuses to start without OIDC configuration.

Backup and restore: see `docs/operations/BACKUP-RESTORE.md`.
