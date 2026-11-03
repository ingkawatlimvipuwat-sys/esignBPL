using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Shouldly;

namespace BplDocs.Integration.Tests.Persistence;

public class ReferentialIntegrityTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Deleting_a_document_with_versions_is_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var s = new Seed(ctx); await s.BaseAsync(ct);
        var u = await s.UserAsync("owner", s.EmployeeRole, s.Finance, ct: ct);
        var d = await s.DocumentAsync("kept", u.Id, s.Finance, ct);
        ctx.DocumentVersions.Add(new DocumentVersion { Id = Guid.NewGuid(), DocumentId = d.Id, Number = 1, CreatedBy = u.Id });
        await ctx.SaveChangesAsync(ct);

        await Should.ThrowAsync<PostgresException>(() =>
            ctx.Database.ExecuteSqlAsync($"DELETE FROM documents WHERE id = {d.Id}", ct));
    }
}
