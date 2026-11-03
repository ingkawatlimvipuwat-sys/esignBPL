using BplDocs.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Infrastructure.Persistence;

/// Unique under concurrency. Gaps can occur when a later step fails after the counter commits
/// (a number is never reused). Inside an outer transaction the per-year counter row serialises
/// registrations until commit; acceptable at the expected 100-1,000 documents/month, revisit if contention appears.
public static class ReferenceGenerator
{
    public static async Task<string> NextAsync(BplDocsDbContext ctx, int year, CancellationToken ct)
    {
        // ToListAsync does not compose over the DML statement (SingleAsync would).
        var rows = await ctx.Database.SqlQuery<long>($"""
            INSERT INTO reference_counters (year, last_value) VALUES ({year}, 1)
            ON CONFLICT (year) DO UPDATE SET last_value = reference_counters.last_value + 1
            RETURNING last_value AS "Value"
            """).ToListAsync(ct);
        var next = rows.Single();
        return DocumentReference.Format(year, next);
    }
}
