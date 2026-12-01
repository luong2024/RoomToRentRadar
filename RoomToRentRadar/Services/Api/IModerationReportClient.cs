using RoomToRentRadar.Shared.Moderation;

namespace RoomToRentRadar.Services.Api;

public interface IModerationReportClient
{
    Task<ModerationReportQueueDto> GetReportQueueAsync(
        int limit = 20,
        string? cursor = null,
        CancellationToken cancellationToken = default);

    Task<ModerationReportDetailDto> GetReportAsync(
        Guid reportId,
        CancellationToken cancellationToken = default);

    Task ClaimReportAsync(Guid reportId, CancellationToken cancellationToken = default);

    Task ReleaseReportAsync(Guid reportId, CancellationToken cancellationToken = default);

    Task ResolveReportAsync(
        Guid reportId,
        ModerationResolutionAction action,
        string note,
        CancellationToken cancellationToken = default);
}
