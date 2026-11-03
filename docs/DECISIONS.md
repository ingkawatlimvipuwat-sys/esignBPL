# Decision log

Format: ID · date · decision · why · status (Confirmed = product owner; Default = conservative choice made during implementation, needs confirmation) · reversible how.

| ID | Date | Decision | Why | Status |
|---|---|---|---|---|
| D-001 | 2026-11-03 | Stack: React/TS + ASP.NET Core (.NET 10 LTS) + PostgreSQL 16 | Handoff proposal; confirmed by product owner | Confirmed |
| D-002 | 2026-11-03 | Stored signatures allowed (Stage 3) | Product owner | Confirmed |
| D-003 | 2026-11-03 | Creators request exclusions; department admins apply | Product owner | Confirmed |
| D-004 | 2026-11-03 | Remote off-site access out of scope until IT decides; app never trusts network location | Product owner + handoff §5 | Confirmed (open with IT) |
| D-005 | 2026-11-03 | Shouldly instead of FluentAssertions (v8 is commercially licensed) | Licence risk | Default |
| D-006 | 2026-11-03 | Tests run on Microsoft.Testing.Platform (xUnit v3), not VSTest; run `dotnet test` without `-nologo` | .NET 10 SDK no longer supports VSTest with xunit.v3 4.x | Default |
| D-007 | 2026-11-03 | Records administrators may manage access (grants/exclusions) without themselves having view access, to handle cross-department exceptions (handoff §2). Every access change is audited; self-grants are flagged in the audit summary (implemented in the access API task) | Handoff §2 cross-department exceptions; conservative via audit | Default |
| D-008 | 2026-11-03 | Role capabilities other than AdministerDepartment apply only from organisation-wide memberships; department-scoped memberships never grant organisation-wide visibility | Fail closed | Default |
| D-009 | 2026-11-03 | Production uses a separate migration-owner role; the runtime role gets only SELECT/INSERT on audit_events (no UPDATE/DELETE/TRUNCATE/ALTER), so it cannot disable the append-only triggers. Local dev uses one role. No code needed now | Defence in depth for I6 (append-only audit) | Default |
| D-010 | 2026-11-03 | Active-content markers (/JavaScript, /JS, /Launch, /EmbeddedFile, /RichMedia, /XFA, /SubmitForm) anywhere in a PDF reject the upload; encrypted PDFs are rejected too. Conservative; may reject some legitimate forms with attachments | Handoff §7 disable active content; fail closed | Default |
| D-011 | 2026-11-03 | Production malware scanner not configured, so uploads are rejected outside Development (NotConfiguredScanner). The dev scanner only detects the EICAR test string and is not a real scanner | Handoff §7 private scanning service required; fail closed | Default |
| D-012 | 2026-11-03 | Parent directory is not fsynced after the rename (no portable .NET API); the reconciler reports Ready rows whose file is missing. Atomic no-overwrite rename must be validated on the production SMB mount before a real-data pilot | Durability limit of the filesystem adapter; handoff Stage 1 gate | Default |
| D-013 | 2026-11-03 | PdfInspector: raw-byte marker scan, then strict PdfPig parse and a walk of every cross-reference object (dictionary keys, names with hex escapes decoded, arrays, stream dictionaries; stream content is not decoded) rejecting JavaScript, JS, Launch, EmbeddedFiles, EmbeddedFile, RichMedia, XFA, SubmitForm, AA, GoToR, ImportData. Strict parse failure is "malformed"; password/encryption is "encrypted". Content hidden inside compressed streams other than object streams is not inspected | Defence in depth, fail closed; a real scanner (D-011) remains required | Default |
