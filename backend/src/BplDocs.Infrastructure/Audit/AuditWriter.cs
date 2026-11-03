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
        {
            var message = new OutboxMessage { Type = outboxType };
            message.PayloadJson = JsonSerializer.Serialize(new { eventId = message.Id, documentId, versionId });
            ctx.OutboxMessages.Add(message);
        }
    }
}
