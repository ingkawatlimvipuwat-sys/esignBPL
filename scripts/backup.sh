#!/usr/bin/env bash
# Usage: backup.sh <db-name> <storage-root> <out-dir>
# Order matters: database dump FIRST, then storage. Files are written before the rows that reference them,
# so every file the dump references exists in the later storage archive.
# Dev default password is for the local development role only; set PGPASSWORD/PGUSER/PGHOST elsewhere.
set -euo pipefail
[ $# -eq 3 ] || { echo "usage: $0 <db-name> <storage-root> <out-dir>" >&2; exit 2; }
DB="$1"; ROOT="$2"; OUT="$3"; TS=$(date -u +%Y%m%dT%H%M%SZ)
export PGPASSWORD="${PGPASSWORD:-bpldocs-dev-only}"
mkdir -p "$OUT/$TS"
pg_dump -h "${PGHOST:-localhost}" -U "${PGUSER:-bpldocs}" -Fc "$DB" -f "$OUT/$TS/db.dump"
tar -C "$ROOT" -cf "$OUT/$TS/storage.tar" documents
( cd "$OUT/$TS" && sha256sum db.dump storage.tar > MANIFEST.sha256 )
echo "$OUT/$TS"
