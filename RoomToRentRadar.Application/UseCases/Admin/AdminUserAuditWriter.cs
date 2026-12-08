using System.Data.Common;
using System.Diagnostics;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Admin;

/// <summary>
/// Resilient post-commit audit writer for Admin landlord/user management decisions (BR-AUD-01, BR-ADM-04).
/// Retries once on a transient provider error and never fails the already-committed admin operation.
/// </summary>
internal static class AdminUserAuditWriter
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(25);

    public static async Task WriteAsync(
        IAuditLogRepository auditLogRepository,
        string action,
        string adminUserId,
        string targetUserId,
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
            entityType: "User",
            entityId: targetUserId,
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
                "Admin user audit '{0}' for user '{1}' failed: {2}", action, targetUserId, ex.GetType().Name);
        }
    }
}
