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
