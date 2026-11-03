using Microsoft.EntityFrameworkCore.Design;

namespace BplDocs.Infrastructure.Persistence;

public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<BplDocsDbContext>
{
    public BplDocsDbContext CreateDbContext(string[] args) => BplDocsDbContext.Create(
        Environment.GetEnvironmentVariable("BPLDOCS_DB")
        ?? "Host=localhost;Database=bpldocs_dev;Username=bpldocs;Password=bpldocs-dev-only");
    // Create() applies BplDocsDbContext.Configure, the same options the API uses.
}
