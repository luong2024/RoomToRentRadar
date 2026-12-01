using System.Net.Http.Json;
using RoomToRentRadar.Shared.Moderation;
using RoomToRentRadar.Shared.Serialization;

namespace RoomToRentRadar.Services.Api;

internal sealed class ModerationReportClient(HttpClient httpClient)
    : ModerationClientBase(httpClient), IModerationReportClient
{
    public async Task<ModerationReportQueueDto> GetReportQueueAsync(
        int limit = 20,
        string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        var url = $"api/v1/moderation/reports?limit={limit}";
        if (!string.IsNullOrEmpty(cursor))
        {
            url += $"&cursor={Uri.EscapeDataString(cursor)}";
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        return await SendAsync<ModerationReportQueueDto>(request, cancellationToken);
    }

    public async Task<ModerationReportDetailDto> GetReportAsync(
        Guid reportId,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"api/v1/moderation/reports/{reportId}");
        return await SendAsync<ModerationReportDetailDto>(request, cancellationToken);
    }

    public async Task ClaimReportAsync(Guid reportId, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/v1/moderation/reports/{reportId}/claim");
        await SendAsync(request, cancellationToken);
    }

    public async Task ReleaseReportAsync(Guid reportId, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Delete,
            $"api/v1/moderation/reports/{reportId}/claim");
        await SendAsync(request, cancellationToken);
    }

    public async Task ResolveReportAsync(
        Guid reportId,
        ModerationResolutionAction action,
        string note,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/v1/moderation/reports/{reportId}/resolve")
        {
            Content = JsonContent.Create(
                new ResolveModerationReportRequest
                {
                    Action = ModerationResolutionActionWire.ToWireValue(action),
                    Note = note
                },
                options: ApiJson.Options)
        };
        await SendAsync(request, cancellationToken);
    }
}
