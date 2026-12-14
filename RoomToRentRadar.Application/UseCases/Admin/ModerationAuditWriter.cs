using System.Data.Common;
using System.Diagnostics;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// Resilient post-commit audit writer for moderation decisions (BR-AUD-01). It is awaited after the
/// unit of work commits, retries once on a transient SQLite busy/locked error, and never fails the
/// already-committed moderation request.
/// </summary>
internal static class ModerationAuditWriter
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(25);

    public static Task WriteAsync(
        IAuditLogRepository auditLogRepository,
        string action,
        string adminUserId,
        string roomId,
        DateTime utcNow,
        string detailsJson,
        CancellationToken ct = default) =>
        WriteEntityAsync(
            auditLogRepository,
            action,
            adminUserId,
            entityType: "Room",
            entityId: roomId,
            utcNow,
            detailsJson,
            ct);

    public static async Task WriteEntityAsync(
        IAuditLogRepository auditLogRepository,
        string action,
        string adminUserId,
        string entityType,
        string entityId,
        DateTime utcNow,
        string detailsJson,
        CancellationToken ct = default)
    {
        var entry = new AuditLogEntry(
            id: null,
            userId: adminUserId,
            userEmail: null,
            role: "Admin",
            action: action,
            entityType: entityType,
            entityId: entityId,
            detailsJson: detailsJson,
            timestampUtc: utcNow);

        try
        {
            try
            {
                await auditLogRepository.InsertAsync(entry, ct).ConfigureAwait(false);
            }
            catch (DbException)
            {
                // Transient provider failure (e.g. SQLite busy/locked while the write lock releases): retry once.
                await Task.Delay(RetryDelay, ct).ConfigureAwait(false);
                await auditLogRepository.InsertAsync(entry, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning(
                "Moderation audit '{0}' for {1} '{2}' failed: {3}", action, entityType, entityId, ex.GetType().Name);
        }
    }
}
