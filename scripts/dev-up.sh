#!/usr/bin/env bash
# DEVELOPMENT ONLY: start Postgres, API (127.0.0.1:5080) and Vite (127.0.0.1:5173).
# --no-launch-profile is required: otherwise launchSettings.json overrides ASPNETCORE_URLS.
set -euo pipefail
cd "$(dirname "$0")/.."
scripts/dev-db.sh
mkdir -p .data/storage
( cd backend && ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5080 exec dotnet run --no-launch-profile --project src/BplDocs.Api ) &
( cd frontend && exec npm run dev -- --host 127.0.0.1 ) &
trap 'kill $(jobs -p) 2>/dev/null || true' INT TERM EXIT
wait
