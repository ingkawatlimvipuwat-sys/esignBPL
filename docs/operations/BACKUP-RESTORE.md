# Backup and restore (development procedure)

Scripts: `scripts/backup.sh`, `scripts/restore-verify.sh`. This procedure is proven on a developer machine with synthetic data. It is not a production backup solution (see "Not proven locally").

## What is backed up

| Item | Backed up here | Owner |
|---|---|---|
| PostgreSQL database (`pg_dump -Fc`): documents, versions, file records with SHA-256, access entries, audit events, outbox | Yes (`db.dump`) | This system |
| Document storage tree `documents/` under the storage root (`.data/storage` locally) | Yes (`storage.tar`) | This system |
| `MANIFEST.sha256` over both archives | Yes | This system |
| `quarantine/` (uploads not yet accepted) | No, on purpose: nothing in it is referenced by a Ready record | This system |
| Identity provider configuration, users and MFA | No | IT-owned |
| Application configuration and secrets (appsettings, OIDC settings, connection strings) | No | IT-owned |

## Order

1. Database dump first, then the storage archive. Files are written to storage before the database rows that reference them, so every file referenced by the dump exists in the later archive. The reverse order could produce rows without files.
2. Then checksums are written to `MANIFEST.sha256`.

Storage keys in `file_artifacts.storage_key` look like `documents/<documentId>/<versionId>/<fileId>.pdf` and are relative to the storage root, which is why the archive is created with `tar -C <storage-root> ... documents`.

## Back up

```bash
scripts/backup.sh bpldocs_dev .data/storage .data/backups
```

Real output:

```
.data/backups/20261103T124608Z
```

Contents: `db.dump` (46 KB), `storage.tar` (50 KB), `MANIFEST.sha256`. Credentials default to the dev-only role; override with `PGUSER`, `PGPASSWORD`, `PGHOST`.

## Restore and verify

```bash
scripts/restore-verify.sh .data/backups/20261103T124608Z
```

The script never touches the live database. It:

1. checks the archives against `MANIFEST.sha256`;
2. creates a clean database `bpldocs_restore_<epoch>` and a clean temp directory, restores the dump and unpacks the storage;
3. for every `file_artifacts` row with `status = 2` (`FileStatus.Ready`) compares the SHA-256 recorded in the database with the SHA-256 of the restored file;
4. checks there are no document versions without a document, counts audit events, and counts users with an empty `issuer` or `subject` (must be 0; non-zero fails the run);
5. prints one summary line and exits 0 only if everything matched.

Real output (12 Ready files, 47 audit events):

```
db.dump: OK
storage.tar: OK
restored db=bpldocs_restore_1793709980 dir=/tmp/tmp.g8FxSq3QnB files_checked=12 files_ok=yes audit_events=47 users_without_identity=0
exit=0
```

The append-only triggers were present in the restored database (`audit_events_no_truncate`, `audit_events_no_update_delete`, `document_versions_immutable`, `file_artifacts_guard_trg`).

### Negative test: corruption is detected

One byte of one stored PDF was changed inside a copy of the backup (`storage.tar` extracted, byte 100 overwritten, re-archived), and `MANIFEST.sha256` was regenerated so the archive check passes and only the per-file database hash check can catch it:

```
db.dump: OK
storage.tar: OK
MISMATCH documents/45c8789304434146b58858dec609611d/7102dcef88484aa4b718bdcef5eb9365/30c3ee80968a481c988660d9860b14db.pdf
restored db=bpldocs_restore_1793709990 dir=/tmp/tmp.Z76JobfXvI files_checked=12 files_ok=no audit_events=47
exit=1
```

A tampered archive without a regenerated manifest fails earlier, at `sha256sum -c`.

### Cleanup

The script leaves the scratch database and directory for inspection. Drop them when done:

```bash
su postgres -c "dropdb bpldocs_restore_<epoch>"; rm -rf <dir printed in the summary>
```

## Requirements and gotchas

- The restoring role needs `CREATEDB`. It must also be allowed to create the functions behind the append-only triggers (the dump contains the `audit_events_*`, `document_versions_immutable`, `file_artifacts_guard` and, since Stage 2, `stage2_block_mutation` (on `physical_verifications` and `custody_events`, and since Stage 3 also on `signature_evidence`) functions and triggers; signed scans are ordinary `file_artifacts` rows, so the file check covers them). The dev role `bpldocs` owns its databases and can; in a hardened setup the restore must be run by a role allowed to create functions in the target database, otherwise the append-only protection is missing from the restored database.
- `pg_restore` runs with `--no-owner --no-comments`. The `pg_trgm` extension is pre-installed by the template database and owned by the superuser, so re-applying its `COMMENT` fails and would abort the script.
- To restore for real: restore into a new database, run the verification, and only then point the application at it and put the storage tree in place. Never restore over a live database.
- Restoring does not replay outbox messages or reconcile uploads. `UploadReconciler` exists but is not yet scheduled or callable by an operator (D-030), so after a restore the per-file hash check in `restore-verify.sh` is the only consistency check available.

## Not proven locally

- **Identity mappings and audit integrity are not verified.** `restore-verify.sh` only checks that no user has an empty `issuer`/`subject`; it does not check that the mappings still match the identity provider, and it does not verify audit-chain integrity (no hash chain exists, and the script only counts audit rows). Restored accounts must be reconciled with IT before sign-in is enabled.
- SMB share behaviour (permissions, locking, latency); local storage is a plain directory.
- Encryption of backups at rest and in transit, and key management.
- RTO and RPO. Backup frequency, retention, off-site copies and restore time targets are owned by IT (handoff section 11).
- Identity provider and application configuration recovery (IT-owned).
- Restore of a database much larger than the synthetic dataset.

## Re-run with Stage 3 data (2026-11-17)

`scripts/backup.sh bpldocs_dev .data/storage <out>` then `scripts/restore-verify.sh <out>/<timestamp>` on the development database after the Stage 3 browser tests: `db.dump: OK`, `storage.tar: OK`, `files_checked=44 files_ok=yes audit_events=471 users_without_identity=0`. In the restored database: 26 signature records, 12 final PDF / evidence files, 18 routes, both `signature_evidence_no_*` triggers present, and an `UPDATE signature_evidence` was refused by the trigger. Synthetic data only.
