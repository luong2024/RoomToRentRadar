using System.Text.Json;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.Assistant;

public sealed class AiAuditHelper
{
    private readonly IAuditLogRepository _auditLogs;
    private readonly IClock _clock;

    public AiAuditHelper(IAuditLogRepository auditLogs, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(auditLogs);
        ArgumentNullException.ThrowIfNull(clock);
        _auditLogs = auditLogs;
        _clock = clock;
    }

    public async Task TryLogAsync(
        AiExecutionContext context,
        string action,
        string entityType,
        string? entityId,
        object? details,
        bool isSuccess,
        string? errorMessage = null,
        CancellationToken ct = default)
    {
        try
        {
            var entry = new AuditLogEntry(
                id: null,
                userId: context.UserId,
                userEmail: null,
                role: context.EffectiveRole.ToString(),
                action: action,
                entityType: entityType,
                entityId: entityId,
                detailsJson: details is null ? null : JsonSerializer.Serialize(details),
                isSuccess: isSuccess,
                errorMessage: errorMessage,
                timestampUtc: _clock.UtcNow);

            await _auditLogs.InsertAsync(entry, ct);
        }
        catch
        {
        }
    }
}
