# Stage 0–1: Foundations and Central Register — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A locally runnable, test-covered central document register: synthetic identities, central authorization (MD / VP / exclusions / grants), immutable versioned PDF storage with a recoverable upload protocol, metadata + text search, access management, append-only audit history, a bilingual (TH/EN) React UI in BPL branding, and a tested backup/restore procedure.

**Architecture:** Modular monolith. `BplDocs.Domain` holds persistence-ignorant entities and the central authorization policy (pure functions, unit-tested as a full actor × document matrix). `BplDocs.Infrastructure` holds EF Core/PostgreSQL persistence, the SQL form of the same policy (parity-tested against the pure policy), the filesystem storage adapter, upload validation, PDF text extraction and the audit/outbox writer. `BplDocs.Api` is the ASP.NET Core host exposing a versioned JSON API (`/api/v1`), dev-only synthetic authentication and an OIDC slot that fails closed. `frontend/` is a Vite + React + TypeScript SPA that only talks to the API.

**Tech Stack:** .NET 10 (SDK 10.0.114), ASP.NET Core minimal APIs, EF Core 10 + Npgsql 10.0.3, PostgreSQL 16 (+ `pg_trgm`), PdfPig 0.1.16, xUnit v3 4.0.2 + Shouldly 4.3.0; Node 22, Vite 8, React 19, TypeScript, React Router 7, TanStack Query 5, i18next 26, Vitest 5, Testing Library, Playwright (pre-installed Chromium), Lucide icons, Fontsource fonts.

**Source documents:** `docs/design/DOCUMENT-MANAGEMENT-DESIGN.md` ("handoff", §n) and `docs/superpowers/specs/2026-11-03-document-management-ui-design.md` ("UI spec").

**Out of scope here (later plans):** physical-signature workflow and verification (Stage 2), electronic signing, routes, signature capture (Stage 3), real IdP/MFA, SMB share, malware-scanning service, OCR, notifications, remote access. Each has an interface or explicit "not configured → fail closed" behaviour in this plan.

---

## Conventions for every task

- Work from repo root `/home/user/esignBPL`. Backend commands run in `backend/`, frontend in `frontend/`.
- Environment for every shell: `export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1`.
- PostgreSQL must be running: `pg_ctlcluster 16 main start` (idempotent). Test role created by Task 2.
- TDD: write the test, run it and see it fail, implement, see it pass, commit.
- Commit messages: Conventional Commits; end each message with the two attribution lines required by the session (`Co-Authored-By: …` and `Claude-Session: …`).
- Never commit secrets. Dev-only passwords live only in `scripts/dev-db.sh` and `appsettings.Development.json`, both clearly marked development-only.
- Open decisions met during implementation: choose the most conservative option the handoff allows, record it in `docs/DECISIONS.md` (format in Task 1), continue.
- Push after every 2–3 tasks: `git push -u origin claude/beautiful-fermat-5rfdjy`.

## File structure

```
backend/
  BplDocs.slnx
  global.json
  Directory.Build.props            # nullable, warnings-as-errors, LangVersion
  Directory.Packages.props         # central package versions
  src/
    BplDocs.Domain/
      Organization/ Capability.cs, User.cs, Department.cs, Role.cs, Membership.cs, Group.cs
      Access/ Actor.cs, AccessEntry.cs, DocumentAccessFacts.cs, DocumentAccessPolicy.cs
      Documents/ Document.cs, DocumentType.cs, DocumentVersion.cs, FileArtifact.cs,
                 Enums.cs, DocumentReference.cs, ExclusionRequest.cs, SavedView.cs
      Audit/ AuditEvent.cs, OutboxMessage.cs
    BplDocs.Infrastructure/
      Persistence/ BplDocsDbContext.cs, Configurations/*.cs, Migrations/*,
                   DocumentVisibility.cs, ReferenceGenerator.cs, ActorLoader.cs, DesignTimeFactory.cs
      Storage/ IFileStore.cs, LocalFileStore.cs, StorageKeys.cs
      Uploads/ IMalwareScanner.cs, DevSignatureScanner.cs, NotConfiguredScanner.cs,
               PdfInspector.cs, UploadService.cs, UploadReconciler.cs
      Text/ PdfTextExtractor.cs
      Audit/ AuditWriter.cs
      Seeding/ SyntheticData.cs
    BplDocs.Api/
      Program.cs, appsettings.json, appsettings.Development.json
      Auth/ DevAuthenticationHandler.cs, AuthSetup.cs, CurrentActor.cs
      Endpoints/ MeEndpoints.cs, DocumentEndpoints.cs, FileEndpoints.cs, AccessEndpoints.cs,
                 ExclusionRequestEndpoints.cs, AdminEndpoints.cs, SavedViewEndpoints.cs, DevEndpoints.cs
      Contracts/ *.cs (request/response records)
      Errors/ Problems.cs
  tests/
    BplDocs.Domain.Tests/  AccessPolicyMatrixTests.cs, ActionPolicyTests.cs, DocumentReferenceTests.cs
    BplDocs.Integration.Tests/
      Infrastructure/ PostgresDatabase.cs, ApiFactory.cs, TestPdfs.cs, TestActors.cs
      Persistence/ VisibilityParityTests.cs, ReferenceGeneratorTests.cs, AuditAppendOnlyTests.cs
      Storage/ LocalFileStoreTests.cs
      Uploads/ UploadServiceTests.cs, UploadReconcilerTests.cs, PdfInspectorTests.cs
      Api/ DocumentApiTests.cs, AccessApiTests.cs, SearchApiTests.cs, DownloadApiTests.cs,
           AdminApiTests.cs, Stage1GateTests.cs
frontend/
  package.json, vite.config.ts, tsconfig*.json, index.html, playwright.config.ts
  public/brand/ bpl-mark.png, bpl-mark-white.png, bpl-logo.png, bpl-logo-white.png
  src/
    main.tsx, App.tsx, routes.tsx
    styles/ tokens.css, base.css
    i18n/ index.ts, en.json, th.json, format.ts
    api/ client.ts, types.ts, hooks.ts
    components/ AppShell.tsx, Sidebar.tsx, BottomTabs.tsx, LanguageToggle.tsx, StatusChip.tsx,
                TypeChip.tsx, EmptyState.tsx, DevUserSwitcher.tsx
    pages/ MyActionsPage.tsx, MyRequestsPage.tsx, RegisterPage.tsx, RegisterDocumentPage.tsx,
           DocumentDetailPage.tsx, AccessPanel.tsx, AdminPage.tsx, NotFoundPage.tsx
    test/ setup.ts
  e2e/ stage1.spec.ts
scripts/ dev-db.sh, dev-up.sh, backup.sh, restore-verify.sh
docs/ DECISIONS.md, THREAT-MODEL.md, PERMISSION-MATRIX.md, operations/BACKUP-RESTORE.md
README.md
```

---

## STAGE 0 — Foundations

### Task 1: Repository scaffold and decision log

**Files:**
- Create: `.gitignore`, `.editorconfig`, `backend/global.json`, `backend/Directory.Build.props`, `backend/Directory.Packages.props`, `backend/BplDocs.slnx`, the five project files, `docs/DECISIONS.md`
- Modify: `README.md`

- [ ] **Step 1: Create `.gitignore`**

```gitignore
# .NET
bin/
obj/
*.user
TestResults/
# Node
node_modules/
dist/
coverage/
playwright-report/
test-results/
# Local data (never commit)
.data/
*.dump
.env
.env.*
!.env.example
```

- [ ] **Step 2: Create `.editorconfig`**

```ini
root = true
[*]
charset = utf-8
end_of_line = lf
insert_final_newline = true
indent_style = space
indent_size = 4
[*.{json,ts,tsx,css,md,yml,yaml,html}]
indent_size = 2
```

- [ ] **Step 3: Create `backend/global.json`**

```json
{ "sdk": { "version": "10.0.114", "rollForward": "latestFeature" } }
```

- [ ] **Step 4: Create `backend/Directory.Build.props`**

```xml
<Project>
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
  </PropertyGroup>
</Project>
```

- [ ] **Step 5: Create `backend/Directory.Packages.props`**

```xml
<Project>
  <ItemGroup>
    <PackageVersion Include="Npgsql.EntityFrameworkCore.PostgreSQL" Version="10.0.3" />
    <PackageVersion Include="Microsoft.EntityFrameworkCore.Design" Version="10.0.14" />
    <PackageVersion Include="Microsoft.AspNetCore.Authentication.OpenIdConnect" Version="10.0.14" />
    <PackageVersion Include="Microsoft.AspNetCore.Mvc.Testing" Version="10.0.14" />
    <PackageVersion Include="PdfPig" Version="0.1.16" />
    <PackageVersion Include="xunit.v3" Version="4.0.2" />
    <PackageVersion Include="xunit.runner.visualstudio" Version="4.0.1" />
    <PackageVersion Include="Microsoft.NET.Test.Sdk" Version="18.11.0" />
    <PackageVersion Include="Shouldly" Version="4.3.0" />
  </ItemGroup>
</Project>
```

- [ ] **Step 6: Create projects and solution**

```bash
cd backend
dotnet new classlib -o src/BplDocs.Domain --no-restore && rm src/BplDocs.Domain/Class1.cs
dotnet new classlib -o src/BplDocs.Infrastructure --no-restore && rm src/BplDocs.Infrastructure/Class1.cs
dotnet new web -o src/BplDocs.Api --no-restore
dotnet new xunit3 -o tests/BplDocs.Domain.Tests --no-restore 2>/dev/null || dotnet new classlib -o tests/BplDocs.Domain.Tests --no-restore
dotnet new classlib -o tests/BplDocs.Integration.Tests --no-restore
dotnet new sln --format slnx -n BplDocs
dotnet sln add src/*/*.csproj tests/*/*.csproj
```

Then replace each csproj so it carries no `Version=` attributes (central management) and no duplicate `TargetFramework`:

`src/BplDocs.Domain/BplDocs.Domain.csproj`
```xml
<Project Sdk="Microsoft.NET.Sdk" />
```

`src/BplDocs.Infrastructure/BplDocs.Infrastructure.csproj`
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <ProjectReference Include="..\BplDocs.Domain\BplDocs.Domain.csproj" />
    <PackageReference Include="Npgsql.EntityFrameworkCore.PostgreSQL" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Design" PrivateAssets="all" />
    <PackageReference Include="PdfPig" />
  </ItemGroup>
</Project>
```

`src/BplDocs.Api/BplDocs.Api.csproj`
```xml
<Project Sdk="Microsoft.NET.Sdk.Web">
  <ItemGroup>
    <ProjectReference Include="..\BplDocs.Infrastructure\BplDocs.Infrastructure.csproj" />
    <PackageReference Include="Microsoft.AspNetCore.Authentication.OpenIdConnect" />
    <PackageReference Include="Microsoft.EntityFrameworkCore.Design" PrivateAssets="all" />
  </ItemGroup>
  <ItemGroup>
    <InternalsVisibleTo Include="BplDocs.Integration.Tests" />
  </ItemGroup>
</Project>
```

`tests/BplDocs.Domain.Tests/BplDocs.Domain.Tests.csproj` and `tests/BplDocs.Integration.Tests/BplDocs.Integration.Tests.csproj` (integration adds the Api + Infrastructure references and `Microsoft.AspNetCore.Mvc.Testing`):
```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <IsPackable>false</IsPackable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="xunit.v3" />
    <PackageReference Include="xunit.runner.visualstudio" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" />
    <PackageReference Include="Shouldly" />
    <ProjectReference Include="..\..\src\BplDocs.Domain\BplDocs.Domain.csproj" />
  </ItemGroup>
</Project>
```
Delete any template test files (`UnitTest1.cs`, `Class1.cs`).

Replace `src/BplDocs.Api/Program.cs` with a placeholder that builds:
```csharp
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
app.Run();

public partial class Program;
```

- [ ] **Step 7: Verify build and empty test run**

Run: `cd backend && dotnet build -nologo && dotnet test -nologo`
Expected: `Build succeeded. 0 Warning(s) 0 Error(s)`; test run reports zero tests or "No test is available" without failure. If `dotnet test` exits non-zero only because there are no tests, add one trivial passing test `public class Smoke { [Fact] public void Runs() => true.ShouldBeTrue(); }` in each test project and delete it in Task 3/5.

- [ ] **Step 8: Create `docs/DECISIONS.md`**

```markdown
# Decision log

Format: ID · date · decision · why · status (Confirmed = product owner; Default = conservative choice made during implementation, needs confirmation) · reversible how.

| ID | Date | Decision | Why | Status |
|---|---|---|---|---|
| D-001 | 2026-11-03 | Stack: React/TS + ASP.NET Core (.NET 10 LTS) + PostgreSQL 16 | Handoff proposal; confirmed by product owner | Confirmed |
| D-002 | 2026-11-03 | Stored signatures allowed (Stage 3) | Product owner | Confirmed |
| D-003 | 2026-11-03 | Creators request exclusions; department admins apply | Product owner | Confirmed |
| D-004 | 2026-11-03 | Remote off-site access out of scope until IT decides; app never trusts network location | Product owner + handoff §5 | Confirmed (open with IT) |
| D-005 | 2026-11-03 | Shouldly instead of FluentAssertions (v8 is commercially licensed) | Licence risk | Default |
```

- [ ] **Step 9: Update `README.md`**

```markdown
# BPL eSign — internal document register and signing

Status: Stage 0–1 in development. Local only; not production-ready.

- Requirements: `docs/design/DOCUMENT-MANAGEMENT-DESIGN.md`
- UI spec: `docs/superpowers/specs/2026-11-03-document-management-ui-design.md`
- Plan: `docs/superpowers/plans/2026-11-03-stage-0-1-register.md`
- Decisions: `docs/DECISIONS.md`

Setup and test commands are documented in "Local development" below (filled in by Task 23).
```

- [ ] **Step 10: Commit**

```bash
git add -A && git commit -m "chore: scaffold backend solution and decision log"
```

---

### Task 2: Local database scripts and integration-test database fixture

**Files:**
- Create: `scripts/dev-db.sh`, `backend/tests/BplDocs.Integration.Tests/Infrastructure/PostgresDatabase.cs`
- Modify: `backend/tests/BplDocs.Integration.Tests/BplDocs.Integration.Tests.csproj`

- [ ] **Step 1: Create `scripts/dev-db.sh`** (development-only credentials)

```bash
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
```

`chmod +x scripts/dev-db.sh && scripts/dev-db.sh` — Expected: last line `dev database ready: …`. (Installing `pg_trgm` in `template1` lets test databases created by the non-superuser role have it.)

- [ ] **Step 2: Integration csproj references**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <IsPackable>false</IsPackable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="xunit.v3" />
    <PackageReference Include="xunit.runner.visualstudio" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" />
    <PackageReference Include="Shouldly" />
    <PackageReference Include="Microsoft.AspNetCore.Mvc.Testing" />
    <ProjectReference Include="..\..\src\BplDocs.Api\BplDocs.Api.csproj" />
    <ProjectReference Include="..\..\src\BplDocs.Infrastructure\BplDocs.Infrastructure.csproj" />
  </ItemGroup>
</Project>
```

- [ ] **Step 3: Create `PostgresDatabase.cs`** — one throwaway database per test class; migrations applied in Task 6 (until then it just creates/drops).

```csharp
using Npgsql;

namespace BplDocs.Integration.Tests.Infrastructure;

public sealed class PostgresDatabase : IAsyncLifetime
{
    private static readonly string AdminConnection =
        Environment.GetEnvironmentVariable("BPLDOCS_TEST_PG")
        ?? "Host=localhost;Database=postgres;Username=bpldocs;Password=bpldocs-dev-only";

    private readonly string _name = "bpldocs_test_" + Guid.NewGuid().ToString("N")[..12];
    public string ConnectionString { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        await using var conn = new NpgsqlConnection(AdminConnection);
        await conn.OpenAsync();
        await using (var cmd = new NpgsqlCommand($"CREATE DATABASE \"{_name}\"", conn))
            await cmd.ExecuteNonQueryAsync();
        ConnectionString = new NpgsqlConnectionStringBuilder(AdminConnection) { Database = _name }.ConnectionString;
        await OnCreatedAsync();
    }

    // Replaced in Task 6 to run EF migrations.
    private Task OnCreatedAsync() => Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(AdminConnection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)", conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
```

- [ ] **Step 4: Fixture smoke test** `Infrastructure/PostgresDatabaseTests.cs`

```csharp
using Npgsql;
using Shouldly;

namespace BplDocs.Integration.Tests.Infrastructure;

public class PostgresDatabaseTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Creates_a_reachable_database_with_pg_trgm()
    {
        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync(TestContext.Current.CancellationToken);
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM pg_extension WHERE extname='pg_trgm'", conn);
        ((long)(await cmd.ExecuteScalarAsync(TestContext.Current.CancellationToken))!).ShouldBe(1);
    }
}
```

- [ ] **Step 5: Run** `dotnet test tests/BplDocs.Integration.Tests -nologo` — Expected: 1 passed.

- [ ] **Step 6: Commit** `git add -A && git commit -m "test: add local Postgres scripts and per-class test database fixture"`

---

### Task 3: Domain — organization and actor model

Roles carry **capabilities**; display names are data (handoff §2: no hardcoded titles).

**Files:**
- Create: `backend/src/BplDocs.Domain/Organization/{Capability,User,Department,Role,Membership,Group}.cs`, `backend/src/BplDocs.Domain/Access/Actor.cs`
- Test: `backend/tests/BplDocs.Domain.Tests/ActorTests.cs`

- [ ] **Step 1: Write failing test** `ActorTests.cs`

```csharp
using BplDocs.Domain.Access;
using BplDocs.Domain.Organization;
using Shouldly;

namespace BplDocs.Domain.Tests;

public class ActorTests
{
    [Fact]
    public void Department_scoped_admin_capability_becomes_admin_department_ids()
    {
        var finance = Guid.NewGuid();
        var adminRole = new Role { Id = Guid.NewGuid(), Key = "dept-admin", NameEn = "Department admin", NameTh = "ผู้ดูแลฝ่าย",
            Capabilities = [Capability.AdministerDepartment] };
        var user = new User { Id = Guid.NewGuid(), DisplayName = "Nok T.", IsActive = true };
        var actor = Actor.From(user, [new Membership { UserId = user.Id, RoleId = adminRole.Id, DepartmentId = finance }],
            [adminRole], groupIds: []);

        actor.AdminDepartmentIds.ShouldBe([finance]);
        actor.MemberDepartmentIds.ShouldBe([finance]);
        actor.Has(Capability.AdministerDepartment).ShouldBeFalse(); // scoped, not global
    }

    [Fact]
    public void Org_wide_role_grants_global_capability()
    {
        var mdRole = new Role { Id = Guid.NewGuid(), Key = "md", NameEn = "MD", NameTh = "กรรมการผู้จัดการ",
            Capabilities = [Capability.ViewAllNoExclusions] };
        var user = new User { Id = Guid.NewGuid(), DisplayName = "MD", IsActive = true };
        var actor = Actor.From(user, [new Membership { UserId = user.Id, RoleId = mdRole.Id, DepartmentId = null }], [mdRole], []);
        actor.Has(Capability.ViewAllNoExclusions).ShouldBeTrue();
        actor.RoleIds.ShouldContain(mdRole.Id);
    }
}
```

- [ ] **Step 2: Run** `dotnet test tests/BplDocs.Domain.Tests -nologo` — Expected: compile failure (types missing).

- [ ] **Step 3: Implement**

`Organization/Capability.cs`
```csharp
namespace BplDocs.Domain.Organization;

/// Business capabilities. Roles are configurable data that hold these; code never checks role names.
public enum Capability
{
    ViewAllNoExclusions = 1,     // MD: sees every document, exclusions do not apply
    ViewAllUnlessExcluded = 2,   // VP: sees every document unless excluded
    AdministerDepartment = 3,    // scoped to Membership.DepartmentId
    RecordsAdministration = 4,   // cross-department exceptions, document types, templates
    AssignRestrictedRoles = 5,   // may assign roles marked IsRestricted (e.g. MD)
    SystemAdministration = 6,    // accounts/infrastructure; grants NO document visibility
}
```

`Organization/User.cs`
```csharp
namespace BplDocs.Domain.Organization;

public sealed class User
{
    public Guid Id { get; init; }
    public string Issuer { get; set; } = "";   // OIDC issuer (or "dev")
    public string Subject { get; set; } = "";  // OIDC subject; identity = (Issuer, Subject), never email
    public string DisplayName { get; set; } = "";
    public string? Email { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}
```

`Organization/Department.cs`
```csharp
namespace BplDocs.Domain.Organization;

public sealed class Department
{
    public Guid Id { get; init; }
    public string Code { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NameTh { get; set; } = "";
}
```

`Organization/Role.cs`
```csharp
namespace BplDocs.Domain.Organization;

public sealed class Role
{
    public Guid Id { get; init; }
    public string Key { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NameTh { get; set; } = "";
    public List<Capability> Capabilities { get; set; } = [];
    public bool IsRestricted { get; set; }   // assignment needs Capability.AssignRestrictedRoles
    public bool IsEnabled { get; set; } = true;
}
```

`Organization/Membership.cs`
```csharp
namespace BplDocs.Domain.Organization;

public sealed class Membership
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public Guid RoleId { get; init; }
    public Guid? DepartmentId { get; init; }   // null = organisation-wide
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public Guid? CreatedBy { get; init; }
}
```

`Organization/Group.cs`
```csharp
namespace BplDocs.Domain.Organization;

public sealed class Group
{
    public Guid Id { get; init; }
    public string Name { get; set; } = "";
}

public sealed class GroupMember
{
    public Guid GroupId { get; init; }
    public Guid UserId { get; init; }
}
```

`Access/Actor.cs`
```csharp
using BplDocs.Domain.Organization;

namespace BplDocs.Domain.Access;

/// The authenticated person as seen by authorization. Built fresh per request from the database.
public sealed record Actor(
    Guid UserId,
    bool IsActive,
    IReadOnlySet<Capability> Capabilities,
    IReadOnlySet<Guid> AdminDepartmentIds,
    IReadOnlySet<Guid> MemberDepartmentIds,
    IReadOnlySet<Guid> RoleIds,
    IReadOnlySet<Guid> GroupIds)
{
    public bool Has(Capability c) => Capabilities.Contains(c);

    public static Actor From(User user, IEnumerable<Membership> memberships, IEnumerable<Role> roles, IEnumerable<Guid> groupIds)
    {
        var roleById = roles.Where(r => r.IsEnabled).ToDictionary(r => r.Id);
        var global = new HashSet<Capability>();
        var adminDepts = new HashSet<Guid>();
        var memberDepts = new HashSet<Guid>();
        var roleIds = new HashSet<Guid>();
        foreach (var m in memberships.Where(m => m.UserId == user.Id))
        {
            if (!roleById.TryGetValue(m.RoleId, out var role)) continue;
            roleIds.Add(role.Id);
            if (m.DepartmentId is { } dept)
            {
                memberDepts.Add(dept);
                if (role.Capabilities.Contains(Capability.AdministerDepartment)) adminDepts.Add(dept);
                foreach (var c in role.Capabilities.Where(c => c != Capability.AdministerDepartment)) global.Add(c);
            }
            else
            {
                foreach (var c in role.Capabilities.Where(c => c != Capability.AdministerDepartment)) global.Add(c);
            }
        }
        return new Actor(user.Id, user.IsActive, global, adminDepts, memberDepts, roleIds, groupIds.ToHashSet());
    }
}
```

- [ ] **Step 4: Run** domain tests — Expected: 2 passed.
- [ ] **Step 5: Commit** `git commit -am "feat(domain): organization model and actor capabilities"` (use `git add -A` first).

---

### Task 4: Domain — documents, versions, files, access entries

**Files:**
- Create: `Documents/{Enums,Document,DocumentType,DocumentVersion,FileArtifact,DocumentReference,ExclusionRequest,SavedView}.cs`, `Access/{AccessEntry,DocumentAccessFacts}.cs`, `Audit/{AuditEvent,OutboxMessage}.cs`
- Test: `tests/BplDocs.Domain.Tests/DocumentReferenceTests.cs`

- [ ] **Step 1: Failing test** `DocumentReferenceTests.cs`

```csharp
using BplDocs.Domain.Documents;
using Shouldly;

namespace BplDocs.Domain.Tests;

public class DocumentReferenceTests
{
    [Theory]
    [InlineData(2026, 123, "DOC-2026-000123")]
    [InlineData(2027, 1, "DOC-2027-000001")]
    [InlineData(2026, 1234567, "DOC-2026-1234567")]
    public void Formats_reference(int year, long n, string expected) =>
        DocumentReference.Format(year, n).ShouldBe(expected);

    [Fact]
    public void Rejects_non_positive_sequence() =>
        Should.Throw<ArgumentOutOfRangeException>(() => DocumentReference.Format(2026, 0));
}
```

- [ ] **Step 2: Run** — Expected: compile failure.

- [ ] **Step 3: Implement**

`Documents/Enums.cs`
```csharp
namespace BplDocs.Domain.Documents;

public enum DocumentStatus { Draft = 0, Registered = 1, Cancelled = 9 }          // Stage 2/3 add workflow states
public enum Classification { GeneralInternal = 0, DepartmentRestricted = 1, Confidential = 2, HighlyRestricted = 3 }
public enum SignatureMethod { None = 0, Electronic = 1, Physical = 2, AlreadySigned = 3 }
public enum Provenance { Registered = 0, Imported = 1 }
public enum FileRole { BasePdf = 0, Attachment = 1 }
public enum FileStatus { Pending = 0, Quarantined = 1, Ready = 2, Rejected = 3 }
public enum ExclusionRequestStatus { Pending = 0, Applied = 1, Declined = 2 }
```

`Documents/DocumentReference.cs`
```csharp
namespace BplDocs.Domain.Documents;

public static class DocumentReference
{
    public static string Format(int year, long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sequence);
        return $"DOC-{year:D4}-{sequence:D6}";
    }
}
```

`Documents/DocumentType.cs`
```csharp
namespace BplDocs.Domain.Documents;

public sealed class DocumentType
{
    public Guid Id { get; init; }
    public string Key { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NameTh { get; set; } = "";
    public bool ElectronicSigningEligible { get; set; }      // used from Stage 3; default false
    public bool StoredSignatureAllowed { get; set; } = true; // D-002
    public Classification DefaultClassification { get; set; } = Classification.DepartmentRestricted;
}
```

`Documents/Document.cs`
```csharp
namespace BplDocs.Domain.Documents;

public sealed class Document
{
    public Guid Id { get; init; }
    public string Reference { get; init; } = "";
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public Guid DepartmentId { get; set; }
    public Guid TypeId { get; set; }
    public DateOnly? DocumentDate { get; set; }   // null = unknown (never invent)
    public DateOnly? DueDate { get; set; }
    public Classification Classification { get; set; }
    public SignatureMethod SignatureMethod { get; set; }
    public DocumentStatus Status { get; set; }
    public Provenance Provenance { get; set; }
    public List<string> Tags { get; set; } = [];
    public Guid CreatorId { get; init; }
    public Guid OwnerId { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }             // mapped to xmin (optimistic concurrency)
    public List<DocumentVersion> Versions { get; init; } = [];
    public List<AccessEntry> AccessEntries { get; init; } = [];
}
```

`Documents/DocumentVersion.cs`
```csharp
namespace BplDocs.Domain.Documents;

/// Immutable once created. New content = new version (handoff I2, I4).
public sealed class DocumentVersion
{
    public Guid Id { get; init; }
    public Guid DocumentId { get; init; }
    public int Number { get; init; }
    public string? ManifestSha256 { get; set; }   // set once when all files are Ready
    public Guid CreatedBy { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public List<FileArtifact> Files { get; init; } = [];
}
```

`Documents/FileArtifact.cs`
```csharp
namespace BplDocs.Domain.Documents;

public sealed class FileArtifact
{
    public Guid Id { get; init; }
    public Guid VersionId { get; init; }
    public FileRole Role { get; init; }
    public string StorageKey { get; set; } = "";       // opaque, server-generated
    public string OriginalFilename { get; init; } = "";
    public string MediaType { get; init; } = "application/pdf";
    public long SizeBytes { get; set; }
    public string? Sha256 { get; set; }
    public FileStatus Status { get; set; }
    public string? RejectionReason { get; set; }
    public int? PageCount { get; set; }
    public bool HasExtractableText { get; set; }
    public DateTimeOffset ReceivedAt { get; init; } = DateTimeOffset.UtcNow;
    public Guid UploadedBy { get; init; }
}
```

`Access/AccessEntry.cs`
```csharp
namespace BplDocs.Domain.Access;

public enum PrincipalKind { User = 0, Role = 1, Group = 2 }
public enum AccessEffect { Grant = 0, Exclude = 1 }

/// Never deleted: revocation sets RevokedAt so history is preserved (handoff I6).
public sealed class AccessEntry
{
    public Guid Id { get; init; }
    public Guid DocumentId { get; init; }
    public PrincipalKind PrincipalKind { get; init; }
    public Guid PrincipalId { get; init; }
    public AccessEffect Effect { get; init; }
    public string? Reason { get; init; }
    public Guid CreatedBy { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public Guid? RevokedBy { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public bool IsActive => RevokedAt is null;
}
```

`Access/DocumentAccessFacts.cs`
```csharp
namespace BplDocs.Domain.Access;

public sealed record AccessEntryFact(PrincipalKind Kind, Guid PrincipalId, AccessEffect Effect);

public sealed record DocumentAccessFacts(
    Guid DepartmentId,
    Guid CreatorId,
    IReadOnlyCollection<AccessEntryFact> ActiveEntries,
    IReadOnlySet<Guid> SignatoryUserIds);   // empty until Stage 3
```

`Documents/ExclusionRequest.cs`
```csharp
namespace BplDocs.Domain.Documents;

public sealed class ExclusionRequest
{
    public Guid Id { get; init; }
    public Guid DocumentId { get; init; }
    public Guid TargetUserId { get; init; }
    public string Reason { get; init; } = "";
    public Guid RequestedBy { get; init; }
    public DateTimeOffset RequestedAt { get; init; } = DateTimeOffset.UtcNow;
    public ExclusionRequestStatus Status { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
}
```

`Documents/SavedView.cs`
```csharp
namespace BplDocs.Domain.Documents;

public sealed class SavedView
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public string Name { get; set; } = "";
    public string QueryJson { get; set; } = "{}";   // serialized register filter
}
```

`Audit/AuditEvent.cs`
```csharp
namespace BplDocs.Domain.Audit;

public sealed class AuditEvent
{
    public long Id { get; init; }
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public Guid? ActorUserId { get; init; }
    public string ActorKind { get; init; } = "user";      // user | system
    public string EventType { get; init; } = "";          // e.g. document.registered
    public Guid? DocumentId { get; init; }
    public Guid? VersionId { get; init; }
    public string CorrelationId { get; init; } = "";
    public string SummaryJson { get; init; } = "{}";      // permitted change summary only; no file content
}
```

`Audit/OutboxMessage.cs`
```csharp
namespace BplDocs.Domain.Audit;

public sealed class OutboxMessage
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public string Type { get; init; } = "";        // DocumentRegistered, ...
    public int SchemaVersion { get; init; } = 1;
    public string PayloadJson { get; init; } = "{}"; // ids only, no titles (handoff §9)
    public DateTimeOffset? ProcessedAt { get; set; }
    public int Attempts { get; set; }
}
```

- [ ] **Step 4: Run** domain tests — Expected: all pass.
- [ ] **Step 5: Commit** `git add -A && git commit -m "feat(domain): document, version, file, access entry and audit models"`

---

### Task 5: Domain — central authorization policy (invariant I1)

Evaluation order is exactly handoff §2 "Proposed access evaluation order".

**Files:**
- Create: `backend/src/BplDocs.Domain/Access/DocumentAccessPolicy.cs`
- Test: `backend/tests/BplDocs.Domain.Tests/AccessPolicyMatrixTests.cs`, `ActionPolicyTests.cs`, `TestActors.cs`

- [ ] **Step 1: Test helpers** `tests/BplDocs.Domain.Tests/TestActors.cs`

```csharp
using BplDocs.Domain.Access;
using BplDocs.Domain.Organization;

namespace BplDocs.Domain.Tests;

public static class TestActors
{
    public static readonly Guid Finance = Guid.Parse("00000000-0000-0000-0000-00000000f001");
    public static readonly Guid Legal = Guid.Parse("00000000-0000-0000-0000-00000000f002");
    public static readonly Guid AuditGroup = Guid.Parse("00000000-0000-0000-0000-00000000a001");
    public static readonly Guid VpRole = Guid.Parse("00000000-0000-0000-0000-00000000b002");

    public static Actor Make(Guid? id = null, bool active = true, Capability[]? caps = null,
        Guid[]? adminOf = null, Guid[]? memberOf = null, Guid[]? roles = null, Guid[]? groups = null) =>
        new(id ?? Guid.NewGuid(), active, (caps ?? []).ToHashSet(), (adminOf ?? []).ToHashSet(),
            (memberOf ?? adminOf ?? []).ToHashSet(), (roles ?? []).ToHashSet(), (groups ?? []).ToHashSet());

    public static Actor Md(Guid? id = null, bool active = true) => Make(id, active, [Capability.ViewAllNoExclusions]);
    public static Actor Vp(Guid? id = null) => Make(id, caps: [Capability.ViewAllUnlessExcluded], roles: [VpRole]);
    public static Actor FinanceAdmin(Guid? id = null) => Make(id, adminOf: [Finance]);
    public static Actor Employee(Guid? id = null, Guid[]? groups = null) => Make(id, memberOf: [Finance], groups: groups);
    public static Actor TechAdmin() => Make(caps: [Capability.SystemAdministration]);
    public static Actor RecordsAdmin() => Make(caps: [Capability.RecordsAdministration]);

    public static DocumentAccessFacts Doc(Guid creator, Guid? dept = null, AccessEntryFact[]? entries = null, Guid[]? signatories = null) =>
        new(dept ?? Finance, creator, entries ?? [], (signatories ?? []).ToHashSet());

    public static AccessEntryFact ExcludeUser(Guid u) => new(PrincipalKind.User, u, AccessEffect.Exclude);
    public static AccessEntryFact GrantUser(Guid u) => new(PrincipalKind.User, u, AccessEffect.Grant);
    public static AccessEntryFact ExcludeGroup(Guid g) => new(PrincipalKind.Group, g, AccessEffect.Exclude);
    public static AccessEntryFact GrantGroup(Guid g) => new(PrincipalKind.Group, g, AccessEffect.Grant);
    public static AccessEntryFact ExcludeRole(Guid r) => new(PrincipalKind.Role, r, AccessEffect.Exclude);
}
```

- [ ] **Step 2: Failing matrix test** `AccessPolicyMatrixTests.cs`

```csharp
using BplDocs.Domain.Access;
using Shouldly;
using static BplDocs.Domain.Tests.TestActors;

namespace BplDocs.Domain.Tests;

public class AccessPolicyMatrixTests
{
    private static readonly Guid CreatorId = Guid.NewGuid();

    [Fact] public void Md_sees_everything_even_when_excluded()
    {
        var md = Md();
        DocumentAccessPolicy.CanView(md, Doc(CreatorId, Legal, [ExcludeUser(md.UserId)])).ShouldBeTrue();
    }
    [Fact] public void Disabled_md_sees_nothing() =>
        DocumentAccessPolicy.CanView(Md(active: false), Doc(CreatorId)).ShouldBeFalse();
    [Fact] public void Vp_sees_by_default() =>
        DocumentAccessPolicy.CanView(Vp(), Doc(CreatorId, Legal)).ShouldBeTrue();
    [Fact] public void Excluded_vp_is_denied()
    {
        var vp = Vp();
        DocumentAccessPolicy.CanView(vp, Doc(CreatorId, Legal, [ExcludeUser(vp.UserId)])).ShouldBeFalse();
    }
    [Fact] public void Vp_excluded_by_role_is_denied() =>
        DocumentAccessPolicy.CanView(Vp(), Doc(CreatorId, Legal, [ExcludeRole(VpRole)])).ShouldBeFalse();
    [Fact] public void Department_admin_sees_own_department_only()
    {
        DocumentAccessPolicy.CanView(FinanceAdmin(), Doc(CreatorId, Finance)).ShouldBeTrue();
        DocumentAccessPolicy.CanView(FinanceAdmin(), Doc(CreatorId, Legal)).ShouldBeFalse();
    }
    [Fact] public void Creator_sees_own_document() =>
        DocumentAccessPolicy.CanView(Employee(CreatorId), Doc(CreatorId)).ShouldBeTrue();
    [Fact] public void Excluded_creator_is_denied() =>
        DocumentAccessPolicy.CanView(Employee(CreatorId), Doc(CreatorId, entries: [ExcludeUser(CreatorId)])).ShouldBeFalse();
    [Fact] public void Unrelated_employee_is_denied() =>
        DocumentAccessPolicy.CanView(Employee(), Doc(CreatorId)).ShouldBeFalse();
    [Fact] public void Department_membership_alone_grants_nothing() =>
        DocumentAccessPolicy.CanView(Employee(), Doc(CreatorId, Finance)).ShouldBeFalse();
    [Fact] public void Signatory_sees_assigned_document()
    {
        var s = Employee();
        DocumentAccessPolicy.CanView(s, Doc(CreatorId, signatories: [s.UserId])).ShouldBeTrue();
    }
    [Fact] public void Explicit_user_grant_allows()
    {
        var e = Employee();
        DocumentAccessPolicy.CanView(e, Doc(CreatorId, entries: [GrantUser(e.UserId)])).ShouldBeTrue();
    }
    [Fact] public void Group_grant_allows_member() =>
        DocumentAccessPolicy.CanView(Employee(groups: [AuditGroup]), Doc(CreatorId, entries: [GrantGroup(AuditGroup)])).ShouldBeTrue();
    [Fact] public void Individual_exclusion_overrides_group_grant()
    {
        var e = Employee(groups: [AuditGroup]);
        DocumentAccessPolicy.CanView(e, Doc(CreatorId, entries: [GrantGroup(AuditGroup), ExcludeUser(e.UserId)])).ShouldBeFalse();
    }
    [Fact] public void Group_exclusion_overrides_individual_grant()
    {
        var e = Employee(groups: [AuditGroup]);
        DocumentAccessPolicy.CanView(e, Doc(CreatorId, entries: [GrantUser(e.UserId), ExcludeGroup(AuditGroup)])).ShouldBeFalse();
    }
    [Fact] public void Technical_admin_has_no_business_visibility() =>
        DocumentAccessPolicy.CanView(TechAdmin(), Doc(CreatorId)).ShouldBeFalse();
    [Fact] public void Records_admin_has_no_automatic_visibility() =>
        DocumentAccessPolicy.CanView(RecordsAdmin(), Doc(CreatorId)).ShouldBeFalse();
    [Fact] public void Disabled_creator_is_denied() =>
        DocumentAccessPolicy.CanView(Make(CreatorId, active: false, memberOf: [Finance]), Doc(CreatorId)).ShouldBeFalse();
}
```

`ActionPolicyTests.cs`
```csharp
using BplDocs.Domain.Access;
using Shouldly;
using static BplDocs.Domain.Tests.TestActors;

namespace BplDocs.Domain.Tests;

public class ActionPolicyTests
{
    private static readonly Guid CreatorId = Guid.NewGuid();

    [Fact] public void Dept_admin_manages_access_in_own_department() =>
        DocumentAccessPolicy.CanManageAccess(FinanceAdmin(), Doc(CreatorId, Finance)).ShouldBeTrue();
    [Fact] public void Vp_can_view_but_not_manage_access() =>
        DocumentAccessPolicy.CanManageAccess(Vp(), Doc(CreatorId, Finance)).ShouldBeFalse();
    [Fact] public void Md_can_view_but_not_manage_access_without_capability() =>
        DocumentAccessPolicy.CanManageAccess(Md(), Doc(CreatorId)).ShouldBeFalse();
    [Fact] public void Records_admin_manages_access_across_departments() =>
        DocumentAccessPolicy.CanManageAccess(RecordsAdmin(), Doc(CreatorId, Legal)).ShouldBeTrue();
    [Fact] public void Creator_can_request_exclusion_but_not_manage_access()
    {
        var c = Employee(CreatorId);
        DocumentAccessPolicy.CanRequestExclusion(c, Doc(CreatorId)).ShouldBeTrue();
        DocumentAccessPolicy.CanManageAccess(c, Doc(CreatorId)).ShouldBeFalse();
    }
    [Fact] public void Creator_and_dept_admin_can_add_version_vp_cannot()
    {
        DocumentAccessPolicy.CanAddVersion(Employee(CreatorId), Doc(CreatorId)).ShouldBeTrue();
        DocumentAccessPolicy.CanAddVersion(FinanceAdmin(), Doc(CreatorId)).ShouldBeTrue();
        DocumentAccessPolicy.CanAddVersion(Vp(), Doc(CreatorId)).ShouldBeFalse();
    }
    [Fact] public void Register_requires_membership_or_admin_of_department()
    {
        DocumentAccessPolicy.CanRegisterIn(Employee(), Finance).ShouldBeTrue();
        DocumentAccessPolicy.CanRegisterIn(Employee(), Legal).ShouldBeFalse();
        DocumentAccessPolicy.CanRegisterIn(RecordsAdmin(), Legal).ShouldBeTrue();
        DocumentAccessPolicy.CanRegisterIn(Make(active: false, memberOf: [Finance]), Finance).ShouldBeFalse();
    }
    [Fact] public void Only_dept_admin_or_records_admin_confirms_drafts()
    {
        DocumentAccessPolicy.CanConfirmRegistration(FinanceAdmin(), Doc(CreatorId, Finance)).ShouldBeTrue();
        DocumentAccessPolicy.CanConfirmRegistration(Employee(CreatorId), Doc(CreatorId, Finance)).ShouldBeFalse();
    }
    [Fact] public void Excluded_dept_admin_cannot_manage()
    {
        var a = FinanceAdmin();
        DocumentAccessPolicy.CanManageAccess(a, Doc(CreatorId, Finance, [ExcludeUser(a.UserId)])).ShouldBeFalse();
    }
}
```

- [ ] **Step 3: Run** — Expected: compile failure.

- [ ] **Step 4: Implement** `Access/DocumentAccessPolicy.cs`

```csharp
using BplDocs.Domain.Organization;

namespace BplDocs.Domain.Access;

/// Single source of truth for document authorization (handoff §2). The SQL translation in
/// Infrastructure.Persistence.DocumentVisibility MUST stay equivalent; parity tests enforce it.
public static class DocumentAccessPolicy
{
    public static bool CanView(Actor actor, DocumentAccessFacts doc)
    {
        if (!actor.IsActive) return false;                                     // 1
        if (actor.Has(Capability.ViewAllNoExclusions)) return true;            // 2 MD
        if (IsExcluded(actor, doc)) return false;                              // 3
        if (actor.Has(Capability.ViewAllUnlessExcluded)) return true;          // 4 VP
        if (actor.AdminDepartmentIds.Contains(doc.DepartmentId)) return true;  //   dept admin
        if (doc.CreatorId == actor.UserId) return true;                        //   creator
        if (doc.SignatoryUserIds.Contains(actor.UserId)) return true;          //   signatory
        if (doc.ActiveEntries.Any(e => e.Effect == AccessEffect.Grant && Matches(actor, e))) return true; // grant
        return false;                                                          // 5
    }

    public static bool CanManageAccess(Actor actor, DocumentAccessFacts doc) =>
        actor.IsActive && !IsExcluded(actor, doc) &&
        (actor.Has(Capability.RecordsAdministration) || actor.AdminDepartmentIds.Contains(doc.DepartmentId));

    public static bool CanConfirmRegistration(Actor actor, DocumentAccessFacts doc) => CanManageAccess(actor, doc);

    public static bool CanAddVersion(Actor actor, DocumentAccessFacts doc) =>
        CanView(actor, doc) && (doc.CreatorId == actor.UserId || actor.AdminDepartmentIds.Contains(doc.DepartmentId));

    public static bool CanRequestExclusion(Actor actor, DocumentAccessFacts doc) =>
        CanView(actor, doc) && doc.CreatorId == actor.UserId;

    public static bool CanRegisterIn(Actor actor, Guid departmentId) =>
        actor.IsActive && (actor.MemberDepartmentIds.Contains(departmentId)
                           || actor.AdminDepartmentIds.Contains(departmentId)
                           || actor.Has(Capability.RecordsAdministration));

    private static bool IsExcluded(Actor actor, DocumentAccessFacts doc) =>
        doc.ActiveEntries.Any(e => e.Effect == AccessEffect.Exclude && Matches(actor, e));

    private static bool Matches(Actor actor, AccessEntryFact e) => e.Kind switch
    {
        PrincipalKind.User => e.PrincipalId == actor.UserId,
        PrincipalKind.Group => actor.GroupIds.Contains(e.PrincipalId),
        PrincipalKind.Role => actor.RoleIds.Contains(e.PrincipalId),
        _ => false,
    };
}
```

- [ ] **Step 5: Run** `dotnet test tests/BplDocs.Domain.Tests -nologo` — Expected: all pass (≈30).
- [ ] **Step 6: Commit** `git add -A && git commit -m "feat(domain): central document authorization policy with matrix tests (I1)"`

---

### Task 6: Persistence — DbContext, mappings, initial migration, append-only audit

**Files:**
- Create: `Infrastructure/Persistence/BplDocsDbContext.cs`, `Persistence/DesignTimeFactory.cs`, `Persistence/Configurations/*.cs` (may be one file `ModelConfiguration.cs` if < 300 lines), migration `InitialSchema`, `Persistence/Migrations/…_AuditAppendOnly` (SQL)
- Modify: `tests/.../Infrastructure/PostgresDatabase.cs` (`OnCreatedAsync` runs migrations)
- Test: `tests/.../Persistence/AuditAppendOnlyTests.cs`

- [ ] **Step 1: Failing test** `Persistence/AuditAppendOnlyTests.cs`

```csharp
using BplDocs.Domain.Audit;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Shouldly;

namespace BplDocs.Integration.Tests.Persistence;

public class AuditAppendOnlyTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Audit_rows_cannot_be_updated_or_deleted()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        ctx.AuditEvents.Add(new AuditEvent { EventType = "test.event", CorrelationId = "c1" });
        await ctx.SaveChangesAsync(ct);

        var upd = await Should.ThrowAsync<PostgresException>(() =>
            ctx.Database.ExecuteSqlRawAsync("UPDATE audit_events SET event_type='x'", ct));
        upd.MessageText.ShouldContain("append-only");
        await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlRawAsync("DELETE FROM audit_events", ct));
        await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlRawAsync("TRUNCATE audit_events", ct));
    }
}
```

- [ ] **Step 2: Implement DbContext**

```csharp
using BplDocs.Domain.Access;
using BplDocs.Domain.Audit;
using BplDocs.Domain.Documents;
using BplDocs.Domain.Organization;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Infrastructure.Persistence;

public sealed class BplDocsDbContext(DbContextOptions<BplDocsDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();
    public DbSet<DocumentType> DocumentTypes => Set<DocumentType>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentVersion> DocumentVersions => Set<DocumentVersion>();
    public DbSet<FileArtifact> FileArtifacts => Set<FileArtifact>();
    public DbSet<DocumentPageText> DocumentPageTexts => Set<DocumentPageText>();
    public DbSet<AccessEntry> AccessEntries => Set<AccessEntry>();
    public DbSet<ExclusionRequest> ExclusionRequests => Set<ExclusionRequest>();
    public DbSet<SavedView> SavedViews => Set<SavedView>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    public static BplDocsDbContext Create(string connectionString) =>
        new(new DbContextOptionsBuilder<BplDocsDbContext>().UseNpgsql(connectionString).UseSnakeCaseNamingConvention().Options);

    protected override void OnModelCreating(ModelBuilder b) => ModelConfiguration.Apply(b);
}

public sealed class DocumentPageText
{
    public Guid FileId { get; init; }
    public int Page { get; init; }
    public string Text { get; init; } = "";
}

public sealed class IdempotencyRecord
{
    public Guid UserId { get; init; }
    public string Key { get; init; } = "";
    public string RequestHash { get; init; } = "";
    public Guid? ResultDocumentId { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}
```

`UseSnakeCaseNamingConvention` comes from package `EFCore.NamingConventions` — add `<PackageVersion Include="EFCore.NamingConventions" Version="<latest 10.x>" />` (look up with `curl -s https://api.nuget.org/v3-flatcontainer/efcore.namingconventions/index.json`) and reference it from Infrastructure. If no 10.x exists, instead configure table/column names explicitly with `ToTable("…")` and a loop setting `SetColumnName` to snake_case in `ModelConfiguration.Apply`, and record D-006 in `docs/DECISIONS.md`.

- [ ] **Step 3: Implement `ModelConfiguration.Apply`** with these required mappings (keys, uniqueness, conversions):

```csharp
using BplDocs.Domain.Access;
using BplDocs.Domain.Audit;
using BplDocs.Domain.Documents;
using BplDocs.Domain.Organization;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Infrastructure.Persistence;

internal static class ModelConfiguration
{
    public static void Apply(ModelBuilder b)
    {
        b.HasPostgresExtension("pg_trgm");

        b.Entity<User>(e => { e.HasKey(x => x.Id); e.HasIndex(x => new { x.Issuer, x.Subject }).IsUnique(); });
        b.Entity<Department>(e => { e.HasKey(x => x.Id); e.HasIndex(x => x.Code).IsUnique(); });
        b.Entity<Role>(e => { e.HasKey(x => x.Id); e.HasIndex(x => x.Key).IsUnique();
            e.Property(x => x.Capabilities).HasColumnType("integer[]"); });
        b.Entity<Membership>(e => { e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.RoleId, x.DepartmentId }).IsUnique().AreNullsDistinct(false); });
        b.Entity<Group>(e => e.HasKey(x => x.Id));
        b.Entity<GroupMember>(e => e.HasKey(x => new { x.GroupId, x.UserId }));
        b.Entity<DocumentType>(e => { e.HasKey(x => x.Id); e.HasIndex(x => x.Key).IsUnique(); });

        b.Entity<Document>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Reference).IsUnique();
            e.Property(x => x.Version).IsRowVersion();     // Npgsql maps uint IsRowVersion to xmin
            e.Property(x => x.Tags).HasColumnType("text[]");
            e.HasIndex(x => x.Title).HasMethod("gin").HasOperators("gin_trgm_ops");
            e.HasMany(x => x.Versions).WithOne().HasForeignKey(v => v.DocumentId);
            e.HasMany(x => x.AccessEntries).WithOne().HasForeignKey(a => a.DocumentId);
            e.HasIndex(x => x.DepartmentId);
        });
        b.Entity<DocumentVersion>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.DocumentId, x.Number }).IsUnique();
            e.HasMany(x => x.Files).WithOne().HasForeignKey(f => f.VersionId);
        });
        b.Entity<FileArtifact>(e => { e.HasKey(x => x.Id); e.HasIndex(x => x.StorageKey).IsUnique(); });
        b.Entity<DocumentPageText>(e =>
        {
            e.HasKey(x => new { x.FileId, x.Page });
            e.HasIndex(x => x.Text).HasMethod("gin").HasOperators("gin_trgm_ops");
        });
        b.Entity<AccessEntry>(e => { e.HasKey(x => x.Id); e.Ignore(x => x.IsActive);
            e.HasIndex(x => new { x.DocumentId, x.PrincipalKind, x.PrincipalId }); });
        b.Entity<ExclusionRequest>(e => e.HasKey(x => x.Id));
        b.Entity<SavedView>(e => { e.HasKey(x => x.Id); e.Property(x => x.QueryJson).HasColumnType("jsonb"); });
        b.Entity<AuditEvent>(e => { e.HasKey(x => x.Id); e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.SummaryJson).HasColumnType("jsonb"); e.HasIndex(x => x.DocumentId); });
        b.Entity<OutboxMessage>(e => { e.HasKey(x => x.Id); e.Property(x => x.PayloadJson).HasColumnType("jsonb");
            e.HasIndex(x => x.ProcessedAt); });
        b.Entity<IdempotencyRecord>(e => e.HasKey(x => new { x.UserId, x.Key }));
        b.Entity<ReferenceCounter>(e => { e.HasKey(x => x.Year); });
    }
}

public sealed class ReferenceCounter { public int Year { get; init; } public long LastValue { get; set; } }
```
Add `public DbSet<ReferenceCounter> ReferenceCounters => Set<ReferenceCounter>();` to the context.

- [ ] **Step 4: Design-time factory** `Persistence/DesignTimeFactory.cs`

```csharp
using Microsoft.EntityFrameworkCore.Design;

namespace BplDocs.Infrastructure.Persistence;

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<BplDocsDbContext>
{
    public BplDocsDbContext CreateDbContext(string[] args) => BplDocsDbContext.Create(
        Environment.GetEnvironmentVariable("BPLDOCS_DB")
        ?? "Host=localhost;Database=bpldocs_dev;Username=bpldocs;Password=bpldocs-dev-only");
}
```

- [ ] **Step 5: Create migrations**

```bash
cd backend
dotnet tool install --tool-path .tools dotnet-ef --version 10.0.14
.tools/dotnet-ef migrations add InitialSchema -p src/BplDocs.Infrastructure -s src/BplDocs.Infrastructure -o Persistence/Migrations
.tools/dotnet-ef migrations add AuditAppendOnly -p src/BplDocs.Infrastructure -s src/BplDocs.Infrastructure -o Persistence/Migrations
```
Add `.tools/` to `.gitignore`. Edit the generated `AuditAppendOnly` migration `Up`/`Down`:

```csharp
protected override void Up(MigrationBuilder m)
{
    m.Sql("""
        CREATE FUNCTION audit_events_block_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN RAISE EXCEPTION 'audit_events is append-only'; END $$;
        CREATE TRIGGER audit_events_no_update_delete BEFORE UPDATE OR DELETE ON audit_events
          FOR EACH ROW EXECUTE FUNCTION audit_events_block_mutation();
        CREATE TRIGGER audit_events_no_truncate BEFORE TRUNCATE ON audit_events
          FOR EACH STATEMENT EXECUTE FUNCTION audit_events_block_mutation();
        """);
}
protected override void Down(MigrationBuilder m)
{
    m.Sql("""
        DROP TRIGGER IF EXISTS audit_events_no_truncate ON audit_events;
        DROP TRIGGER IF EXISTS audit_events_no_update_delete ON audit_events;
        DROP FUNCTION IF EXISTS audit_events_block_mutation();
        """);
}
```

- [ ] **Step 6: Fixture runs migrations** — replace `OnCreatedAsync` in `PostgresDatabase.cs`:

```csharp
private async Task OnCreatedAsync()
{
    await using var ctx = BplDocs.Infrastructure.Persistence.BplDocsDbContext.Create(ConnectionString);
    await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.MigrateAsync(ctx.Database);
}
```

- [ ] **Step 7: Run** `dotnet test tests/BplDocs.Integration.Tests -nologo` — Expected: all pass.
- [ ] **Step 8: Commit** `git add -A && git commit -m "feat(persistence): schema, migrations and append-only audit table"`

---

### Task 7: Persistence — concurrency-safe reference generator

**Files:** Create `Persistence/ReferenceGenerator.cs`; Test `Persistence/ReferenceGeneratorTests.cs`

- [ ] **Step 1: Failing test**

```csharp
using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;

namespace BplDocs.Integration.Tests.Persistence;

public class ReferenceGeneratorTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Parallel_calls_produce_unique_references()
    {
        var ct = TestContext.Current.CancellationToken;
        var refs = await Task.WhenAll(Enumerable.Range(0, 40).Select(async _ =>
        {
            await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
            return await ReferenceGenerator.NextAsync(ctx, 2026, ct);
        }));
        refs.Distinct().Count().ShouldBe(40);
        refs.ShouldAllBe(r => r.StartsWith("DOC-2026-"));
    }

    [Fact]
    public async Task Each_year_has_its_own_sequence()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        (await ReferenceGenerator.NextAsync(ctx, 2031, ct)).ShouldBe("DOC-2031-000001");
    }
}
```

- [ ] **Step 2: Run** — compile failure.
- [ ] **Step 3: Implement**

```csharp
using BplDocs.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Infrastructure.Persistence;

/// Unique under concurrency; gaps are allowed (a rolled-back registration consumes a number).
public static class ReferenceGenerator
{
    public static async Task<string> NextAsync(BplDocsDbContext ctx, int year, CancellationToken ct)
    {
        var next = await ctx.Database.SqlQuery<long>($"""
            INSERT INTO reference_counters (year, last_value) VALUES ({year}, 1)
            ON CONFLICT (year) DO UPDATE SET last_value = reference_counters.last_value + 1
            RETURNING last_value AS "Value"
            """).SingleAsync(ct);
        return DocumentReference.Format(year, next);
    }
}
```

- [ ] **Step 4: Run** — pass. **Step 5: Commit** `feat(persistence): concurrency-safe document reference generator`

---

### Task 8: Persistence — SQL visibility filter with parity tests (I1 across every list surface)

**Files:** Create `Persistence/DocumentVisibility.cs`, `Persistence/ActorLoader.cs`; Test `Persistence/VisibilityParityTests.cs`, `tests/.../Infrastructure/Seed.cs`

- [ ] **Step 1: Implement test seed helper** `Infrastructure/Seed.cs` — creates departments, roles (MD, VP, dept-admin, records-admin, tech-admin, employee), users, memberships and documents directly through `BplDocsDbContext`; returns ids. Keep all helpers in this one file:

```csharp
using BplDocs.Domain.Access;
using BplDocs.Domain.Documents;
using BplDocs.Domain.Organization;
using BplDocs.Infrastructure.Persistence;

namespace BplDocs.Integration.Tests.Infrastructure;

/// Each Seed instance uses a unique suffix for unique columns (role keys, department codes, type keys),
/// so several tests can seed the same class-fixture database without collisions.
public sealed class Seed
{
    private readonly BplDocsDbContext ctx;
    private readonly string _sfx = Guid.NewGuid().ToString("N")[..6];
    public Guid Finance { get; } = Guid.NewGuid();
    public Guid Legal { get; } = Guid.NewGuid();
    public Guid MemoType { get; } = Guid.NewGuid();
    public Role MdRole { get; }
    public Role VpRole { get; }
    public Role AdminRole { get; }
    public Role RecordsRole { get; }
    public Role TechRole { get; }
    public Role EmployeeRole { get; }

    public Seed(BplDocsDbContext context)
    {
        ctx = context;
        Role R(string key, string en, string th, Capability[] caps, bool restricted = false) =>
            new() { Id = Guid.NewGuid(), Key = $"{key}-{_sfx}", NameEn = en, NameTh = th, Capabilities = caps.ToList(), IsRestricted = restricted };
        MdRole = R("md", "MD", "กรรมการผู้จัดการ", [Capability.ViewAllNoExclusions], restricted: true);
        VpRole = R("vp", "VP", "รองกรรมการผู้จัดการ", [Capability.ViewAllUnlessExcluded]);
        AdminRole = R("dept-admin", "Department admin", "ผู้ดูแลฝ่าย", [Capability.AdministerDepartment]);
        RecordsRole = R("records-admin", "Records administrator", "ผู้ดูแลระบบเอกสาร", [Capability.RecordsAdministration, Capability.AssignRestrictedRoles]);
        TechRole = R("tech-admin", "Technical administrator", "ผู้ดูแลระบบเทคนิค", [Capability.SystemAdministration]);
        EmployeeRole = R("employee", "Employee", "พนักงาน", []);
    }

    public async Task BaseAsync(CancellationToken ct)
    {
        ctx.Departments.AddRange(new Department { Id = Finance, Code = "FIN-" + _sfx, NameEn = "Finance", NameTh = "การเงิน" },
                                 new Department { Id = Legal, Code = "LEG-" + _sfx, NameEn = "Legal", NameTh = "กฎหมาย" });
        ctx.Roles.AddRange(MdRole, VpRole, AdminRole, RecordsRole, TechRole, EmployeeRole);
        ctx.DocumentTypes.Add(new DocumentType { Id = MemoType, Key = "memo-" + _sfx, NameEn = "Internal memo", NameTh = "บันทึกข้อความ" });
        await ctx.SaveChangesAsync(ct);
    }

    public async Task<User> UserAsync(string name, Role role, Guid? dept, bool active = true, Guid[]? groups = null, CancellationToken ct = default)
    {
        var u = new User { Id = Guid.NewGuid(), Issuer = "dev", Subject = name + "-" + Guid.NewGuid().ToString("N")[..6], DisplayName = name, IsActive = active };
        ctx.Users.Add(u);
        ctx.Memberships.Add(new Membership { UserId = u.Id, RoleId = role.Id, DepartmentId = dept });
        foreach (var g in groups ?? []) ctx.GroupMembers.Add(new GroupMember { GroupId = g, UserId = u.Id });
        await ctx.SaveChangesAsync(ct);
        return u;
    }

    public async Task<Document> DocumentAsync(string title, Guid creator, Guid dept, CancellationToken ct = default, params (PrincipalKind kind, Guid id, AccessEffect effect)[] entries)
    {
        var d = new Document { Id = Guid.NewGuid(), Reference = "T-" + Guid.NewGuid().ToString("N")[..10], Title = title,
            DepartmentId = dept, TypeId = MemoType, CreatorId = creator, OwnerId = creator, Status = DocumentStatus.Registered };
        foreach (var (kind, id, effect) in entries)
            d.AccessEntries.Add(new AccessEntry { Id = Guid.NewGuid(), DocumentId = d.Id, PrincipalKind = kind, PrincipalId = id, Effect = effect, CreatedBy = creator });
        ctx.Documents.Add(d);
        await ctx.SaveChangesAsync(ct);
        return d;
    }
}
```

- [ ] **Step 2: Failing parity test** `Persistence/VisibilityParityTests.cs` — for every (actor, document) pair, the SQL filter must equal the pure policy.

```csharp
using BplDocs.Domain.Access;
using BplDocs.Domain.Organization;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BplDocs.Integration.Tests.Persistence;

public class VisibilityParityTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Sql_filter_matches_domain_policy_for_full_matrix()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var s = new Seed(ctx); await s.BaseAsync(ct);
        var auditGroup = new Group { Id = Guid.NewGuid(), Name = "Internal audit" };
        ctx.Groups.Add(auditGroup); await ctx.SaveChangesAsync(ct);

        var md = await s.UserAsync("md", s.MdRole, null, ct: ct);
        var mdDisabled = await s.UserAsync("md-off", s.MdRole, null, active: false, ct: ct);
        var vp = await s.UserAsync("vp", s.VpRole, null, ct: ct);
        var vpExcluded = await s.UserAsync("vp-x", s.VpRole, null, ct: ct);
        var finAdmin = await s.UserAsync("fin-admin", s.AdminRole, s.Finance, ct: ct);
        var creator = await s.UserAsync("creator", s.EmployeeRole, s.Finance, ct: ct);
        var auditor = await s.UserAsync("auditor", s.EmployeeRole, s.Legal, groups: [auditGroup.Id], ct: ct);
        var auditorExcluded = await s.UserAsync("auditor-x", s.EmployeeRole, s.Legal, groups: [auditGroup.Id], ct: ct);
        var stranger = await s.UserAsync("stranger", s.EmployeeRole, s.Finance, ct: ct);
        var tech = await s.UserAsync("tech", s.TechRole, null, ct: ct);
        var records = await s.UserAsync("records", s.RecordsRole, null, ct: ct);

        await s.DocumentAsync("plain finance", creator.Id, s.Finance, ct);
        await s.DocumentAsync("legal with exclusions", creator.Id, s.Legal, ct,
            (PrincipalKind.User, vpExcluded.Id, AccessEffect.Exclude),
            (PrincipalKind.User, md.Id, AccessEffect.Exclude),
            (PrincipalKind.Group, auditGroup.Id, AccessEffect.Grant),
            (PrincipalKind.User, auditorExcluded.Id, AccessEffect.Exclude));
        await s.DocumentAsync("vp role excluded", creator.Id, s.Finance, ct, (PrincipalKind.Role, s.VpRole.Id, AccessEffect.Exclude));
        await s.DocumentAsync("creator excluded", creator.Id, s.Finance, ct, (PrincipalKind.User, creator.Id, AccessEffect.Exclude));

        var users = new[] { md, mdDisabled, vp, vpExcluded, finAdmin, creator, auditor, auditorExcluded, stranger, tech, records };
        var docs = await ctx.Documents.Include(d => d.AccessEntries).AsNoTracking().ToListAsync(ct);

        foreach (var u in users)
        {
            var actor = await ActorLoader.LoadAsync(ctx, u.Id, ct);
            actor.ShouldNotBeNull();
            var sqlVisible = (await ctx.Documents.VisibleTo(actor).Select(d => d.Id).ToListAsync(ct)).ToHashSet();
            foreach (var d in docs)
            {
                var facts = new DocumentAccessFacts(d.DepartmentId, d.CreatorId,
                    d.AccessEntries.Where(a => a.RevokedAt == null).Select(a => new AccessEntryFact(a.PrincipalKind, a.PrincipalId, a.Effect)).ToList(),
                    new HashSet<Guid>());
                sqlVisible.Contains(d.Id).ShouldBe(DocumentAccessPolicy.CanView(actor, facts), $"{u.DisplayName} / {d.Title}");
            }
        }
    }

    [Fact]
    public async Task Revoked_exclusion_no_longer_applies()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var s = new Seed(ctx); await s.BaseAsync(ct);
        var vp = await s.UserAsync("vp2", s.VpRole, null, ct: ct);
        var d = await s.DocumentAsync("revoked", Guid.NewGuid(), s.Finance, ct, (PrincipalKind.User, vp.Id, AccessEffect.Exclude));
        var entry = await ctx.AccessEntries.SingleAsync(a => a.DocumentId == d.Id, ct);
        entry.RevokedAt = DateTimeOffset.UtcNow; entry.RevokedBy = vp.Id; await ctx.SaveChangesAsync(ct);
        var actor = (await ActorLoader.LoadAsync(ctx, vp.Id, ct))!;
        (await ctx.Documents.VisibleTo(actor).AnyAsync(x => x.Id == d.Id, ct)).ShouldBeTrue();
    }
}
```

- [ ] **Step 3: Run** — compile failure.

- [ ] **Step 4: Implement** `Persistence/ActorLoader.cs`

```csharp
using BplDocs.Domain.Access;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Infrastructure.Persistence;

/// Loads the actor fresh from the database (no long-lived authorization cache, handoff §2).
public static class ActorLoader
{
    public static async Task<Actor?> LoadAsync(BplDocsDbContext ctx, Guid userId, CancellationToken ct)
    {
        var user = await ctx.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return null;
        var memberships = await ctx.Memberships.AsNoTracking().Where(m => m.UserId == userId).ToListAsync(ct);
        var roleIds = memberships.Select(m => m.RoleId).Distinct().ToList();
        var roles = await ctx.Roles.AsNoTracking().Where(r => roleIds.Contains(r.Id)).ToListAsync(ct);
        var groups = await ctx.GroupMembers.AsNoTracking().Where(g => g.UserId == userId).Select(g => g.GroupId).ToListAsync(ct);
        return Actor.From(user, memberships, roles, groups);
    }

    public static async Task<Actor?> LoadBySubjectAsync(BplDocsDbContext ctx, string issuer, string subject, CancellationToken ct)
    {
        var id = await ctx.Users.AsNoTracking().Where(u => u.Issuer == issuer && u.Subject == subject).Select(u => (Guid?)u.Id).SingleOrDefaultAsync(ct);
        return id is null ? null : await LoadAsync(ctx, id.Value, ct);
    }
}
```

`Persistence/DocumentVisibility.cs` — the SQL translation of `CanView`. Signatories are added in Stage 3 (comment states where).

```csharp
using BplDocs.Domain.Access;
using BplDocs.Domain.Documents;
using BplDocs.Domain.Organization;

namespace BplDocs.Infrastructure.Persistence;

/// SQL form of DocumentAccessPolicy.CanView. Every list, count, search and export query MUST start here.
/// Keep in lock-step with the domain policy; VisibilityParityTests enforces equivalence.
public static class DocumentVisibility
{
    public static IQueryable<Document> VisibleTo(this IQueryable<Document> docs, Actor actor)
    {
        if (!actor.IsActive) return docs.Where(_ => false);
        if (actor.Has(Capability.ViewAllNoExclusions)) return docs;

        var userId = actor.UserId;
        var groupIds = actor.GroupIds.ToList();
        var roleIds = actor.RoleIds.ToList();                 // enabled roles: used for grants
        var exclusionRoleIds = actor.ExclusionRoleIds.ToList(); // all held roles: used for exclusions (fail closed)
        var adminDepts = actor.AdminDepartmentIds.ToList();
        var viewAll = actor.Has(Capability.ViewAllUnlessExcluded);

        var notExcluded = docs.Where(d => !d.AccessEntries.Any(a => a.RevokedAt == null && a.Effect == AccessEffect.Exclude &&
            ((a.PrincipalKind == PrincipalKind.User && a.PrincipalId == userId) ||
             (a.PrincipalKind == PrincipalKind.Group && groupIds.Contains(a.PrincipalId)) ||
             (a.PrincipalKind == PrincipalKind.Role && exclusionRoleIds.Contains(a.PrincipalId)) ||
             (a.PrincipalKind != PrincipalKind.User && a.PrincipalKind != PrincipalKind.Group && a.PrincipalKind != PrincipalKind.Role))));

        if (viewAll) return notExcluded;

        return notExcluded.Where(d =>
            adminDepts.Contains(d.DepartmentId) ||
            d.CreatorId == userId ||
            // Stage 3: || signatory assignments for userId
            d.AccessEntries.Any(a => a.RevokedAt == null && a.Effect == AccessEffect.Grant &&
                ((a.PrincipalKind == PrincipalKind.User && a.PrincipalId == userId) ||
                 (a.PrincipalKind == PrincipalKind.Group && groupIds.Contains(a.PrincipalId)) ||
                 (a.PrincipalKind == PrincipalKind.Role && roleIds.Contains(a.PrincipalId)))));
    }

    public static DocumentAccessFacts ToFacts(this Document d) => new(
        d.DepartmentId, d.CreatorId,
        d.AccessEntries.Where(a => a.RevokedAt == null).Select(a => new AccessEntryFact(a.PrincipalKind, a.PrincipalId, a.Effect)).ToList(),
        new HashSet<Guid>());
}
```

- [ ] **Step 5: Run** — Expected: pass. **Step 6: Commit** `feat(persistence): SQL visibility filter with policy parity tests`

---

### Task 9: Storage adapter — opaque keys, never overwrite (I4)

**Files:** Create `Storage/{IFileStore,LocalFileStore,StorageKeys}.cs`; Test `Storage/LocalFileStoreTests.cs`

- [ ] **Step 1: Failing tests**

```csharp
using BplDocs.Infrastructure.Storage;
using Shouldly;

namespace BplDocs.Integration.Tests.Storage;

public class LocalFileStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bpldocs-store-" + Guid.NewGuid().ToString("N"));
    private LocalFileStore Store => new(_root);

    [Fact]
    public async Task Writes_and_reads_back_with_checksum()
    {
        var ct = TestContext.Current.CancellationToken;
        var key = StorageKeys.Final(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), ".pdf");
        var result = await Store.WriteNewAsync(key, new MemoryStream("hello"u8.ToArray()), ct);
        result.SizeBytes.ShouldBe(5);
        result.Sha256.ShouldBe("2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824");
        await using var read = await Store.OpenReadAsync(key, ct);
        new StreamReader(read).ReadToEnd().ShouldBe("hello");
    }

    [Fact]
    public async Task Refuses_to_overwrite_existing_key()
    {
        var ct = TestContext.Current.CancellationToken;
        var key = StorageKeys.Quarantine(Guid.NewGuid());
        await Store.WriteNewAsync(key, new MemoryStream([1]), ct);
        await Should.ThrowAsync<IOException>(() => Store.WriteNewAsync(key, new MemoryStream([2]), ct));
        await using var read = await Store.OpenReadAsync(key, ct);
        read.ReadByte().ShouldBe(1);
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("/etc/passwd")]
    [InlineData("documents/../../x")]
    [InlineData("documents\\x")]
    public async Task Rejects_unsafe_keys(string key) =>
        await Should.ThrowAsync<ArgumentException>(() => Store.WriteNewAsync(key, new MemoryStream([1]), TestContext.Current.CancellationToken));

    [Fact]
    public async Task No_partial_file_visible_when_stream_fails()
    {
        var ct = TestContext.Current.CancellationToken;
        var key = StorageKeys.Quarantine(Guid.NewGuid());
        await Should.ThrowAsync<InvalidOperationException>(() => Store.WriteNewAsync(key, new FailingStream(), ct));
        (await Store.ExistsAsync(key, ct)).ShouldBeFalse();
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    private sealed class FailingStream : MemoryStream
    {
        private int _reads;
        public FailingStream() : base(new byte[100_000]) { }
        public override int Read(byte[] buffer, int offset, int count) => ++_reads > 1 ? throw new InvalidOperationException("boom") : base.Read(buffer, offset, Math.Min(count, 10));
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => ++_reads > 1 ? throw new InvalidOperationException("boom") : base.ReadAsync(buffer[..Math.Min(buffer.Length, 10)], ct);
    }
}
```

- [ ] **Step 2: Run** — compile failure.
- [ ] **Step 3: Implement**

`Storage/StorageKeys.cs`
```csharp
namespace BplDocs.Infrastructure.Storage;

/// Server-generated opaque keys only. No names, titles, or user input (handoff §6).
public static class StorageKeys
{
    public static string Quarantine(Guid fileId) => $"quarantine/{fileId:N}";
    public static string Final(Guid documentId, Guid versionId, Guid fileId, string extension) =>
        $"documents/{documentId:N}/{versionId:N}/{fileId:N}{(extension is ".pdf" ? ".pdf" : ".bin")}";
}
```

`Storage/IFileStore.cs`
```csharp
namespace BplDocs.Infrastructure.Storage;

public sealed record StoredFile(long SizeBytes, string Sha256);

public interface IFileStore
{
    /// Writes a NEW object. Throws IOException if the key exists. Never exposes partial content.
    Task<StoredFile> WriteNewAsync(string key, Stream content, CancellationToken ct);
    Task<Stream> OpenReadAsync(string key, CancellationToken ct);
    Task<bool> ExistsAsync(string key, CancellationToken ct);
    Task DeleteQuarantineAsync(string key, CancellationToken ct);   // only quarantine/* may be deleted
    IAsyncEnumerable<string> ListAsync(string prefix, CancellationToken ct);
}
```

`Storage/LocalFileStore.cs`
```csharp
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

namespace BplDocs.Infrastructure.Storage;

/// Filesystem adapter (local dir in dev; a mounted private SMB share in production — to be validated, handoff Stage 1 gate).
public sealed class LocalFileStore(string root) : IFileStore
{
    private readonly string _root = Path.GetFullPath(root);

    public async Task<StoredFile> WriteNewAsync(string key, Stream content, CancellationToken ct)
    {
        var path = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) throw new IOException($"Object already exists: {key}");
        var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            long size;
            string sha;
            await using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[81920];
                int read; size = 0;
                while ((read = await content.ReadAsync(buffer, ct)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                    size += read;
                }
                await fs.FlushAsync(ct);
                fs.Flush(flushToDisk: true);
                sha = Convert.ToHexStringLower(hash.GetHashAndReset());
            }
            File.Move(temp, path, overwrite: false);   // atomic on the same volume; throws if target appeared
            return new StoredFile(size, sha);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public Task<Stream> OpenReadAsync(string key, CancellationToken ct) =>
        Task.FromResult<Stream>(new FileStream(Resolve(key), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true));

    public Task<bool> ExistsAsync(string key, CancellationToken ct) => Task.FromResult(File.Exists(Resolve(key)));

    public Task DeleteQuarantineAsync(string key, CancellationToken ct)
    {
        if (!key.StartsWith("quarantine/", StringComparison.Ordinal)) throw new InvalidOperationException("Only quarantine objects may be deleted.");
        var p = Resolve(key);
        if (File.Exists(p)) File.Delete(p);
        return Task.CompletedTask;
    }

    public async IAsyncEnumerable<string> ListAsync(string prefix, [EnumeratorCancellation] CancellationToken ct)
    {
        var dir = Resolve(prefix.TrimEnd('/'));
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            if (f.Contains(".tmp-", StringComparison.Ordinal)) continue;
            yield return Path.GetRelativePath(_root, f).Replace('\\', '/');
            await Task.Yield();
        }
    }

    private string Resolve(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Contains('\\') || key.StartsWith('/') || key.Split('/').Any(s => s is ".." or "." or ""))
            throw new ArgumentException("Unsafe storage key.", nameof(key));
        var full = Path.GetFullPath(Path.Combine(_root, key));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Storage key escapes root.", nameof(key));
        return full;
    }
}
```

- [ ] **Step 4: Run** — pass. **Step 5: Commit** `feat(storage): local file store with opaque keys, atomic writes, no overwrite`

---

### Task 10: Upload validation — malware scanner seam and PDF inspector

**Files:** Create `Uploads/{IMalwareScanner,DevSignatureScanner,NotConfiguredScanner,PdfInspector}.cs`; Test `Uploads/PdfInspectorTests.cs`, `Infrastructure/TestPdfs.cs`

- [ ] **Step 1: Test PDF factory** `Infrastructure/TestPdfs.cs` (synthetic only)

```csharp
using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Content;

namespace BplDocs.Integration.Tests.Infrastructure;

public static class TestPdfs
{
    public static byte[] WithText(params string[] pages)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var text in pages)
        {
            var page = builder.AddPage(PageSize.A4);
            page.AddText(text, 12, new UglyToad.PdfPig.Core.PdfPoint(50, 700), font);
        }
        return builder.Build();
    }

    public static byte[] ImageOnly() // a page with no text (simulates a scan)
    {
        var builder = new PdfDocumentBuilder();
        builder.AddPage(PageSize.A4);
        return builder.Build();
    }

    public static byte[] WithJavaScript()
    {
        var pdf = System.Text.Encoding.Latin1.GetString(WithText("hi"));
        // inject an OpenAction JavaScript dictionary marker; inspector must reject on the marker
        return System.Text.Encoding.Latin1.GetBytes(pdf.Replace("/Type /Catalog", "/Type /Catalog /OpenAction << /S /JavaScript /JS (app.alert(1)) >>"));
    }

    public static readonly byte[] NotAPdf = "MZ\u0090\u0000 not a pdf"u8.ToArray();
    public static readonly byte[] Eicar = System.Text.Encoding.ASCII.GetBytes(@"X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*");
}
```
(If the PdfPig 0.1.16 namespaces differ, adjust `using` lines; API names `PdfDocumentBuilder`, `AddStandard14Font`, `AddPage`, `AddText`, `Build` are stable.)

- [ ] **Step 2: Failing tests** `Uploads/PdfInspectorTests.cs`

```csharp
using BplDocs.Infrastructure.Uploads;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;

namespace BplDocs.Integration.Tests.Uploads;

public class PdfInspectorTests
{
    private static readonly PdfInspector Inspector = new(maxBytes: 5 * 1024 * 1024);

    [Fact] public void Accepts_valid_pdf_and_counts_pages()
    {
        var r = Inspector.Inspect(TestPdfs.WithText("one", "two"));
        r.Accepted.ShouldBeTrue(); r.PageCount.ShouldBe(2); r.HasExtractableText.ShouldBeTrue();
    }
    [Fact] public void Flags_image_only_pdf_as_no_text() => Inspector.Inspect(TestPdfs.ImageOnly()).HasExtractableText.ShouldBeFalse();
    [Fact] public void Rejects_non_pdf() => Inspector.Inspect(TestPdfs.NotAPdf).Reason.ShouldBe("not_pdf");
    [Fact] public void Rejects_active_content() => Inspector.Inspect(TestPdfs.WithJavaScript()).Reason.ShouldBe("active_content");
    [Fact] public void Rejects_oversized() => new PdfInspector(maxBytes: 10).Inspect(TestPdfs.WithText("x")).Reason.ShouldBe("too_large");

    [Fact] public async Task Dev_scanner_flags_eicar()
    {
        var s = new DevSignatureScanner();
        (await s.ScanAsync(new MemoryStream(TestPdfs.Eicar), TestContext.Current.CancellationToken)).Clean.ShouldBeFalse();
        (await s.ScanAsync(new MemoryStream(TestPdfs.WithText("ok")), TestContext.Current.CancellationToken)).Clean.ShouldBeTrue();
    }
    [Fact] public async Task Not_configured_scanner_fails_closed() =>
        (await new NotConfiguredScanner().ScanAsync(new MemoryStream([1]), TestContext.Current.CancellationToken)).Clean.ShouldBeFalse();
}
```

- [ ] **Step 3: Run** — compile failure.
- [ ] **Step 4: Implement**

`Uploads/IMalwareScanner.cs`
```csharp
namespace BplDocs.Infrastructure.Uploads;

public sealed record ScanResult(bool Clean, string Engine, string? Finding);

/// Production must plug in a PRIVATE scanning service (e.g. internal ClamAV). Never a public service (handoff §7).
public interface IMalwareScanner { Task<ScanResult> ScanAsync(Stream content, CancellationToken ct); }
```

`Uploads/DevSignatureScanner.cs`
```csharp
using System.Text;

namespace BplDocs.Infrastructure.Uploads;

/// DEVELOPMENT ONLY: detects the EICAR test signature so the rejection path is testable. Not a malware scanner.
public sealed class DevSignatureScanner : IMalwareScanner
{
    private static readonly byte[] Eicar = Encoding.ASCII.GetBytes("EICAR-STANDARD-ANTIVIRUS-TEST-FILE");
    public async Task<ScanResult> ScanAsync(Stream content, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        await content.CopyToAsync(ms, ct);
        return ms.ToArray().AsSpan().IndexOf(Eicar) >= 0
            ? new ScanResult(false, "dev-signature", "EICAR test signature")
            : new ScanResult(true, "dev-signature", null);
    }
}
```

`Uploads/NotConfiguredScanner.cs`
```csharp
namespace BplDocs.Infrastructure.Uploads;

/// Default outside Development: rejects everything until a real scanner is configured (fail closed).
public sealed class NotConfiguredScanner : IMalwareScanner
{
    public Task<ScanResult> ScanAsync(Stream content, CancellationToken ct) =>
        Task.FromResult(new ScanResult(false, "not-configured", "No malware scanner configured"));
}
```

`Uploads/PdfInspector.cs`
```csharp
using System.Text;
using UglyToad.PdfPig;

namespace BplDocs.Infrastructure.Uploads;

public sealed record PdfInspection(bool Accepted, string? Reason, int PageCount, bool HasExtractableText);

public sealed class PdfInspector(long maxBytes)
{
    // Conservative: any of these name tokens anywhere in the file rejects it (handoff §7 "disable active content").
    private static readonly string[] ActiveMarkers = ["/JavaScript", "/JS", "/Launch", "/EmbeddedFile", "/RichMedia", "/XFA", "/SubmitForm"];

    public PdfInspection Inspect(byte[] bytes)
    {
        if (bytes.LongLength > maxBytes) return new(false, "too_large", 0, false);
        if (bytes.Length < 5 || !bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8)) return new(false, "not_pdf", 0, false);
        var latin = Encoding.Latin1.GetString(bytes);
        if (ActiveMarkers.Any(m => latin.Contains(m, StringComparison.Ordinal))) return new(false, "active_content", 0, false);
        try
        {
            using var doc = PdfDocument.Open(bytes);
            if (doc.IsEncrypted) return new(false, "encrypted", 0, false);
            var pages = doc.NumberOfPages;
            var hasText = doc.GetPages().Any(p => !string.IsNullOrWhiteSpace(p.Text));
            return new(true, null, pages, hasText);
        }
        catch (Exception)
        {
            return new(false, "malformed", 0, false);
        }
    }
}
```

- [ ] **Step 5: Run** — pass. Record D-006/D-007 in `docs/DECISIONS.md`: "Active-content markers reject the upload (conservative; may reject some legitimate forms with attachments)" and "Production malware scanner not configured → uploads rejected outside Development".
- [ ] **Step 6: Commit** `feat(uploads): PDF inspection and malware-scanner seam that fails closed`

---

### Task 11: Audit writer and outbox in the same transaction (I6)

**Files:** Create `Audit/AuditWriter.cs`; Test `Persistence/AuditWriterTests.cs`

- [ ] **Step 1: Failing test**

```csharp
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BplDocs.Integration.Tests.Persistence;

public class AuditWriterTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Audit_and_outbox_roll_back_with_the_business_change()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        await using (var tx = await ctx.Database.BeginTransactionAsync(ct))
        {
            AuditWriter.Record(ctx, actorUserId: Guid.NewGuid(), "access.excluded", documentId: Guid.NewGuid(), correlationId: "c-rollback",
                summary: new { principal = "user" }, outboxType: "AccessChanged");
            await ctx.SaveChangesAsync(ct);
            await tx.RollbackAsync(ct);
        }
        ctx.ChangeTracker.Clear();
        (await ctx.AuditEvents.CountAsync(e => e.CorrelationId == "c-rollback", ct)).ShouldBe(0);
        (await ctx.OutboxMessages.CountAsync(ct)).ShouldBe(0);
    }

    [Fact]
    public async Task Outbox_payload_contains_ids_only()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var doc = Guid.NewGuid();
        AuditWriter.Record(ctx, Guid.NewGuid(), "document.registered", doc, "c2", new { title = "secret title" }, "DocumentRegistered");
        await ctx.SaveChangesAsync(ct);
        var msg = await ctx.OutboxMessages.SingleAsync(ct);
        msg.PayloadJson.ShouldNotContain("secret title");
        msg.PayloadJson.ShouldContain(doc.ToString());
    }
}
```

- [ ] **Step 2: Run** — fail. **Step 3: Implement**

```csharp
using System.Text.Json;
using BplDocs.Domain.Audit;
using BplDocs.Infrastructure.Persistence;

namespace BplDocs.Infrastructure.Audit;

/// Adds audit + optional outbox rows to the current unit of work; caller's SaveChanges commits them atomically.
public static class AuditWriter
{
    public static void Record(BplDocsDbContext ctx, Guid? actorUserId, string eventType, Guid? documentId, string correlationId,
        object? summary = null, string? outboxType = null, Guid? versionId = null)
    {
        ctx.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = actorUserId, ActorKind = actorUserId is null ? "system" : "user",
            EventType = eventType, DocumentId = documentId, VersionId = versionId, CorrelationId = correlationId,
            SummaryJson = JsonSerializer.Serialize(summary ?? new { }),
        });
        if (outboxType is not null)
            ctx.OutboxMessages.Add(new OutboxMessage
            {
                Type = outboxType,
                PayloadJson = JsonSerializer.Serialize(new { eventId = Guid.NewGuid(), documentId, versionId }),
            });
    }
}
```

- [ ] **Step 4: Run** — pass. **Step 5: Commit** `feat(audit): transactional audit and outbox writer`

---

### Task 12: Upload service — recoverable protocol and idempotency (I4, I7)

Protocol (handoff §6): pending record → quarantined write → validation/checksum → immutable final file → ready record.

**Files:** Create `Uploads/UploadService.cs`, `Text/PdfTextExtractor.cs`; Test `Uploads/UploadServiceTests.cs`

- [ ] **Step 1: Failing tests**

```csharp
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Storage;
using BplDocs.Infrastructure.Uploads;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BplDocs.Integration.Tests.Uploads;

public class UploadServiceTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>, IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bpldocs-up-" + Guid.NewGuid().ToString("N"));

    private async Task<(BplDocsDbContext ctx, Seed seed, UploadService svc, Guid userId)> SetupAsync(CancellationToken ct, IMalwareScanner? scanner = null)
    {
        var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var s = new Seed(ctx);
        await s.BaseAsync(ct);
        var u = await s.UserAsync("uploader", s.EmployeeRole, s.Finance, ct: ct);
        var svc = new UploadService(ctx, new LocalFileStore(_root), scanner ?? new DevSignatureScanner(), new PdfInspector(5 * 1024 * 1024), TimeProvider.System);
        return (ctx, s, svc, u.Id);
    }

    private static RegisterCommand Cmd(Guid dept, Guid type, byte[] pdf, string key = "k1") =>
        new(key, "Q4 travel budget reallocation", null, dept, type, new DateOnly(2026, 10, 31), null,
            Classification.Confidential, SignatureMethod.None, Provenance.Registered, ["budget"], "Q4_final.pdf", pdf);

    [Fact]
    public async Task Registers_document_with_ready_file_and_text()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var dept = s.Finance; var type = s.MemoType;
        var r = await svc.RegisterAsync(uid, Cmd(dept, type, TestPdfs.WithText("travel allowance")), "corr", ct);
        r.Outcome.ShouldBe(UploadOutcome.Created);
        var doc = await ctx.Documents.Include(d => d.Versions).ThenInclude(v => v.Files).SingleAsync(d => d.Id == r.DocumentId, ct);
        doc.Status.ShouldBe(DocumentStatus.Draft);
        doc.Reference.ShouldStartWith("DOC-2026-");
        var file = doc.Versions.Single().Files.Single();
        file.Status.ShouldBe(FileStatus.Ready);
        file.StorageKey.ShouldStartWith("documents/");
        file.Sha256!.Length.ShouldBe(64);
        doc.Versions.Single().ManifestSha256.ShouldNotBeNull();
        (await ctx.DocumentPageTexts.AnyAsync(t => t.FileId == file.Id && t.Text.Contains("travel"), ct)).ShouldBeTrue();
        (await ctx.AuditEvents.AnyAsync(e => e.DocumentId == doc.Id && e.EventType == "document.registered", ct)).ShouldBeTrue();
        (await new LocalFileStore(_root).ExistsAsync(StorageKeys.Quarantine(file.Id), ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task Same_idempotency_key_returns_same_document_without_duplicates()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var dept = s.Finance; var type = s.MemoType;
        var pdf = TestPdfs.WithText("same");
        var a = await svc.RegisterAsync(uid, Cmd(dept, type, pdf, "retry-1"), "c", ct);
        var b = await svc.RegisterAsync(uid, Cmd(dept, type, pdf, "retry-1"), "c", ct);
        b.Outcome.ShouldBe(UploadOutcome.Replayed);
        b.DocumentId.ShouldBe(a.DocumentId);
        (await ctx.Documents.CountAsync(d => d.CreatorId == uid, ct)).ShouldBe(1);
    }

    [Fact]
    public async Task Same_key_with_different_content_is_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var dept = s.Finance; var type = s.MemoType;
        await svc.RegisterAsync(uid, Cmd(dept, type, TestPdfs.WithText("one"), "k-x"), "c", ct);
        (await svc.RegisterAsync(uid, Cmd(dept, type, TestPdfs.WithText("two"), "k-x"), "c", ct)).Outcome.ShouldBe(UploadOutcome.KeyConflict);
    }

    [Fact]
    public async Task Malware_is_rejected_and_never_reaches_final_storage()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var dept = s.Finance; var type = s.MemoType;
        var bad = TestPdfs.WithText("x").Concat(TestPdfs.Eicar).ToArray();
        var r = await svc.RegisterAsync(uid, Cmd(dept, type, bad, "mal"), "c", ct);
        r.Outcome.ShouldBe(UploadOutcome.Rejected); r.Reason.ShouldBe("malware");
        await foreach (var _ in new LocalFileStore(_root).ListAsync("documents", ct)) throw new Exception("final file written");
        (await ctx.Documents.AnyAsync(d => d.Id == r.DocumentId, ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task Invalid_pdf_is_rejected_with_reason()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var dept = s.Finance; var type = s.MemoType;
        (await svc.RegisterAsync(uid, Cmd(dept, type, TestPdfs.NotAPdf, "np"), "c", ct)).Reason.ShouldBe("not_pdf");
    }

    [Fact]
    public async Task Adding_a_version_never_overwrites_the_previous_file()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var dept = s.Finance; var type = s.MemoType;
        var first = await svc.RegisterAsync(uid, Cmd(dept, type, TestPdfs.WithText("v1"), "v-1"), "c", ct);
        var second = await svc.AddVersionAsync(uid, first.DocumentId, "v-2", "v2.pdf", TestPdfs.WithText("v2"), "c", ct);
        second.Outcome.ShouldBe(UploadOutcome.Created);
        var versions = await ctx.DocumentVersions.Include(v => v.Files).Where(v => v.DocumentId == first.DocumentId).OrderBy(v => v.Number).ToListAsync(ct);
        versions.Select(v => v.Number).ShouldBe([1, 2]);
        versions[0].Files.Single().Sha256.ShouldNotBe(versions[1].Files.Single().Sha256);
        await using var s1 = await new LocalFileStore(_root).OpenReadAsync(versions[0].Files.Single().StorageKey, ct);
        s1.Length.ShouldBeGreaterThan(0);
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
```

- [ ] **Step 2: Run** — compile failure.

- [ ] **Step 3: Implement** `Text/PdfTextExtractor.cs`

```csharp
using UglyToad.PdfPig;

namespace BplDocs.Infrastructure.Text;

public static class PdfTextExtractor
{
    public static IReadOnlyList<(int Page, string Text)> Extract(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        return doc.GetPages().Select(p => (p.Number, p.Text ?? "")).Where(t => t.Item2.Length > 0).ToList();
    }
}
```

`Uploads/UploadService.cs`
```csharp
using System.Security.Cryptography;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Storage;
using BplDocs.Infrastructure.Text;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Infrastructure.Uploads;

public enum UploadOutcome { Created, Replayed, KeyConflict, Rejected }

public sealed record UploadResult(UploadOutcome Outcome, Guid DocumentId, Guid? VersionId, string? Reason);

public sealed record RegisterCommand(
    string IdempotencyKey, string Title, string? Description, Guid DepartmentId, Guid TypeId,
    DateOnly? DocumentDate, DateOnly? DueDate, Classification Classification, SignatureMethod SignatureMethod,
    Provenance Provenance, IReadOnlyList<string> Tags, string OriginalFilename, byte[] Pdf);

/// Authorization is checked by the caller (API layer) BEFORE calling this service.
public sealed class UploadService(BplDocsDbContext ctx, IFileStore store, IMalwareScanner scanner, PdfInspector inspector, TimeProvider clock)
{
    public async Task<UploadResult> RegisterAsync(Guid userId, RegisterCommand cmd, string correlationId, CancellationToken ct)
    {
        var requestHash = Hash(cmd.Pdf, cmd.Title, cmd.DepartmentId.ToString(), cmd.TypeId.ToString());
        var replay = await CheckIdempotencyAsync(userId, cmd.IdempotencyKey, requestHash, ct);
        if (replay is not null) return replay;

        var docId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var fileId = Guid.NewGuid();

        var rejection = await QuarantineAndValidateAsync(fileId, cmd.Pdf, ct);
        if (rejection is not null) return new UploadResult(UploadOutcome.Rejected, docId, null, rejection);

        var inspection = inspector.Inspect(cmd.Pdf);
        var finalKey = StorageKeys.Final(docId, versionId, fileId, ".pdf");
        var stored = await PromoteAsync(fileId, finalKey, ct);

        await using var tx = await ctx.Database.BeginTransactionAsync(ct);
        var year = clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).Year; // reference year in company time zone (ICT)
        var reference = await ReferenceGenerator.NextAsync(ctx, year, ct);
        var doc = new Document
        {
            Id = docId, Reference = reference, Title = cmd.Title.Trim(), Description = cmd.Description,
            DepartmentId = cmd.DepartmentId, TypeId = cmd.TypeId, DocumentDate = cmd.DocumentDate, DueDate = cmd.DueDate,
            Classification = cmd.Classification, SignatureMethod = cmd.SignatureMethod, Provenance = cmd.Provenance,
            Status = DocumentStatus.Draft, Tags = cmd.Tags.ToList(), CreatorId = userId, OwnerId = userId,
            CreatedAt = clock.GetUtcNow(),
        };
        var version = NewVersion(docId, versionId, 1, userId, fileId, finalKey, cmd.OriginalFilename, stored, inspection);
        doc.Versions.Add(version);
        ctx.Documents.Add(doc);
        AddText(fileId, cmd.Pdf, inspection);
        ctx.IdempotencyRecords.Add(new IdempotencyRecord { UserId = userId, Key = cmd.IdempotencyKey, RequestHash = requestHash, ResultDocumentId = docId });
        AuditWriter.Record(ctx, userId, "document.registered", docId, correlationId,
            new { reference, version = 1, sha256 = stored.Sha256, bytes = stored.SizeBytes, provenance = cmd.Provenance.ToString() },
            "DocumentRegistered", versionId);
        await ctx.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await store.DeleteQuarantineAsync(StorageKeys.Quarantine(fileId), ct);
        return new UploadResult(UploadOutcome.Created, docId, versionId, null);
    }

    public async Task<UploadResult> AddVersionAsync(Guid userId, Guid documentId, string idempotencyKey, string filename, byte[] pdf, string correlationId, CancellationToken ct)
    {
        var requestHash = Hash(pdf, documentId.ToString());
        var replay = await CheckIdempotencyAsync(userId, idempotencyKey, requestHash, ct);
        if (replay is not null) return replay;

        var fileId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var rejection = await QuarantineAndValidateAsync(fileId, pdf, ct);
        if (rejection is not null) return new UploadResult(UploadOutcome.Rejected, documentId, null, rejection);
        var inspection = inspector.Inspect(pdf);
        var finalKey = StorageKeys.Final(documentId, versionId, fileId, ".pdf");
        var stored = await PromoteAsync(fileId, finalKey, ct);

        await using var tx = await ctx.Database.BeginTransactionAsync(ct);
        var next = (await ctx.DocumentVersions.Where(v => v.DocumentId == documentId).MaxAsync(v => (int?)v.Number, ct) ?? 0) + 1;
        ctx.DocumentVersions.Add(NewVersion(documentId, versionId, next, userId, fileId, finalKey, filename, stored, inspection));
        AddText(fileId, pdf, inspection);
        ctx.IdempotencyRecords.Add(new IdempotencyRecord { UserId = userId, Key = idempotencyKey, RequestHash = requestHash, ResultDocumentId = documentId });
        AuditWriter.Record(ctx, userId, "document.version_added", documentId, correlationId, new { version = next, sha256 = stored.Sha256 }, "DocumentVersionAdded", versionId);
        await ctx.SaveChangesAsync(ct);   // unique (document_id, number) protects against concurrent adds
        await tx.CommitAsync(ct);
        await store.DeleteQuarantineAsync(StorageKeys.Quarantine(fileId), ct);
        return new UploadResult(UploadOutcome.Created, documentId, versionId, null);
    }

    private async Task<UploadResult?> CheckIdempotencyAsync(Guid userId, string key, string requestHash, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100) throw new ArgumentException("Idempotency key required (≤100 chars).");
        var existing = await ctx.IdempotencyRecords.AsNoTracking().SingleOrDefaultAsync(r => r.UserId == userId && r.Key == key, ct);
        if (existing is null) return null;
        return existing.RequestHash == requestHash
            ? new UploadResult(UploadOutcome.Replayed, existing.ResultDocumentId!.Value, null, null)
            : new UploadResult(UploadOutcome.KeyConflict, existing.ResultDocumentId!.Value, null, "idempotency_key_reused");
    }

    private async Task<string?> QuarantineAndValidateAsync(Guid fileId, byte[] pdf, CancellationToken ct)
    {
        var qKey = StorageKeys.Quarantine(fileId);
        await store.WriteNewAsync(qKey, new MemoryStream(pdf, writable: false), ct);
        var scan = await scanner.ScanAsync(new MemoryStream(pdf, writable: false), ct);
        string? reason = !scan.Clean ? (scan.Engine == "not-configured" ? "scanner_unavailable" : "malware") : inspector.Inspect(pdf).Reason;
        if (reason is not null) await store.DeleteQuarantineAsync(qKey, ct);
        return reason;
    }

    private async Task<StoredFile> PromoteAsync(Guid fileId, string finalKey, CancellationToken ct)
    {
        await using var q = await store.OpenReadAsync(StorageKeys.Quarantine(fileId), ct);
        return await store.WriteNewAsync(finalKey, q, ct);
    }

    private static DocumentVersion NewVersion(Guid docId, Guid versionId, int number, Guid userId, Guid fileId, string key, string filename, StoredFile stored, PdfInspection inspection) => new()
    {
        Id = versionId, DocumentId = docId, Number = number, CreatedBy = userId,
        ManifestSha256 = Hash(System.Text.Encoding.UTF8.GetBytes($"base:{stored.Sha256}")),
        Files =
        [
            new FileArtifact
            {
                Id = fileId, VersionId = versionId, Role = FileRole.BasePdf, StorageKey = key,
                OriginalFilename = Path.GetFileName(filename), SizeBytes = stored.SizeBytes, Sha256 = stored.Sha256,
                Status = FileStatus.Ready, PageCount = inspection.PageCount, HasExtractableText = inspection.HasExtractableText, UploadedBy = userId,
            },
        ],
    };

    private void AddText(Guid fileId, byte[] pdf, PdfInspection inspection)
    {
        if (!inspection.HasExtractableText) return;   // scans: OCR is a later background job
        foreach (var (page, text) in PdfTextExtractor.Extract(pdf))
            ctx.DocumentPageTexts.Add(new DocumentPageText { FileId = fileId, Page = page, Text = text });
    }

    private static string Hash(byte[] bytes, params string[] extra)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(bytes);
        foreach (var e in extra) h.AppendData(System.Text.Encoding.UTF8.GetBytes("|" + e));
        return Convert.ToHexStringLower(h.GetHashAndReset());
    }
}
```

Note on the protocol: the final object is written **before** the DB row commits. If the process dies between `PromoteAsync` and `CommitAsync`, an orphan final file exists with no row — Task 13's reconciler finds and reports it. A DB row never points at a missing file because the row is only written after the file is durable (handoff I3/I4).

- [ ] **Step 4: Run** — pass. **Step 5: Commit** `feat(uploads): recoverable upload protocol with idempotent registration and versions`

---

### Task 13: Reconciliation job for orphans and stale quarantine

**Files:** Create `Uploads/UploadReconciler.cs`; Test `Uploads/UploadReconcilerTests.cs`

- [ ] **Step 1: Failing test**

```csharp
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Storage;
using BplDocs.Infrastructure.Uploads;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;

namespace BplDocs.Integration.Tests.Uploads;

public class UploadReconcilerTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>, IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bpldocs-rec-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Reports_orphan_final_files_and_missing_ready_files_and_clears_old_quarantine()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new LocalFileStore(_root);
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var orphanKey = StorageKeys.Final(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), ".pdf");
        await store.WriteNewAsync(orphanKey, new MemoryStream([1, 2, 3]), ct);
        var qKey = StorageKeys.Quarantine(Guid.NewGuid());
        await store.WriteNewAsync(qKey, new MemoryStream([9]), ct);
        File.SetLastWriteTimeUtc(Path.Combine(_root, qKey), DateTime.UtcNow.AddHours(-3));

        var report = await new UploadReconciler(ctx, store, TimeProvider.System).RunAsync(quarantineMaxAge: TimeSpan.FromHours(1), ct);

        report.OrphanFinalKeys.ShouldContain(orphanKey);
        report.DeletedQuarantineKeys.ShouldContain(qKey);
        report.MissingReadyFiles.ShouldBeEmpty();
        (await store.ExistsAsync(orphanKey, ct)).ShouldBeTrue("orphans are reported, never auto-deleted");
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
```

- [ ] **Step 2: Run** — fail. **Step 3: Implement**

```csharp
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Infrastructure.Uploads;

public sealed record ReconcileReport(IReadOnlyList<string> OrphanFinalKeys, IReadOnlyList<Guid> MissingReadyFiles, IReadOnlyList<string> DeletedQuarantineKeys);

/// Detects inconsistencies between DB and storage. Never deletes final objects (retention deletion is disabled, handoff §7).
public sealed class UploadReconciler(BplDocsDbContext ctx, IFileStore store, TimeProvider clock)
{
    public async Task<ReconcileReport> RunAsync(TimeSpan quarantineMaxAge, CancellationToken ct)
    {
        var known = (await ctx.FileArtifacts.AsNoTracking().Select(f => new { f.Id, f.StorageKey, f.Status }).ToListAsync(ct));
        var knownKeys = known.Select(k => k.StorageKey).ToHashSet();

        var orphans = new List<string>();
        await foreach (var key in store.ListAsync("documents", ct))
            if (!knownKeys.Contains(key)) orphans.Add(key);

        var missing = new List<Guid>();
        foreach (var f in known.Where(k => k.Status == FileStatus.Ready))
            if (!await store.ExistsAsync(f.StorageKey, ct)) missing.Add(f.Id);

        var deleted = new List<string>();
        await foreach (var key in store.ListAsync("quarantine", ct))
        {
            if (store is LocalFileStore && QuarantineAge(key) < quarantineMaxAge) continue;
            await store.DeleteQuarantineAsync(key, ct);
            deleted.Add(key);
        }

        if (orphans.Count > 0 || missing.Count > 0)
        {
            AuditWriter.Record(ctx, null, "storage.reconcile_findings", null, Guid.NewGuid().ToString("N"),
                new { orphanCount = orphans.Count, missingReadyCount = missing.Count, missingFileIds = missing });
            await ctx.SaveChangesAsync(ct);
        }
        return new ReconcileReport(orphans, missing, deleted);

        TimeSpan QuarantineAge(string key) =>
            clock.GetUtcNow().UtcDateTime - File.GetLastWriteTimeUtc(Path.Combine(GetRoot(store), key));
    }

    private static string GetRoot(IFileStore store) =>
        (string)typeof(LocalFileStore).GetField("_root", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(store)!;
}
```
Refactor before committing: instead of reflection, add `Task<DateTimeOffset?> GetLastModifiedAsync(string key, CancellationToken ct)` to `IFileStore`, implement it in `LocalFileStore`, and use it here (removes the `is LocalFileStore` check and `GetRoot`). Update the test to keep passing.

- [ ] **Step 4: Run** — pass. **Step 5: Commit** `feat(uploads): storage reconciliation report and stale quarantine cleanup`

---

### Task 14: API host — configuration, dev authentication, OIDC slot, CSRF, current actor

**Files:**
- Create: `Api/Auth/{AuthSetup,DevAuthenticationHandler,CurrentActor}.cs`, `Api/Endpoints/{MeEndpoints,DevEndpoints}.cs`, `Api/Errors/Problems.cs`, `Infrastructure/Seeding/SyntheticData.cs`
- Modify: `Api/Program.cs`, `Api/appsettings.json`, `Api/appsettings.Development.json`
- Test: `Integration.Tests/Infrastructure/ApiFactory.cs`, `Api/AuthApiTests.cs`

Behaviour:
- `Development`: scheme `Dev` — cookie `bpl_dev_user=<userId>` set by `POST /api/v1/dev/login {"userId": "..."}`; `GET /api/v1/dev/users` lists synthetic users. These endpoints are **mapped only when `IsDevelopment()`**.
- Non-Development: cookie + OpenID Connect. If `Auth:Oidc:Authority`, `ClientId` or `ClientSecret` are missing, **startup throws** ("fail closed"). Users are matched by `(iss, sub)` only; unknown subjects get 403 (no auto-provisioning or email matching, handoff §7).
- Every request under `/api/v1` (except dev login) requires an authenticated user; `CurrentActor` loads the actor from DB per request; inactive or unknown user → 403 `{"type":"account_inactive"}`.
- CSRF: ASP.NET antiforgery; `GET /api/v1/antiforgery` sets `XSRF-TOKEN` cookie (readable by JS); all non-GET requests must send header `X-XSRF-TOKEN`.
- Errors: RFC 7807 ProblemDetails; document not found and not permitted both return the **same** 404 body.
- Responses carrying document data: `Cache-Control: no-store`.

- [ ] **Step 1: `ApiFactory.cs`**

```csharp
using BplDocs.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using System.Net.Http.Json;

namespace BplDocs.Integration.Tests.Infrastructure;

public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgresDatabase _db = new();
    public string StorageRoot { get; } = Path.Combine(Path.GetTempPath(), "bpldocs-api-" + Guid.NewGuid().ToString("N"));
    public string ConnectionString => _db.ConnectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration(c => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Main"] = _db.ConnectionString,
            ["Storage:Root"] = StorageRoot,
            ["Seed:Synthetic"] = "true",
        }));
    }

    public async ValueTask InitializeAsync() => await _db.InitializeAsync();
    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _db.DisposeAsync();
        if (Directory.Exists(StorageRoot)) Directory.Delete(StorageRoot, true);
    }

    /// Returns a client logged in as the synthetic user with the given key, with CSRF header set.
    public async Task<HttpClient> ClientAsAsync(string userKey)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var users = await client.GetFromJsonAsync<List<DevUser>>("/api/v1/dev/users");
        var user = users!.Single(u => u.Key == userKey);
        (await client.PostAsJsonAsync("/api/v1/dev/login", new { userId = user.Id })).EnsureSuccessStatusCode();
        var anti = await client.GetFromJsonAsync<Antiforgery>("/api/v1/antiforgery");
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", anti!.Token);
        return client;
    }

    public sealed record DevUser(Guid Id, string Key, string DisplayName, string RoleSummary);
    public sealed record Antiforgery(string Token);
}
```

- [ ] **Step 2: Failing tests** `Api/AuthApiTests.cs`

```csharp
using System.Net;
using System.Net.Http.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;

namespace BplDocs.Integration.Tests.Api;

public class AuthApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    [Fact] public async Task Anonymous_requests_are_rejected() =>
        (await api.CreateClient().GetAsync("/api/v1/me", TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

    [Fact] public async Task Me_returns_capabilities_for_md()
    {
        var c = await api.ClientAsAsync("md");
        var me = await c.GetFromJsonAsync<MeDto>("/api/v1/me", TestContext.Current.CancellationToken);
        me!.Capabilities.ShouldContain("ViewAllNoExclusions");
    }

    [Fact] public async Task Disabled_user_is_forbidden()
    {
        var c = await api.ClientAsAsync("disabled");
        (await c.GetAsync("/api/v1/me", TestContext.Current.CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact] public async Task Mutations_without_csrf_header_are_rejected()
    {
        var c = await api.ClientAsAsync("fin-admin");
        c.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        var r = await c.PostAsJsonAsync("/api/v1/saved-views", new { name = "x", query = new { } }, TestContext.Current.CancellationToken);
        r.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact] public void Production_without_oidc_config_fails_to_start()
    {
        var f = new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.UseEnvironment("Production").UseSetting("ConnectionStrings:Main", api.ConnectionString)
             .UseSetting("Storage:Root", Path.Combine(Path.GetTempPath(), "bpldocs-prod-check")));
        Should.Throw<Exception>(() => f.CreateClient()).Message.ShouldContain("OIDC");
    }

    public sealed record MeDto(Guid Id, string DisplayName, List<string> Capabilities, List<Guid> AdminDepartmentIds, List<Guid> MemberDepartmentIds);
}
```
(`saved-views` endpoint arrives in Task 17; until then this test fails with 404 — acceptable until Task 17; mark it `[Fact(Skip = "until Task 17")]` and remove the skip in Task 17.)

- [ ] **Step 3: Synthetic seed** `Infrastructure/Seeding/SyntheticData.cs` — idempotent; creates departments FIN/LEG/HR/ADM; roles md, vp, dept-admin, records-admin, tech-admin, employee (capabilities as in `Seed.cs` from Task 8); users with stable keys stored in `Subject` and `Issuer="dev"`:

| key (Subject) | Display | Role | Dept |
|---|---|---|---|
| md | Prasert W. (MD) | md | — |
| vp | Wipa K. (VP) | vp | — |
| vp-excluded | Kanya R. (VP) | vp | — |
| fin-admin | Nok T. | dept-admin | FIN |
| fin-admin-2 | Mai P. | dept-admin | FIN |
| creator | Pim S. | employee | FIN |
| employee | Krit W. | employee | FIN |
| legal-employee | Ploy R. | employee | LEG |
| auditor | Anan C. | employee + group "Internal audit" | LEG |
| records | Records admin | records-admin | — |
| tech | Tech admin | tech-admin | — |
| disabled | Former employee | employee (IsActive=false) | FIN |

Document types: memo (Internal memo / บันทึกข้อความ), report-monthly, report-audit, contract, policy. Names in both languages. All display names are synthetic.

- [ ] **Step 4: Implement auth and Program.cs**

`Auth/DevAuthenticationHandler.cs`
```csharp
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace BplDocs.Api.Auth;

/// DEVELOPMENT ONLY. Registered solely when IsDevelopment().
public sealed class DevAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> o, ILoggerFactory l, UrlEncoder e)
    : AuthenticationHandler<AuthenticationSchemeOptions>(o, l, e)
{
    public const string Scheme = "Dev";
    public const string Cookie = "bpl_dev_user";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.TryGetValue(Cookie, out var raw) || !Guid.TryParse(raw, out var userId))
            return Task.FromResult(AuthenticateResult.NoResult());
        var identity = new ClaimsIdentity([new Claim(AuthSetup.UserIdClaim, userId.ToString())], Scheme);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
    }
}
```

`Auth/AuthSetup.cs`
```csharp
using BplDocs.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace BplDocs.Api.Auth;

public static class AuthSetup
{
    public const string UserIdClaim = "bpl_uid";

    public static void AddBplAuthentication(this WebApplicationBuilder b)
    {
        if (b.Environment.IsDevelopment())
        {
            b.Services.AddAuthentication(DevAuthenticationHandler.Scheme)
                .AddScheme<AuthenticationSchemeOptions, DevAuthenticationHandler>(DevAuthenticationHandler.Scheme, _ => { });
        }
        else
        {
            var oidc = b.Configuration.GetSection("Auth:Oidc");
            if (string.IsNullOrWhiteSpace(oidc["Authority"]) || string.IsNullOrWhiteSpace(oidc["ClientId"]) || string.IsNullOrWhiteSpace(oidc["ClientSecret"]))
                throw new InvalidOperationException("OIDC is not configured (Auth:Oidc:Authority/ClientId/ClientSecret). Refusing to start.");
            b.Services.AddAuthentication(o => { o.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme; o.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme; })
                .AddCookie(o =>
                {
                    o.Cookie.HttpOnly = true; o.Cookie.SecurePolicy = CookieSecurePolicy.Always; o.Cookie.SameSite = SameSiteMode.Lax;
                    o.ExpireTimeSpan = TimeSpan.FromHours(8); o.SlidingExpiration = false;
                    o.Events.OnRedirectToLogin = ctx => { if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Response.StatusCode = 401; else ctx.Response.Redirect(ctx.RedirectUri); return Task.CompletedTask; };
                })
                .AddOpenIdConnect(o =>
                {
                    o.Authority = oidc["Authority"]; o.ClientId = oidc["ClientId"]; o.ClientSecret = oidc["ClientSecret"];
                    o.ResponseType = "code"; o.UsePkce = true; o.SaveTokens = false;
                    o.Events.OnTokenValidated = async ctx =>
                    {
                        var iss = ctx.Principal!.FindFirst("iss")?.Value ?? ""; var sub = ctx.Principal.FindFirst("sub")?.Value ?? "";
                        var db = ctx.HttpContext.RequestServices.GetRequiredService<BplDocsDbContext>();
                        var actor = await ActorLoader.LoadBySubjectAsync(db, iss, sub, ctx.HttpContext.RequestAborted);
                        if (actor is null) { ctx.Fail("Unknown account"); return; }          // no auto-link by email
                        ((System.Security.Claims.ClaimsIdentity)ctx.Principal.Identity!).AddClaim(new(UserIdClaim, actor.UserId.ToString()));
                    };
                });
        }
        b.Services.AddAuthorization();
        b.Services.AddAntiforgery(o => { o.HeaderName = "X-XSRF-TOKEN"; o.Cookie.Name = "bpl_af"; });
    }
}
```

`Auth/CurrentActor.cs`
```csharp
using BplDocs.Domain.Access;
using BplDocs.Infrastructure.Persistence;

namespace BplDocs.Api.Auth;

/// Scoped: resolves the actor once per request from the database.
public sealed class CurrentActor(IHttpContextAccessor http, BplDocsDbContext db)
{
    private Actor? _actor;
    public async Task<Actor?> GetAsync(CancellationToken ct)
    {
        if (_actor is not null) return _actor;
        var raw = http.HttpContext?.User.FindFirst(AuthSetup.UserIdClaim)?.Value;
        if (!Guid.TryParse(raw, out var id)) return null;
        _actor = await ActorLoader.LoadAsync(db, id, ct);
        return _actor;
    }
}
```

Endpoint filter used by every `/api/v1` group (put in `Auth/CurrentActor.cs`):
```csharp
public sealed class RequireActiveActorFilter(CurrentActor current) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var actor = await current.GetAsync(ctx.HttpContext.RequestAborted);
        if (actor is null || !actor.IsActive)
            return Results.Problem(statusCode: 403, type: "account_inactive", title: "Account is not active.");
        ctx.HttpContext.Items[typeof(Actor)] = actor;
        return await next(ctx);
    }
}
public static class ActorHttpExtensions
{
    public static Actor Actor(this HttpContext c) => (Actor)c.Items[typeof(Actor)]!;
    public static string CorrelationId(this HttpContext c) => c.TraceIdentifier;
}
```

CSRF filter (in `Auth/CurrentActor.cs`): for non-GET/HEAD requests call `IAntiforgery.ValidateRequestAsync`; on `AntiforgeryValidationException` return `Results.Problem(statusCode: 400, type: "csrf")`.

`Errors/Problems.cs`
```csharp
namespace BplDocs.Api.Errors;

public static class Problems
{
    /// Identical for "does not exist" and "not allowed" to prevent enumeration (handoff §9).
    public static IResult DocumentNotFound() => Results.Problem(statusCode: 404, type: "not_found", title: "Document not found.");
    public static IResult Forbidden(string type) => Results.Problem(statusCode: 403, type: type, title: "Not permitted.");
    public static IResult Conflict(string type, string title) => Results.Problem(statusCode: 409, type: type, title: title);
    public static IResult Invalid(string type, string title) => Results.Problem(statusCode: 422, type: type, title: title);
}
```

`Program.cs`
```csharp
using BplDocs.Api.Auth;
using BplDocs.Api.Endpoints;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Seeding;
using BplDocs.Infrastructure.Storage;
using BplDocs.Infrastructure.Uploads;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var cs = builder.Configuration.GetConnectionString("Main") ?? throw new InvalidOperationException("ConnectionStrings:Main missing");
builder.Services.AddDbContext<BplDocsDbContext>(o => o.UseNpgsql(cs).UseSnakeCaseNamingConvention());
builder.Services.AddSingleton<IFileStore>(new LocalFileStore(builder.Configuration["Storage:Root"] ?? throw new InvalidOperationException("Storage:Root missing")));
builder.Services.AddSingleton(new PdfInspector(builder.Configuration.GetValue("Uploads:MaxBytes", 25L * 1024 * 1024)));
if (builder.Environment.IsDevelopment()) builder.Services.AddSingleton<IMalwareScanner, DevSignatureScanner>();
else builder.Services.AddSingleton<IMalwareScanner, NotConfiguredScanner>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<UploadService>();
builder.Services.AddScoped<CurrentActor>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.AddBplAuthentication();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<BplDocsDbContext>();
    if (app.Environment.IsDevelopment()) await db.Database.MigrateAsync();
    if (app.Configuration.GetValue<bool>("Seed:Synthetic") && app.Environment.IsDevelopment()) await SyntheticData.EnsureAsync(db, CancellationToken.None);
}
app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();
app.MapOpenApi("/api/v1/openapi.json");
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));

var api = app.MapGroup("/api/v1");
api.MapGet("/antiforgery", (HttpContext c, Microsoft.AspNetCore.Antiforgery.IAntiforgery af) =>
    Results.Ok(new { token = af.GetAndStoreTokens(c).RequestToken }));
if (app.Environment.IsDevelopment()) api.MapDevEndpoints();

var secured = api.MapGroup("").RequireAuthorization().AddEndpointFilter<RequireActiveActorFilter>().AddEndpointFilter<CsrfFilter>();
secured.MapMeEndpoints();
// Later tasks: secured.MapDocumentEndpoints(); MapFileEndpoints(); MapAccessEndpoints(); MapExclusionRequestEndpoints(); MapAdminEndpoints(); MapSavedViewEndpoints();

app.Run();

public partial class Program;
```
Production migrations are applied by an explicit operator step (`dotnet ef database update` or a migration bundle), not on startup — record as D-008.

`appsettings.Development.json`
```json
{
  "ConnectionStrings": { "Main": "Host=localhost;Database=bpldocs_dev;Username=bpldocs;Password=bpldocs-dev-only" },
  "Storage": { "Root": "../../../.data/storage" },
  "Seed": { "Synthetic": true },
  "Logging": { "LogLevel": { "Default": "Information" } }
}
```
`appsettings.json` holds only non-secret defaults (`Uploads:MaxBytes`, logging); no connection string.

`Endpoints/MeEndpoints.cs`: `GET /me` → `{ id, displayName, capabilities: [names], adminDepartmentIds, memberDepartmentIds }`.
`Endpoints/DevEndpoints.cs`: `GET /dev/users` → `[{ id, key (=Subject), displayName, roleSummary }]` for issuer `dev`; `POST /dev/login {userId}` sets the cookie (HttpOnly, SameSite=Lax) and returns 204.

- [ ] **Step 5: Run** `dotnet test -nologo` — Expected: all pass except the skipped CSRF test.
- [ ] **Step 6: Commit** `feat(api): host, dev-only synthetic auth, fail-closed OIDC slot, CSRF and current actor`

---

### Task 15: Document API — register, list/search, detail, versions, confirm

**Files:** Create `Api/Endpoints/DocumentEndpoints.cs`, `Api/Contracts/DocumentContracts.cs`; Test `Api/DocumentApiTests.cs`, `Api/SearchApiTests.cs`

**Contract** (all under `/api/v1`, JSON camelCase):

| Method & path | Who | Behaviour |
|---|---|---|
| `POST /documents` multipart: `file` (PDF), `metadata` (JSON `RegisterDocumentRequest`), header `Idempotency-Key` | `CanRegisterIn(dept)` | 201 `{id, reference}`; replay → 200 same body; key reuse with other content → 409 `idempotency_key_reused`; rejected file → 422 `{type: "upload_rejected", reason}`; missing key → 400 |
| `GET /documents?q&departmentId&typeId&status&signatureMethod&classification&dateFrom&dateTo&ownerId&tag&provenance&page=1&pageSize=25&sort=documentDate_desc` | any active | `{ items: [DocumentListItem], total, page, pageSize }` — **always** `VisibleTo(actor)` first; `total` counts only visible; `q` matches title, reference, tags, and page text (ILIKE with trigram index); `items[].excerpt` = ±60 chars around the first text match (only computed for visible docs) |
| `GET /documents/{id}` | `CanView` | `DocumentDetail` incl. versions (number, createdAt, manifestSha256, files[{id, originalFilename, sizeBytes, sha256, pageCount, hasExtractableText}]), `permissions: {canManageAccess, canAddVersion, canConfirm, canRequestExclusion}` (presentation hints only); otherwise neutral 404 |
| `POST /documents/{id}/versions` multipart `file`, header `Idempotency-Key` | `CanAddVersion` | 201 `{versionId, number}` |
| `POST /documents/{id}/confirm` body `{classification, ownerId, expectedVersion}` | `CanConfirmRegistration`, status Draft | 200; status → Registered; audit `document.confirmed`; outbox `DocumentRegistrationConfirmed`; stale `expectedVersion` (xmin) → 409 `concurrency` |
| `GET /documents/{id}/activity` | `CanView` | audit events for the doc, newest first: `{occurredAt, actorDisplayName, eventType, summary}` |
| `GET /my/requests` | any | documents where `creatorId = me`, visible, newest first |
| `GET /my/actions` | any | Stage 1: drafts the actor can confirm (`CanConfirmRegistration`), plus pending exclusion requests on documents the actor can manage |

`RegisterDocumentRequest`: `{ title (1–300), description?, departmentId, typeId, documentDate? (yyyy-MM-dd), documentDateUnknown (bool), dueDate?, classification, signatureMethod, provenance, tags[] (≤20, each ≤40) }`. Rule: `documentDate` null requires `documentDateUnknown = true` (never silently unknown); imported provenance allows unknown; validation errors → 422 with `errors` dictionary.

- [ ] **Step 1: Failing tests** `Api/DocumentApiTests.cs` (helpers inside the file)

```csharp
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;

namespace BplDocs.Integration.Tests.Api;

public class DocumentApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    internal static async Task<HttpResponseMessage> RegisterAsync(HttpClient c, Guid deptId, Guid typeId, byte[] pdf, string key, string title = "Q4 travel budget reallocation")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(pdf); file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "q4.pdf");
        form.Add(JsonContent.Create(new { title, departmentId = deptId, typeId, documentDate = "2026-10-31", documentDateUnknown = false,
            classification = "Confidential", signatureMethod = "None", provenance = "Registered", tags = new[] { "budget" } }), "metadata");
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents") { Content = form };
        req.Headers.Add("Idempotency-Key", key);
        return await c.SendAsync(req);
    }

    internal static async Task<(Guid fin, Guid legal, Guid memo)> LookupsAsync(HttpClient c)
    {
        var depts = await c.GetFromJsonAsync<List<IdCode>>("/api/v1/departments");
        var types = await c.GetFromJsonAsync<List<IdKey>>("/api/v1/document-types");
        return (depts!.Single(d => d.Code == "FIN").Id, depts!.Single(d => d.Code == "LEG").Id, types!.Single(t => t.Key == "memo").Id);
    }
    internal sealed record IdCode(Guid Id, string Code);
    internal sealed record IdKey(Guid Id, string Key);
    internal sealed record Created(Guid Id, string Reference);
    internal sealed record Page(List<Item> Items, int Total);
    internal sealed record Item(Guid Id, string Reference, string Title, string? Excerpt);

    [Fact]
    public async Task Creator_registers_and_sees_document_unrelated_employee_gets_neutral_404()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var r = await RegisterAsync(creator, fin, memo, TestPdfs.WithText("hello"), "doc-api-1");
        r.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = await r.Content.ReadFromJsonAsync<Created>();
        (await creator.GetAsync($"/api/v1/documents/{created!.Id}")).StatusCode.ShouldBe(HttpStatusCode.OK);

        var stranger = await api.ClientAsAsync("employee");
        var denied = await stranger.GetAsync($"/api/v1/documents/{created.Id}");
        var missing = await stranger.GetAsync($"/api/v1/documents/{Guid.NewGuid()}");
        denied.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await denied.Content.ReadAsStringAsync()).Replace(denied.Headers.ToString(), "")
            .ShouldContain("\"type\":\"not_found\"");
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Cannot_register_into_department_without_membership()
    {
        var creator = await api.ClientAsAsync("creator");
        var (_, legal, memo) = await LookupsAsync(creator);
        (await RegisterAsync(creator, legal, memo, TestPdfs.WithText("x"), "doc-api-2")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Retry_with_same_key_returns_same_document()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var pdf = TestPdfs.WithText("retry");
        var a = await (await RegisterAsync(creator, fin, memo, pdf, "doc-api-3")).Content.ReadFromJsonAsync<Created>();
        var second = await RegisterAsync(creator, fin, memo, pdf, "doc-api-3");
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await second.Content.ReadFromJsonAsync<Created>())!.Id.ShouldBe(a!.Id);
    }

    [Fact]
    public async Task Rejected_upload_returns_422_with_reason()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var r = await RegisterAsync(creator, fin, memo, TestPdfs.NotAPdf, "doc-api-4");
        r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await r.Content.ReadAsStringAsync()).ShouldContain("not_pdf");
    }

    [Fact]
    public async Task Dept_admin_confirms_draft_with_concurrency_check()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var created = await (await RegisterAsync(creator, fin, memo, TestPdfs.WithText("c"), "doc-api-5")).Content.ReadFromJsonAsync<Created>();
        var admin = await api.ClientAsAsync("fin-admin");
        var detail = await admin.GetFromJsonAsync<DetailVersion>($"/api/v1/documents/{created!.Id}");
        (await admin.PostAsJsonAsync($"/api/v1/documents/{created.Id}/confirm", new { classification = "Confidential", ownerId = (Guid?)null, expectedVersion = detail!.ConcurrencyToken + 1 }))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await admin.PostAsJsonAsync($"/api/v1/documents/{created.Id}/confirm", new { classification = "Confidential", ownerId = (Guid?)null, expectedVersion = detail.ConcurrencyToken }))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        (await creator.PostAsJsonAsync($"/api/v1/documents/{created.Id}/confirm", new { classification = "Confidential", expectedVersion = 0 }))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
    internal sealed record DetailVersion(Guid Id, uint ConcurrencyToken, string Status);
}
```

`Api/SearchApiTests.cs`
```csharp
using System.Net.Http.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;

namespace BplDocs.Integration.Tests.Api;

public class SearchApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Search_finds_text_inside_pdf_and_returns_excerpt()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        await RegisterAsync(creator, fin, memo, TestPdfs.WithText("We propose to reallocate the remaining travel allowance to training."), "s-1", "Budget memo");
        var page = await creator.GetFromJsonAsync<Page>("/api/v1/documents?q=allowance");
        var hit = page!.Items.ShouldHaveSingleItem();
        hit.Excerpt!.ShouldContain("allowance");
    }

    [Fact]
    public async Task Counts_and_results_exclude_documents_the_actor_cannot_see()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        await RegisterAsync(creator, fin, memo, TestPdfs.WithText("zebra-unique-term"), "s-2", "Zebra memo");
        var stranger = await api.ClientAsAsync("employee");
        var page = await stranger.GetFromJsonAsync<Page>("/api/v1/documents?q=zebra");
        page!.Total.ShouldBe(0);
        page.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Thai_title_is_searchable_by_substring()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        await RegisterAsync(creator, fin, memo, TestPdfs.WithText("x"), "s-3", "ปรับงบประมาณค่าเดินทางไตรมาส 4");
        var page = await creator.GetFromJsonAsync<Page>("/api/v1/documents?q=" + Uri.EscapeDataString("ค่าเดินทาง"));
        page!.Items.ShouldContain(i => i.Title.Contains("ค่าเดินทาง"));
    }
}
```

- [ ] **Step 2: Run** — fail (404s).
- [ ] **Step 3: Implement** `DocumentEndpoints.cs` and `DocumentContracts.cs` per the contract table. Required implementation rules:
  - Build facts with `ctx.LoadFactsAsync(documentId, ct)` (never from a partially loaded entity), call `DocumentAccessPolicy`; null facts or any view failure → `Problems.DocumentNotFound()`.
  - List: `db.Documents.AsNoTracking().VisibleTo(actor)` **then** filters, then `CountAsync`, then page. Text query: `d.Title ILIKE %q% OR d.Reference ILIKE %q% OR d.Tags contains q OR EXISTS (page_text of any file of any version of d ILIKE %q%)`. Escape `%`, `_` and `\` in `q` and use `EF.Functions.ILike(x, pattern, "\\")`.
  - Excerpt: for returned items only, query the first matching `DocumentPageText` row, cut `max(0, idx-60) .. idx+len+60`, prefix/suffix `…`.
  - Upload size: configure `FormOptions.MultipartBodyLengthLimit` from `Uploads:MaxBytes`; read file into memory (`MaxBytes` ≤ 25 MB) — record D-009 "in-memory upload ≤25 MB; streaming upload when larger files are needed".
  - Map `UploadOutcome`: Created → 201, Replayed → 200, KeyConflict → 409, Rejected → 422.
  - Add `Cache-Control: no-store` on all document responses (endpoint filter on the group).
  - Also map `GET /departments` and `GET /document-types` here (read-only lookups, any active actor) returning `{id, code|key, nameEn, nameTh}`.
  - `ConcurrencyToken` in detail = `Document.Version` (xmin).
- [ ] **Step 4: Run** — pass. **Step 5: Commit** `feat(api): document registration, permission-filtered search, detail, versions and confirmation`

---

### Task 16: File download and preview endpoints

**Files:** Create `Api/Endpoints/FileEndpoints.cs`; Test `Api/DownloadApiTests.cs`

Contract: `GET /api/v1/documents/{id}/files/{fileId}` → `CanView` required; streams file with `Content-Type: application/pdf`, `Content-Disposition: attachment; filename*=UTF-8''<original>`, `Cache-Control: no-store`, `X-Content-Type-Options: nosniff`; writes audit `document.downloaded` (in its own transaction before streaming). `?disposition=inline` for the in-app preview (audit `document.previewed`). Verifies on read that file `Status == Ready`; never returns storage keys.

- [ ] **Step 1: Failing tests**

```csharp
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;

namespace BplDocs.Integration.Tests.Api;

public class DownloadApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private sealed record Detail(Guid Id, List<V> Versions);
    private sealed record V(int Number, List<F> Files);
    private sealed record F(Guid Id, string Sha256);

    [Fact]
    public async Task Allowed_user_downloads_exact_bytes_with_no_store_and_audit()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var pdf = TestPdfs.WithText("download me");
        var created = await (await RegisterAsync(creator, fin, memo, pdf, "dl-1")).Content.ReadFromJsonAsync<Created>();
        var detail = await creator.GetFromJsonAsync<Detail>($"/api/v1/documents/{created!.Id}");
        var file = detail!.Versions.Single().Files.Single();

        var r = await creator.GetAsync($"/api/v1/documents/{created.Id}/files/{file.Id}");
        r.StatusCode.ShouldBe(HttpStatusCode.OK);
        r.Headers.CacheControl!.NoStore.ShouldBeTrue();
        var bytes = await r.Content.ReadAsByteArrayAsync();
        Convert.ToHexStringLower(SHA256.HashData(bytes)).ShouldBe(file.Sha256);

        var activity = await creator.GetStringAsync($"/api/v1/documents/{created.Id}/activity");
        activity.ShouldContain("document.downloaded");
    }

    [Fact]
    public async Task Stranger_gets_404_for_file_url()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var created = await (await RegisterAsync(creator, fin, memo, TestPdfs.WithText("x"), "dl-2")).Content.ReadFromJsonAsync<Created>();
        var detail = await creator.GetFromJsonAsync<Detail>($"/api/v1/documents/{created!.Id}");
        var stranger = await api.ClientAsAsync("employee");
        (await stranger.GetAsync($"/api/v1/documents/{created.Id}/files/{detail!.Versions[0].Files[0].Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
```

- [ ] **Step 2–4:** run (fail) → implement → run (pass).
- [ ] **Step 5: Commit** `feat(api): authorized, audited, non-cacheable file download and preview`

---

### Task 17: Access management, exclusion requests, effective viewers, saved views

**Files:** Create `Api/Endpoints/{AccessEndpoints,ExclusionRequestEndpoints,SavedViewEndpoints}.cs`; Test `Api/AccessApiTests.cs`; remove the `Skip` in `AuthApiTests` CSRF test.

Contract:

| Endpoint | Who | Behaviour |
|---|---|---|
| `GET /documents/{id}/access` | `CanView` | `{ policy: [{kind:"md"|"vp"|"deptAdmins"|"creator"|"signatories", label, count}], grants: [entry], exclusions: [entry], canManage }` — entries `{id, principalKind, principalId, displayName, reason, createdBy, createdAt}` (active only) |
| `POST /documents/{id}/access` `{principalKind, principalId, effect, reason}` | `CanManageAccess` | 201; audit summary includes `selfGrant: true` when a Grant targets the actor (or a role/group the actor holds); exclusion requires `reason`; excluding a principal that has `ViewAllNoExclusions` (MD user or MD role) → 409 `md_cannot_be_excluded`; duplicate active entry → 409 `duplicate`; audit `access.granted`/`access.excluded`; outbox `AccessChanged` |
| `DELETE /documents/{id}/access/{entryId}` | `CanManageAccess` | sets `RevokedAt/RevokedBy` (never hard-deletes); audit `access.revoked` |
| `GET /documents/{id}/access/effective` | `CanManageAccess` | `{ count, people: [{userId, displayName, via}] }` — iterate all active users, apply `CanView` with facts; `via` = first matching rule name |
| `POST /documents/{id}/exclusion-requests` `{targetUserId, reason}` | `CanRequestExclusion` | 201; audit `exclusion.requested` |
| `GET /documents/{id}/exclusion-requests` | `CanManageAccess` or requester | list |
| `POST /exclusion-requests/{rid}/apply` · `/decline {note}` | `CanManageAccess` on its document | apply creates the exclusion entry (same rules as POST access) in the same transaction; status updated; audit `exclusion.applied`/`exclusion.declined` |
| `GET/POST/DELETE /saved-views` | owner only | `{id, name, query}`; max 30 per user |

Principal lookup endpoint for pickers: `GET /principals?q=` → users (active), roles, groups matching name (any active actor; returns display names only — no document data).

- [ ] **Step 1: Failing tests** `Api/AccessApiTests.cs`

```csharp
using System.Net;
using System.Net.Http.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;

namespace BplDocs.Integration.Tests.Api;

public class AccessApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private sealed record Principal(Guid Id, string Kind, string DisplayName, string? Key);

    private async Task<Guid> UserIdAsync(HttpClient c, string key) =>
        (await c.GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users"))!.Single(u => u.Key == key).Id;

    private async Task<Guid> NewDocAsync(string key)
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        return (await (await RegisterAsync(creator, fin, memo, TestPdfs.WithText("acc"), key)).Content.ReadFromJsonAsync<Created>())!.Id;
    }

    [Fact]
    public async Task Excluded_vp_loses_access_on_every_surface_md_keeps_it()
    {
        var docId = await NewDocAsync("acc-1");
        var admin = await api.ClientAsAsync("fin-admin");
        var vpX = await UserIdAsync(admin, "vp-excluded");
        (await admin.PostAsJsonAsync($"/api/v1/documents/{docId}/access", new { principalKind = "User", principalId = vpX, effect = "Exclude", reason = "conflict of interest" }))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

        var vp = await api.ClientAsAsync("vp-excluded");
        (await vp.GetAsync($"/api/v1/documents/{docId}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await vp.GetFromJsonAsync<Page>("/api/v1/documents?q=acc"))!.Items.ShouldNotContain(i => i.Id == docId);
        (await vp.GetAsync($"/api/v1/documents/{docId}/activity")).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var md = await api.ClientAsAsync("md");
        (await md.GetAsync($"/api/v1/documents/{docId}")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var otherVp = await api.ClientAsAsync("vp");
        (await otherVp.GetAsync($"/api/v1/documents/{docId}")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Md_cannot_be_excluded()
    {
        var docId = await NewDocAsync("acc-2");
        var admin = await api.ClientAsAsync("fin-admin");
        var md = await UserIdAsync(admin, "md");
        (await admin.PostAsJsonAsync($"/api/v1/documents/{docId}/access", new { principalKind = "User", principalId = md, effect = "Exclude", reason = "x" }))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Creator_cannot_exclude_directly_but_can_request_and_admin_applies()
    {
        var docId = await NewDocAsync("acc-3");
        var creator = await api.ClientAsAsync("creator");
        var target = await UserIdAsync(creator, "vp");
        (await creator.PostAsJsonAsync($"/api/v1/documents/{docId}/access", new { principalKind = "User", principalId = target, effect = "Exclude", reason = "r" }))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var req = await creator.PostAsJsonAsync($"/api/v1/documents/{docId}/exclusion-requests", new { targetUserId = target, reason = "supplier related" });
        req.StatusCode.ShouldBe(HttpStatusCode.Created);
        var rid = (await req.Content.ReadFromJsonAsync<IdOnly>())!.Id;

        var admin = await api.ClientAsAsync("fin-admin");
        (await admin.PostAsync($"/api/v1/exclusion-requests/{rid}/apply", null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var vp = await api.ClientAsAsync("vp");
        (await vp.GetAsync($"/api/v1/documents/{docId}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Revoking_restores_access_and_history_is_kept()
    {
        var docId = await NewDocAsync("acc-4");
        var admin = await api.ClientAsAsync("fin-admin");
        var vpId = await UserIdAsync(admin, "vp");
        var entry = await (await admin.PostAsJsonAsync($"/api/v1/documents/{docId}/access", new { principalKind = "User", principalId = vpId, effect = "Exclude", reason = "temp" })).Content.ReadFromJsonAsync<IdOnly>();
        (await admin.DeleteAsync($"/api/v1/documents/{docId}/access/{entry!.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var vp = await api.ClientAsAsync("vp");
        (await vp.GetAsync($"/api/v1/documents/{docId}")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var activity = await admin.GetStringAsync($"/api/v1/documents/{docId}/activity");
        activity.ShouldContain("access.excluded"); activity.ShouldContain("access.revoked");
    }

    [Fact]
    public async Task Group_grant_lets_auditor_in_and_effective_viewers_lists_them()
    {
        var docId = await NewDocAsync("acc-5");
        var admin = await api.ClientAsAsync("fin-admin");
        var groups = await admin.GetFromJsonAsync<List<Principal>>("/api/v1/principals?q=audit");
        var g = groups!.First(p => p.Kind == "Group");
        (await admin.PostAsJsonAsync($"/api/v1/documents/{docId}/access", new { principalKind = "Group", principalId = g.Id, effect = "Grant", reason = (string?)null }))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        var auditor = await api.ClientAsAsync("auditor");
        (await auditor.GetAsync($"/api/v1/documents/{docId}")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var eff = await admin.GetStringAsync($"/api/v1/documents/{docId}/access/effective");
        eff.ShouldContain("Anan C.");
        eff.ShouldNotContain("Tech admin");
    }

    private sealed record IdOnly(Guid Id);
}
```

- [ ] **Step 2–4:** run (fail) → implement → run (pass). Un-skip the CSRF test in `AuthApiTests` and run it.
- [ ] **Step 5: Commit** `feat(api): access grants/exclusions, exclusion requests, effective viewers, saved views`

---

### Task 18: Admin API — departments, roles, memberships, document types

**Files:** Create `Api/Endpoints/AdminEndpoints.cs`; Test `Api/AdminApiTests.cs`

Contract (all audited as `admin.*` events; all require `RecordsAdministration` except where noted):
- `GET /admin/departments`, `POST /admin/departments {code, nameEn, nameTh}`, `PUT /admin/departments/{id}`.
- `GET /admin/roles` → roles with capabilities and member counts; `PUT /admin/roles/{id} {nameEn, nameTh, isEnabled}` (capabilities are not editable through the API in Stage 1 — record D-010).
- `GET /admin/memberships?userId=`; `POST /admin/memberships {userId, roleId, departmentId?}`; `DELETE /admin/memberships/{id}` (hard delete allowed — membership history is kept in the audit log with before/after).
  - Assigning a role with `IsRestricted = true` (MD) requires `AssignRestrictedRoles`; otherwise 403 `restricted_role`.
  - A department admin (`AdministerDepartment` in dept X) may add/remove **employee** memberships in dept X only.
- `GET /admin/document-types`, `POST`, `PUT /admin/document-types/{id} {nameEn, nameTh, electronicSigningEligible, storedSignatureAllowed, defaultClassification}`.
- `GET /admin/users?q=` → `{id, displayName, isActive, memberships}`; `PUT /admin/users/{id}/active {isActive}` requires `SystemAdministration` or `RecordsAdministration`.

- [ ] **Step 1: Failing tests**

```csharp
using System.Net;
using System.Net.Http.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;

namespace BplDocs.Integration.Tests.Api;

public class AdminApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private sealed record RoleDto(Guid Id, string Key, bool IsRestricted);

    [Fact]
    public async Task Only_records_admin_with_restricted_capability_can_assign_md()
    {
        var records = await api.ClientAsAsync("records");
        var roles = await records.GetFromJsonAsync<List<RoleDto>>("/api/v1/admin/roles");
        var md = roles!.Single(r => r.Key == "md");
        var users = await records.GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users");
        var target = users!.Single(u => u.Key == "employee").Id;
        (await records.PostAsJsonAsync("/api/v1/admin/memberships", new { userId = target, roleId = md.Id, departmentId = (Guid?)null }))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

        var finAdmin = await api.ClientAsAsync("fin-admin");
        (await finAdmin.PostAsJsonAsync("/api/v1/admin/memberships", new { userId = target, roleId = md.Id, departmentId = (Guid?)null }))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var activity = await records.GetStringAsync("/api/v1/admin/audit?type=admin.membership_added");
        activity.ShouldContain(target.ToString());
    }

    [Fact]
    public async Task Tech_admin_cannot_change_document_types_or_see_documents()
    {
        var tech = await api.ClientAsAsync("tech");
        (await tech.GetAsync("/api/v1/admin/document-types")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var page = await tech.GetFromJsonAsync<DocumentApiTests.Page>("/api/v1/documents");
        page!.Total.ShouldBe(0);
    }

    [Fact]
    public async Task Disabling_a_user_takes_effect_on_their_next_request()
    {
        var victim = await api.ClientAsAsync("legal-employee");
        (await victim.GetAsync("/api/v1/me")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var records = await api.ClientAsAsync("records");
        var id = (await records.GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users"))!.Single(u => u.Key == "legal-employee").Id;
        (await records.PutAsJsonAsync($"/api/v1/admin/users/{id}/active", new { isActive = false })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await victim.GetAsync("/api/v1/me")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
```
Add `GET /admin/audit?type=&page=` (RecordsAdministration) returning admin events only (no document events).

- [ ] **Step 2–4:** run (fail) → implement → run (pass).
- [ ] **Step 5: Commit** `feat(api): admin endpoints for departments, roles, memberships, document types, users`

---

### Task 19: Stage 1 acceptance gate test

**Files:** Test `Api/Stage1GateTests.cs`

Handoff Stage 1 gate: *an admin registers a PDF; an allowed user finds and downloads it; an excluded VP cannot discover it through any surface; the MD can view it.* (Restore part is Task 24.)

- [ ] **Step 1: Write test**

```csharp
using System.Net;
using System.Net.Http.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;

namespace BplDocs.Integration.Tests.Api;

public class Stage1GateTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private sealed record Detail(Guid Id, List<V> Versions);
    private sealed record V(List<F> Files);
    private sealed record F(Guid Id);

    [Fact]
    public async Task Stage1_gate()
    {
        var admin = await api.ClientAsAsync("fin-admin");
        var (fin, _, memo) = await LookupsAsync(admin);
        var created = await (await RegisterAsync(admin, fin, memo, TestPdfs.WithText("gate-term inside"), "gate-1", "Gate document")).Content.ReadFromJsonAsync<Created>();
        var users = await admin.GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users");
        var vpX = users!.Single(u => u.Key == "vp-excluded").Id;
        var employee = users.Single(u => u.Key == "employee").Id;
        (await admin.PostAsJsonAsync($"/api/v1/documents/{created!.Id}/access", new { principalKind = "User", principalId = employee, effect = "Grant", reason = (string?)null })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/v1/documents/{created.Id}/access", new { principalKind = "User", principalId = vpX, effect = "Exclude", reason = "gate" })).EnsureSuccessStatusCode();
        var detail = await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{created.Id}");
        var fileUrl = $"/api/v1/documents/{created.Id}/files/{detail!.Versions[0].Files[0].Id}";

        // allowed user finds and downloads
        var allowed = await api.ClientAsAsync("employee");
        (await allowed.GetFromJsonAsync<Page>("/api/v1/documents?q=gate-term"))!.Items.ShouldContain(i => i.Id == created.Id);
        (await allowed.GetAsync(fileUrl)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // excluded VP: every surface
        var vp = await api.ClientAsAsync("vp-excluded");
        var list = await vp.GetFromJsonAsync<Page>("/api/v1/documents?q=gate");
        list!.Items.ShouldNotContain(i => i.Id == created.Id);
        (await vp.GetFromJsonAsync<Page>("/api/v1/documents?q=" + created.Reference))!.Total.ShouldBe(0);
        foreach (var url in new[] { $"/api/v1/documents/{created.Id}", fileUrl, fileUrl + "?disposition=inline",
                     $"/api/v1/documents/{created.Id}/activity", $"/api/v1/documents/{created.Id}/access" })
            (await vp.GetAsync(url)).StatusCode.ShouldBe(HttpStatusCode.NotFound, url);
        (await vp.GetStringAsync("/api/v1/my/actions")).ShouldNotContain(created.Reference);

        // MD sees it
        var md = await api.ClientAsAsync("md");
        (await md.GetAsync($"/api/v1/documents/{created.Id}")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await md.GetAsync(fileUrl)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
```

- [ ] **Step 2: Run** — Expected PASS (all endpoints exist). If it fails, fix the endpoint, not the test.
- [ ] **Step 3: Commit** `test: Stage 1 acceptance gate (register, find, download, exclusion, MD)`

---

## STAGE 1 — Frontend

### Task 20: Frontend scaffold, tokens, fonts, i18n

**Files:** Create everything under `frontend/` listed in File structure for this task: `package.json`, configs, `src/main.tsx`, `src/styles/*`, `src/i18n/*`, `src/test/setup.ts`, `public/brand/*`.

- [ ] **Step 1: Scaffold**

```bash
cd /home/user/esignBPL
npm create vite@latest frontend -- --template react-ts
cd frontend
npm install react-router-dom @tanstack/react-query i18next react-i18next lucide-react @fontsource/inter @fontsource/sarabun @fontsource-variable/noto-sans-thai
npm install -D vitest @testing-library/react @testing-library/user-event @testing-library/jest-dom jsdom @playwright/test
```
Commit `package-lock.json`. Copy brand PNGs from the design scratch folder (`/tmp/claude-0/-home-user-esignBPL/db4d86b0-61e2-5397-817e-5b850e17c29f/scratchpad/brand/bpl-*.png`) to `frontend/public/brand/`. If that folder no longer exists, re-extract from the brand guideline PDF is not possible in a fresh session — use a text wordmark "BPL" and record D-011.

- [ ] **Step 2: `vite.config.ts`**

```ts
import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

export default defineConfig({
  plugins: [react()],
  server: { port: 5173, proxy: { '/api': 'http://localhost:5080', '/healthz': 'http://localhost:5080' } },
  test: { environment: 'jsdom', setupFiles: ['./src/test/setup.ts'], include: ['src/**/*.test.{ts,tsx}'] },
})
```
(`/// <reference types="vitest/config" />` at top if the `test` key fails type-checking.) Add scripts: `"test": "vitest run"`, `"e2e": "playwright test"`, `"typecheck": "tsc -b --noEmit"`. `src/test/setup.ts`: `import '@testing-library/jest-dom/vitest'`.

- [ ] **Step 3: `src/styles/tokens.css`** — values from UI spec §3

```css
:root {
  --bpl-black-grey: #201B18; --bpl-grey: #A3A0A1; --bpl-snow: #F2F2F2;
  --bpl-deep-red: #59091E; --bpl-blood-red: #C7233E; --bpl-light-red: #EE2645;
  --ui-text-2: #5F5A5B; --ui-divider: #E6E3E3; --ui-border: #D9D6D6; --ui-sidebar-active: #3A3431; --ui-surface: #FFFFFF;
  --st-neutral-fg: #5F5A5B; --st-neutral-bg: #EDEBEB;
  --st-progress-fg: #1F5FAD; --st-progress-bg: #E8F0FA;
  --st-warn-fg: #8A4B00; --st-warn-bg: #FBEFDF;
  --st-done-fg: #1E6B3A; --st-done-bg: #E6F2EA;
  --st-reject-fg: #59091E; --st-reject-bg: #F6E6EA;
  --font-heading: 'Inter', 'Noto Sans Thai Variable', sans-serif;
  --font-body: 'Sarabun', sans-serif;
  --font-num: 'Inter', sans-serif;
  --radius-control: 8px; --radius-card: 12px; --tap: 44px;
}
```
`src/styles/base.css`: `body { margin:0; background: var(--bpl-snow); color: var(--bpl-black-grey); font-family: var(--font-body); font-size: 15px; line-height: 1.5 }`, `:lang(th) body { font-size: 16px }`, headings use `--font-heading` with `font-stretch: 87.5%`, visible focus ring `:focus-visible { outline: 3px solid var(--bpl-blood-red); outline-offset: 2px }`, `.num { font-family: var(--font-num); font-variant-numeric: tabular-nums }`, `.vh` visually-hidden utility. Import fonts in `main.tsx`: `@fontsource/inter/{400,600,700}.css`, `@fontsource/sarabun/{400,500,600}.css`, `@fontsource-variable/noto-sans-thai/wdth.css` (if the `wdth` entry does not exist, use `index.css` and record that the condensed width may be unavailable).

- [ ] **Step 4: i18n failing test** `src/i18n/format.test.ts`

```ts
import { describe, expect, it } from 'vitest'
import { formatDate, formatDateTime } from './format'

describe('date formatting', () => {
  it('uses Buddhist era in Thai', () => {
    expect(formatDate('2026-11-05', 'th')).toBe('5 พ.ย. 2569')
  })
  it('uses day month year in English', () => {
    expect(formatDate('2026-11-05', 'en')).toBe('5 Nov 2026')
  })
  it('renders unknown dates explicitly', () => {
    expect(formatDate(null, 'en')).toBe('Unknown')
    expect(formatDate(null, 'th')).toBe('ไม่ทราบ')
  })
  it('shows server UTC instants in Bangkok time', () => {
    expect(formatDateTime('2026-11-03T07:32:08Z', 'en')).toBe('3 Nov 2026, 14:32 ICT')
    expect(formatDateTime('2026-11-03T07:32:08Z', 'th')).toBe('3 พ.ย. 2569 14:32 น.')
  })
})
```

- [ ] **Step 5: Run** `npm test` — fail. **Step 6: Implement** `src/i18n/format.ts`

```ts
export type Lang = 'th' | 'en'
const TZ = 'Asia/Bangkok'

export function formatDate(iso: string | null | undefined, lang: Lang): string {
  if (!iso) return lang === 'th' ? 'ไม่ทราบ' : 'Unknown'
  const [y, m, d] = iso.slice(0, 10).split('-').map(Number)
  const date = new Date(Date.UTC(y, m - 1, d, 12))
  return lang === 'th'
    ? new Intl.DateTimeFormat('th-TH-u-ca-buddhist', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' }).format(date)
    : new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' }).format(date)
}

export function formatDateTime(iso: string, lang: Lang): string {
  const d = new Date(iso)
  const day = new Intl.DateTimeFormat(lang === 'th' ? 'th-TH-u-ca-buddhist' : 'en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: TZ }).format(d)
  const time = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit', hour12: false, timeZone: TZ }).format(d)
  return lang === 'th' ? `${day} ${time} น.` : `${day}, ${time} ICT`
}
```
If Node's ICU outputs `พ.ศ. 2569` (era label) for Thai, strip `/\s?พ\.ศ\.\s?/` and adjust; the test is the contract.

`src/i18n/index.ts`: i18next with `en.json` / `th.json` resources, `lng` from `localStorage['bpl.lang']` (try/catch) falling back to `th`, sets `document.documentElement.lang` on change. Seed keys used by later tasks (nav.myActions, nav.myRequests, nav.register, nav.admin, actions.registerDocument, register.searchPlaceholder, status.Draft, status.Registered, status.Cancelled, classification.*, provenance.*, common.unknown, access.title "Who can access this document?" / "ใครเข้าถึงเอกสารนี้ได้บ้าง", etc.). Every visible string in later tasks MUST come from these files; add keys as needed in both languages.

- [ ] **Step 7: Run** `npm test && npm run typecheck && npm run build` — pass.
- [ ] **Step 8: Commit** `feat(frontend): scaffold with BPL tokens, self-hosted fonts, TH/EN i18n and date formats`

---

### Task 21: API client, app shell, navigation, dev user switcher, My actions / My requests

**Files:** `src/api/{client,types,hooks}.ts`, `src/components/{AppShell,Sidebar,BottomTabs,LanguageToggle,StatusChip,TypeChip,EmptyState,DevUserSwitcher}.tsx`, `src/pages/{MyActionsPage,MyRequestsPage,NotFoundPage}.tsx`, `src/App.tsx`, `src/routes.tsx`; tests `src/components/StatusChip.test.tsx`, `src/components/AppShell.test.tsx`

- [ ] **Step 1: Failing tests**

`StatusChip.test.tsx`
```tsx
import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import '../i18n'
import { StatusChip } from './StatusChip'

describe('StatusChip', () => {
  it('always renders a text label and an icon', () => {
    render(<StatusChip status="Draft" />)
    const chip = screen.getByText(/draft|ฉบับร่าง/i)
    expect(chip.closest('[data-status]')?.querySelector('svg')).not.toBeNull()
  })
})
```

`AppShell.test.tsx`
```tsx
import { render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { describe, expect, it } from 'vitest'
import '../i18n'
import { AppShell } from './AppShell'

const base = { id: 'u', displayName: 'Nok T.', adminDepartmentIds: [], memberDepartmentIds: [] }

describe('AppShell navigation', () => {
  it('hides admin settings without an admin capability', () => {
    render(<MemoryRouter><AppShell me={{ ...base, capabilities: [] }}><div /></AppShell></MemoryRouter>)
    expect(screen.queryByRole('link', { name: /admin settings|ตั้งค่าผู้ดูแล/i })).toBeNull()
  })
  it('shows admin settings for records administrators', () => {
    render(<MemoryRouter><AppShell me={{ ...base, capabilities: ['RecordsAdministration'] }}><div /></AppShell></MemoryRouter>)
    expect(screen.getAllByRole('link', { name: /admin settings|ตั้งค่าผู้ดูแล/i }).length).toBeGreaterThan(0)
  })
})
```

- [ ] **Step 2: Run** — fail. **Step 3: Implement**

`src/api/client.ts`
```ts
let xsrf: string | null = null

async function ensureXsrf(): Promise<string> {
  if (xsrf) return xsrf
  const r = await fetch('/api/v1/antiforgery', { credentials: 'same-origin' })
  xsrf = (await r.json()).token as string
  return xsrf
}

export class ApiError extends Error {
  constructor(public status: number, public type: string, public body: unknown) { super(type) }
}

export async function api<T>(path: string, init: RequestInit = {}): Promise<T> {
  const method = (init.method ?? 'GET').toUpperCase()
  const headers = new Headers(init.headers)
  if (method !== 'GET' && method !== 'HEAD') headers.set('X-XSRF-TOKEN', await ensureXsrf())
  if (init.body && !(init.body instanceof FormData) && !headers.has('Content-Type')) headers.set('Content-Type', 'application/json')
  const r = await fetch(`/api/v1${path}`, { ...init, headers, credentials: 'same-origin' })
  if (r.status === 204) return undefined as T
  const body = r.headers.get('content-type')?.includes('json') ? await r.json() : await r.text()
  if (!r.ok) throw new ApiError(r.status, (body as { type?: string })?.type ?? String(r.status), body)
  return body as T
}

export const newIdempotencyKey = () => crypto.randomUUID()
```
`src/api/types.ts`: TypeScript types mirroring every contract record from Tasks 14–18 (`Me`, `DocumentListItem`, `DocumentPage`, `DocumentDetail`, `VersionDto`, `FileDto`, `AccessView`, `AccessEntryDto`, `EffectiveViewers`, `Principal`, `ExclusionRequestDto`, `SavedViewDto`, `Department`, `DocumentTypeDto`, `RoleDto`, `MembershipDto`, `ActivityItem`). `src/api/hooks.ts`: TanStack Query hooks (`useMe`, `useDocuments(filter)`, `useDocument(id)`, `useActivity(id)`, `useAccess(id)`, `useMyActions`, `useMyRequests`, `useLookups`) and mutations; on mutation success invalidate the affected keys.

Components, following the mockups (canvas frames 1A/1B) and UI spec §2–§5:
- `AppShell`: ≥768px left `Sidebar` (dark, white mark from `/brand/bpl-mark-white.png`, nav links with `aria-current`, `LanguageToggle`, user block, `DevUserSwitcher` only when `import.meta.env.DEV`); <768px header + `BottomTabs`. Admin link only when `capabilities` include `RecordsAdministration` or `adminDepartmentIds.length > 0`.
- `StatusChip`: maps status → token pair + Lucide icon + i18n label, `data-status` attribute.
- `DevUserSwitcher`: `GET /dev/users`, select → `POST /dev/login` → reload. Labelled "Development only".
- `MyActionsPage`: Stage 1 tabs "To confirm" (drafts) and "Exclusion requests"; rows link to detail; `EmptyState` when none.
- `MyRequestsPage`: creator's documents with status chip, reference, department, created date.
- Routes: `/` → MyActions, `/requests`, `/register`, `/register/new`, `/documents/:id`, `/admin/*`, `*` → NotFound. Unknown/forbidden document → the same NotFound page (mirrors API).

- [ ] **Step 4: Run** `npm test && npm run typecheck` — pass.
- [ ] **Step 5: Commit** `feat(frontend): API client with CSRF, role-adaptive shell, my actions and my requests`

---

### Task 22: Register, Register document, Document detail with Access panel, Admin

**Files:** `src/pages/{RegisterPage,RegisterDocumentPage,DocumentDetailPage,AccessPanel,AdminPage}.tsx`; tests `src/pages/RegisterDocumentPage.test.tsx`, `src/pages/AccessPanel.test.tsx`

- [ ] **Step 1: Failing tests**

`RegisterDocumentPage.test.tsx`
```tsx
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { describe, expect, it, vi, beforeEach } from 'vitest'
import '../i18n'
import { RegisterDocumentPage } from './RegisterDocumentPage'

beforeEach(() => {
  vi.stubGlobal('fetch', vi.fn(async (url: string) => {
    if (url.endsWith('/departments')) return new Response(JSON.stringify([{ id: 'd1', code: 'FIN', nameEn: 'Finance', nameTh: 'การเงิน' }]), { headers: { 'content-type': 'application/json' } })
    if (url.endsWith('/document-types')) return new Response(JSON.stringify([{ id: 't1', key: 'memo', nameEn: 'Internal memo', nameTh: 'บันทึกข้อความ' }]), { headers: { 'content-type': 'application/json' } })
    return new Response('{}', { headers: { 'content-type': 'application/json' } })
  }))
})

const wrap = (ui: React.ReactNode) => render(<QueryClientProvider client={new QueryClient()}><MemoryRouter>{ui}</MemoryRouter></QueryClientProvider>)

describe('RegisterDocumentPage', () => {
  it('requires an explicit choice when the document date is unknown', async () => {
    wrap(<RegisterDocumentPage />)
    await userEvent.click(await screen.findByRole('button', { name: /submit|ส่ง/i }))
    expect(await screen.findByText(/document date is required|ต้องระบุวันที่/i)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('checkbox', { name: /date is unknown|ไม่ทราบวันที่/i }))
    expect(screen.queryByText(/document date is required|ต้องระบุวันที่/i)).toBeNull()
  })
  it('states that classification does not change access', async () => {
    wrap(<RegisterDocumentPage />)
    expect(await screen.findByText(/does not change who can access|ไม่ได้เปลี่ยนสิทธิ์การเข้าถึง/i)).toBeInTheDocument()
  })
})
```

`AccessPanel.test.tsx`
```tsx
import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import '../i18n'
import { AccessPanelView } from './AccessPanel'

const view = {
  policy: [{ kind: 'md', label: 'MD', count: 1 }, { kind: 'vp', label: 'All VPs', count: 6 }],
  grants: [], exclusions: [{ id: 'e1', principalKind: 'User', principalId: 'u', displayName: 'Kanya R.', reason: 'conflict of interest', createdBy: 'Nok T.', createdAt: '2026-11-02T09:20:03Z' }],
  canManage: false,
}

describe('AccessPanelView', () => {
  it('shows exclusions with reason and hides manage controls when not permitted', () => {
    render(<AccessPanelView view={view} />)
    expect(screen.getByText(/Kanya R\./)).toBeInTheDocument()
    expect(screen.getByText(/conflict of interest/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /remove|ลบ/i })).toBeNull()
    expect(screen.getByText(/always|เสมอ/i)).toBeInTheDocument()
  })
})
```

- [ ] **Step 2: Run** — fail. **Step 3: Implement** following canvas frames 3A/3B/3C/2A/4D and UI spec §4:
  - `RegisterPage`: search input (debounced 300ms, `q`), saved-view chips (`/saved-views`) + "Save current view", filter buttons (department, type, status, classification, provenance, date range), table ≥768px with columns Reference · Title (+excerpt with `<mark>` built from text nodes, **never** `dangerouslySetInnerHTML`) · Type · Department · Document date (Unknown italic) · Status; cards <768px; footer "Showing a–b of n documents you can access"; Previous/Next.
  - `RegisterDocumentPage`: sections 1 File (PDF only input `accept="application/pdf"`, client size check, shows server checks returned after upload), 2 Details (title, department limited to the user's member/admin departments, type, document date + "Date is unknown" checkbox, due date, classification radios with the "does not change access" note, description, tags), 3 Signing method — Stage 1 shows only "Not decided yet" / "Already signed (historical import)" and a note that physical and electronic workflows arrive later, 4 Access summary + "Request an exclusion" (opens a small form posting to `/exclusion-requests` after creation). Submit sends multipart with a fresh `Idempotency-Key` generated once per form session (reused on retry). Map 422 reasons to translated messages (`not_pdf`, `active_content`, `malware`, `too_large`, `encrypted`, `malformed`, `scanner_unavailable`).
  - `DocumentDetailPage`: focused top bar with breadcrumb; header chips (status, type, classification); actions Download, Add version (if `permissions.canAddVersion`), Confirm (if `canConfirm` and Draft, sends `expectedVersion`); left preview `<iframe>`-free: embed via `<object type="application/pdf" data=".../files/{id}?disposition=inline">` with a download fallback link (record D-012: browser PDF viewer used for Stage 1 preview; server-side rendering/pdf.js with scripting disabled evaluated later); right tabs Details · Activity · Versions · Access.
  - `AccessPanel` (exports `AccessPanelView` for tests): "Who can access this document?"; By policy list (MD "always, cannot be excluded"); Shared with; Excluded (reason, author, date); when `canManage`: principal picker (`/principals?q=`) to add grant/exclusion (reason required for exclusion), Remove buttons, "Preview effective viewers (n)" dialog; when not `canManage` but creator: "Request an exclusion".
  - `AdminPage`: tabs Document types (table, switches for e-sign eligible / stored signatures — labelled "used from Stage 3"), Roles & departments (roles table read-only capabilities, memberships add/remove, restricted roles marked), Users (activate/deactivate). Shown only for admins; API enforces regardless.
- [ ] **Step 4: Run** `npm test && npm run typecheck && npm run build` — pass.
- [ ] **Step 5: Commit** `feat(frontend): register, registration form, document detail, access panel, admin settings`

---

### Task 23: End-to-end smoke test and local run scripts

**Files:** `scripts/dev-up.sh`, `frontend/playwright.config.ts`, `frontend/e2e/stage1.spec.ts`; Modify `README.md`

- [ ] **Step 1: `scripts/dev-up.sh`**

```bash
#!/usr/bin/env bash
# DEVELOPMENT ONLY: start Postgres, API (port 5080) and Vite (5173).
set -euo pipefail
cd "$(dirname "$0")/.."
scripts/dev-db.sh
mkdir -p .data/storage
( cd backend && ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5080 dotnet run --project src/BplDocs.Api ) &
( cd frontend && npm run dev -- --host 127.0.0.1 ) &
wait
```

- [ ] **Step 2: `playwright.config.ts`**

```ts
import { defineConfig } from '@playwright/test'
export default defineConfig({
  testDir: './e2e',
  use: { baseURL: 'http://127.0.0.1:5173' },
  webServer: [
    { command: 'cd ../backend && ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5080 dotnet run --project src/BplDocs.Api', url: 'http://localhost:5080/healthz', reuseExistingServer: true, timeout: 180_000 },
    { command: 'npm run dev -- --host 127.0.0.1', url: 'http://127.0.0.1:5173', reuseExistingServer: true },
  ],
})
```
Playwright uses the pre-installed Chromium; do **not** run `playwright install`. If `@playwright/test`'s expected browser revision is missing, set `use.launchOptions.executablePath = '/opt/pw-browsers/chromium'` (see environment notes) — verify the path with `ls /opt/pw-browsers`.

- [ ] **Step 3: `e2e/stage1.spec.ts`**

```ts
import { test, expect } from '@playwright/test'
import { readFileSync } from 'node:fs'

const pdf = readFileSync(new URL('./fixtures/synthetic.pdf', import.meta.url))

async function loginAs(page, key: string) {
  await page.goto('/')
  const users = await (await page.request.get('/api/v1/dev/users')).json()
  const u = users.find((x: { key: string }) => x.key === key)
  await page.request.post('/api/v1/dev/login', { data: { userId: u.id } })
  await page.goto('/')
}

test('creator registers a PDF and an excluded VP cannot find it', async ({ page }) => {
  const title = `E2E memo ${Date.now()}`
  await loginAs(page, 'creator')
  await page.goto('/register/new')
  await page.getByLabel(/title|ชื่อเรื่อง/i).fill(title)
  await page.setInputFiles('input[type=file]', { name: 'synthetic.pdf', mimeType: 'application/pdf', buffer: pdf })
  await page.getByLabel(/document date|วันที่เอกสาร/i).fill('2026-10-31')
  await page.getByRole('button', { name: /submit|ส่ง/i }).click()
  await expect(page.getByRole('heading', { name: title })).toBeVisible()
  const docUrl = page.url()

  await loginAs(page, 'fin-admin')
  await page.goto(docUrl)
  await page.getByRole('tab', { name: /access|การเข้าถึง/i }).click()
  // exclusion is added through the API to keep the UI test short
  const id = docUrl.split('/').pop()
  const users = await (await page.request.get('/api/v1/dev/users')).json()
  const vpx = users.find((u: { key: string }) => u.key === 'vp-excluded')
  const token = (await (await page.request.get('/api/v1/antiforgery')).json()).token
  const r = await page.request.post(`/api/v1/documents/${id}/access`, { headers: { 'X-XSRF-TOKEN': token }, data: { principalKind: 'User', principalId: vpx.id, effect: 'Exclude', reason: 'e2e' } })
  expect(r.status()).toBe(201)

  await loginAs(page, 'vp-excluded')
  await page.goto('/register')
  await page.getByRole('searchbox').fill(title)
  await expect(page.getByText(title)).toHaveCount(0)
  await page.goto(docUrl)
  await expect(page.getByText(/not found|ไม่พบ/i)).toBeVisible()
})
```
Generate `e2e/fixtures/synthetic.pdf` once with a tiny script (e.g. `node -e` writing a minimal valid one-page PDF containing the text "Synthetic test document") and commit it; it must contain no real company data.

- [ ] **Step 4: Run** `cd frontend && npx playwright test` — Expected: 1 passed. On failure, debug with `--trace on` and fix the app.
- [ ] **Step 5: README "Local development"** — exact commands, verified by running them:

````markdown
## Local development (synthetic data only)

Prerequisites: .NET SDK 10.0.1xx, Node 22, PostgreSQL 16.

```bash
scripts/dev-db.sh                 # once: dev role + database (dev-only password)
cd backend && dotnet test         # unit + integration tests (needs Postgres)
cd frontend && npm ci && npm test # component tests
cd frontend && npx playwright test # end-to-end (starts API + UI)
scripts/dev-up.sh                 # run API :5080 and UI :5173; pick a synthetic user in the sidebar
```

Development login is a synthetic-user switcher available only in the Development environment. Any other environment refuses to start without OIDC configuration.
````
- [ ] **Step 6: Commit** `test(e2e): stage 1 smoke test; docs: local development commands`

---

### Task 24: Backup and restore procedure with verification

**Files:** `scripts/backup.sh`, `scripts/restore-verify.sh`, `docs/operations/BACKUP-RESTORE.md`

- [ ] **Step 1: `scripts/backup.sh`**

```bash
#!/usr/bin/env bash
# Usage: backup.sh <db-name> <storage-root> <out-dir>
set -euo pipefail
DB="$1"; ROOT="$2"; OUT="$3"; TS=$(date -u +%Y%m%dT%H%M%SZ)
mkdir -p "$OUT/$TS"
PGPASSWORD="${PGPASSWORD:-bpldocs-dev-only}" pg_dump -h localhost -U "${PGUSER:-bpldocs}" -Fc "$DB" -f "$OUT/$TS/db.dump"
tar -C "$ROOT" -cf "$OUT/$TS/storage.tar" documents
( cd "$OUT/$TS" && sha256sum db.dump storage.tar > MANIFEST.sha256 )
echo "$OUT/$TS"
```

- [ ] **Step 2: `scripts/restore-verify.sh`** — restores into a **clean** database and directory, then verifies every Ready file's SHA-256 against the database and checks referential integrity.

```bash
#!/usr/bin/env bash
# Usage: restore-verify.sh <backup-dir>
set -euo pipefail
B="$1"; export PGPASSWORD="${PGPASSWORD:-bpldocs-dev-only}"; U="${PGUSER:-bpldocs}"
( cd "$B" && sha256sum -c MANIFEST.sha256 )
DB="bpldocs_restore_$(date +%s)"; DIR=$(mktemp -d)
createdb -h localhost -U "$U" "$DB"
pg_restore -h localhost -U "$U" -d "$DB" --no-owner "$B/db.dump"
tar -C "$DIR" -xf "$B/storage.tar"
fail=0
while IFS='|' read -r key sha; do
  actual=$(sha256sum "$DIR/$key" 2>/dev/null | cut -d' ' -f1 || true)
  if [ "$actual" != "$sha" ]; then echo "MISMATCH $key"; fail=1; fi
done < <(psql -h localhost -U "$U" -d "$DB" -tA -F'|' -c "SELECT storage_key, sha256 FROM file_artifacts WHERE status = 2")
orphans=$(psql -h localhost -U "$U" -d "$DB" -tA -c "SELECT count(*) FROM document_versions v LEFT JOIN documents d ON d.id = v.document_id WHERE d.id IS NULL")
[ "$orphans" = "0" ] || { echo "ORPHAN VERSIONS $orphans"; fail=1; }
events=$(psql -h localhost -U "$U" -d "$DB" -tA -c "SELECT count(*) FROM audit_events")
echo "restored db=$DB dir=$DIR files_ok=$([ $fail = 0 ] && echo yes || echo no) audit_events=$events"
exit $fail
```

- [ ] **Step 3: Verify for real**: run the API once (Task 23) and register 2 synthetic documents through the UI or API, then:

```bash
scripts/backup.sh bpldocs_dev .data/storage .data/backups
scripts/restore-verify.sh .data/backups/<timestamp>
```
Expected: `files_ok=yes`, exit code 0. Then corrupt one byte in the extracted copy (edit the script invocation in a scratch copy) and confirm it reports `MISMATCH` and exits 1. Record the exact commands and output in `docs/operations/BACKUP-RESTORE.md`.

- [ ] **Step 4: `docs/operations/BACKUP-RESTORE.md`**: what is backed up (database, document storage; identity configuration and application configuration are listed as **IT-owned, not covered locally**); order (DB dump then storage — files referenced by the dump always exist because files are written before rows); restore steps; verification; what is NOT proven locally (SMB share behaviour, encryption of backups, RTO/RPO — owned by IT, handoff §11).
- [ ] **Step 5: Commit** `ops: backup and verified restore procedure`

---

### Task 25: Threat model, permission matrix, invariant table, final verification

**Files:** `docs/THREAT-MODEL.md`, `docs/PERMISSION-MATRIX.md`, Modify `docs/design/DOCUMENT-MANAGEMENT-DESIGN.md` §8 only via a new file `docs/INVARIANTS.md` (do not edit the handoff), `README.md`, `docs/DECISIONS.md`

- [ ] **Step 1: `docs/PERMISSION-MATRIX.md`** — table of actors (MD, disabled MD, VP, excluded VP, VP-role-excluded, dept admin own/other dept, records admin, tech admin, creator, excluded creator, signatory (Stage 3), group-granted, group-excluded member, unrelated employee, disabled user) × actions (view/search/count, download, activity, manage access, request exclusion, add version, confirm draft, register in dept, admin settings) with ✓/✗ and the test name that proves each cell (`AccessPolicyMatrixTests.*`, `ActionPolicyTests.*`, `VisibilityParityTests.*`, API tests).
- [ ] **Step 2: `docs/THREAT-MODEL.md`** — STRIDE-style table for: authentication bypass (dev auth only in Development; OIDC fail-closed), IDOR/enumeration (neutral 404, `VisibleTo` first), search/excerpt leakage, malicious PDF (inspector, scanner seam, no inline scripts, `nosniff`, browser viewer), CSRF, storage path traversal (key validation), overwrite/tamper of evidence (CreateNew, append-only audit trigger — **limitation:** DB owner can disable triggers; independent copies needed, handoff "Privileged tampering"), privileged host access (not prevented by the app), caching of sensitive PDFs (`no-store`), remote access (open, D-004). Each row: mitigation, location in code, test, residual risk.
- [ ] **Step 3: `docs/INVARIANTS.md`** — the handoff §8 table with columns filled: I1 → `DocumentAccessPolicy`, `DocumentVisibility`, tests; I4 → `LocalFileStore.WriteNewAsync`, `UploadService.AddVersionAsync`, tests; I6 → `AuditWriter`, append-only migration, tests; I7 → `IdempotencyRecord`, tests; I2/I3/I5 → "Stage 2/3 — not yet applicable" with what exists (immutable versions, distinct date fields).
- [ ] **Step 4: Full verification run** (record real output in the final report; do not claim results not seen):

```bash
cd backend && dotnet build -nologo -warnaserror && dotnet test -nologo
cd ../frontend && npm ci && npm run typecheck && npm test && npm run build && npx playwright test
```
Expected: all green. Fix failures before continuing.

- [ ] **Step 5: README status section** — what runs locally (verified), what is mocked (dev auth, dev scanner, local disk instead of SMB), what needs IT/policy (OIDC/MFA provider, SMB share & service identity, malware scanner, backups encryption/RTO/RPO, remote access, HTTPS/DNS), and "not production-ready".
- [ ] **Step 6: Commit and push**

```bash
git add -A && git commit -m "docs: threat model, permission matrix, invariant enforcement map"
git push -u origin claude/beautiful-fermat-5rfdjy
```

---

## Amendments after Task 3–5 review

- `Actor` gained a last positional property `ExclusionRoleIds` (all held roles, enabled or not). Exclusions by role match `ExclusionRoleIds`; grants by role match `RoleIds` (enabled only). Unknown principal kinds count as matching for exclusions.
- Department-scoped memberships contribute only department scope (AdministerDepartment, membership); all other capabilities come only from organisation-wide memberships.

## Amendments after Task 6–8 review

- Use `BplDocsDbContext.Configure(optionsBuilder, connectionString)` everywhere (API `AddDbContext`, design-time factory, tests) so Npgsql + snake_case options never drift.
- Authorization facts for a single document come only from `DocumentVisibility.LoadFactsAsync(ctx, documentId, ct)`; `ToFacts()` is no longer production API.
- Document-owned foreign keys are `Restrict` (no cascading deletes of versions, files or access history).

## Self-review notes (completed while writing)

- **Spec coverage (handoff Stage 1 list):** identity/MFA integration → Task 14 (OIDC slot, fail-closed; real IdP is IT-owned); department administration → Task 18; upload/quarantine → Tasks 9–13; metadata → Task 15; preview/download → Tasks 16, 22; version preservation → Tasks 9, 12; access rules → Tasks 5, 8, 17; search → Tasks 8, 15, 22; audit history → Tasks 6, 11, 15; backup/restore → Task 24; Stage 1 gate → Tasks 19, 24. Stage 0: modules, migrations, configuration, local identity, filesystem adapter, synthetic documents, threat model, permission matrix, executable authorization tests → Tasks 1–8, 14, 25.
- **UI spec coverage for Stage 1 (§10 mapping):** shell + language toggle → 21; register → 22; register document steps 1, 2, 4 → 22; detail tabs Details/Activity/Versions/Access → 22; admin roles/departments/types → 22. Signing, routes, verification screens are later plans.
- **Type consistency:** `Actor`, `DocumentAccessFacts`, `AccessEntryFact`, `DocumentAccessPolicy.{CanView,CanManageAccess,CanConfirmRegistration,CanAddVersion,CanRequestExclusion,CanRegisterIn}`, `DocumentVisibility.{VisibleTo,ToFacts}`, `ActorLoader.{LoadAsync,LoadBySubjectAsync}`, `IFileStore.{WriteNewAsync,OpenReadAsync,ExistsAsync,DeleteQuarantineAsync,ListAsync,GetLastModifiedAsync}`, `UploadService.{RegisterAsync,AddVersionAsync}`, `UploadOutcome`, `RegisterCommand`, `AuditWriter.Record` are used with the same names throughout.
