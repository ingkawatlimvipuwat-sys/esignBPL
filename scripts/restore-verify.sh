#!/usr/bin/env bash
# Usage: restore-verify.sh <backup-dir>
# Restores into a CLEAN scratch database and directory, then verifies:
#   1. archive checksums (MANIFEST.sha256)
#   2. every Ready file (file_artifacts.status = 2) exists in the restored storage with the SHA-256 recorded in the database
#   3. referential sanity (no version without a document), the audit event count and users with an empty issuer/subject (must be 0)
# Exit code 0 only when everything matches. The scratch database and directory are left in place for inspection;
# drop them yourself (the final line prints their names).
# The connecting role needs CREATEDB, and must be allowed to create the append-only trigger functions in the new database.
set -euo pipefail
[ $# -eq 1 ] || { echo "usage: $0 <backup-dir>" >&2; exit 2; }
B="$1"; export PGPASSWORD="${PGPASSWORD:-bpldocs-dev-only}"; U="${PGUSER:-bpldocs}"; H="${PGHOST:-localhost}"
( cd "$B" && sha256sum -c MANIFEST.sha256 )
DB="bpldocs_restore_$(date +%s)"; DIR=$(mktemp -d)
createdb -h "$H" -U "$U" "$DB"
# --no-comments: pg_trgm is pre-installed by the template database and owned by the superuser, so its COMMENT cannot be re-applied.
pg_restore -h "$H" -U "$U" -d "$DB" --no-owner --no-comments "$B/db.dump"
tar -C "$DIR" -xf "$B/storage.tar"
fail=0; checked=0
while IFS='|' read -r key sha; do
  checked=$((checked + 1))
  actual=$(sha256sum "$DIR/$key" 2>/dev/null | cut -d' ' -f1 || true)
  if [ "$actual" != "$sha" ]; then echo "MISMATCH $key"; fail=1; fi
done < <(psql -h "$H" -U "$U" -d "$DB" -tA -F'|' -c "SELECT storage_key, sha256 FROM file_artifacts WHERE status = 2")
orphans=$(psql -h "$H" -U "$U" -d "$DB" -tA -c "SELECT count(*) FROM document_versions v LEFT JOIN documents d ON d.id = v.document_id WHERE d.id IS NULL")
[ "$orphans" = "0" ] || { echo "ORPHAN VERSIONS $orphans"; fail=1; }
events=$(psql -h "$H" -U "$U" -d "$DB" -tA -c "SELECT count(*) FROM audit_events")
# Identity mappings are (issuer, subject); an empty one cannot match any sign-in. This counts them, it does not prove the mapping is correct.
unmapped=$(psql -h "$H" -U "$U" -d "$DB" -tA -c "SELECT count(*) FROM users WHERE coalesce(trim(issuer), '') = '' OR coalesce(trim(subject), '') = ''")
[ "$unmapped" = "0" ] || { echo "USERS WITHOUT ISSUER/SUBJECT $unmapped"; fail=1; }
echo "restored db=$DB dir=$DIR files_checked=$checked files_ok=$([ $fail = 0 ] && echo yes || echo no) audit_events=$events users_without_identity=$unmapped"
exit $fail
