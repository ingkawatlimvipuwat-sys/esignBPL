#!/usr/bin/env bash
# DEVELOPMENT ONLY. Creates a local role and database with a throwaway password.
set -euo pipefail
pg_ctlcluster 16 main start 2>/dev/null || true
run() { su postgres -c "psql -v ON_ERROR_STOP=1 -tAc \"$1\""; }
if [ "$(run "SELECT 1 FROM pg_roles WHERE rolname='bpldocs'")" != "1" ]; then
  run "CREATE ROLE bpldocs LOGIN CREATEDB PASSWORD 'bpldocs-dev-only'"
fi
if [ "$(run "SELECT 1 FROM pg_database WHERE datname='bpldocs_dev'")" != "1" ]; then
  run "CREATE DATABASE bpldocs_dev OWNER bpldocs"
fi
su postgres -c "psql -d bpldocs_dev -c 'CREATE EXTENSION IF NOT EXISTS pg_trgm'"
su postgres -c "psql -d template1 -c 'CREATE EXTENSION IF NOT EXISTS pg_trgm'"
echo "dev database ready: Host=localhost;Database=bpldocs_dev;Username=bpldocs;Password=bpldocs-dev-only"
