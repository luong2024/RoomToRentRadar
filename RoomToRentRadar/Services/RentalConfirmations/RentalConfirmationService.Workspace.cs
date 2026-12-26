using System.Net;
using System.Net.Http.Json;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.RentalConfirmations;
using RentalSession = (System.Guid? UserId, long Epoch);

namespace RoomToRentRadar.Services.RentalConfirmations;

public interface IRentalWorkspaceService
{
    Task<RentalWorkspacePage<RentalInboxItem>> GetInboxAsync(string? cursor, RentalSession session, CancellationToken token);
    Task<RentalUnreadCount> GetUnreadCountAsync(RentalSession session, CancellationToken token);
    Task MarkReadAsync(string id, RentalSession session, CancellationToken token);
    Task<RentalWorkspacePage<RentalReview>> GetReviewsAsync(string? cursor, RentalSession session, CancellationToken token);
    Task<RentalReview> GetReviewAsync(Guid id, RentalSession session, CancellationToken token);
    Task<RentalReview> DecideAsync(Guid id, RentalDecision decision, RentalSession session, CancellationToken token);
    Task<byte[]> GetReviewContractAsync(Guid id, int version, RentalSession session, CancellationToken token);
}

public sealed partial class RentalConfirmationService
{
    private const string Inbox = "api/v1/notifications";
    private const string Reviews = "api/v1/landlord/rental-confirmation-requests";

    public Task<RentalWorkspacePage<RentalInboxItem>> GetInboxAsync(string? cursor, RentalSession session, CancellationToken token) =>
        WorkspaceGetAsync<RentalWorkspacePage<RentalInboxItem>>(WithCursor(Inbox, cursor), session, token);

    public Task<RentalUnreadCount> GetUnreadCountAsync(RentalSession session, CancellationToken token) =>
        WorkspaceGetAsync<RentalUnreadCount>($"{Inbox}/unread-count", session, token);

    public async Task MarkReadAsync(string id, RentalSession session, CancellationToken token)
    {
        using var request = WorkspaceRequest(HttpMethod.Put, $"{Inbox}/{Uri.EscapeDataString(id)}/read", session);
        await SendAsync<object>(request, HttpStatusCode.NoContent, token, HttpStatusCode.NoContent);
    }

    public Task<RentalWorkspacePage<RentalReview>> GetReviewsAsync(string? cursor, RentalSession session, CancellationToken token) =>
        WorkspaceGetAsync<RentalWorkspacePage<RentalReview>>(WithCursor(Reviews, cursor), session, token);

    public Task<RentalReview> GetReviewAsync(Guid id, RentalSession session, CancellationToken token) =>
        WorkspaceGetAsync<RentalReview>($"{Reviews}/{id:D}", session, token);

    public async Task<byte[]> GetReviewContractAsync(Guid id, int version, RentalSession session, CancellationToken token)
    {
        using var request = WorkspaceRequest(HttpMethod.Get,
            FormattableString.Invariant($"{Reviews}/{id:D}/contract?expectedSubmissionVersion={version}"), session);
        using var response = await httpClient.SendAsync(request, cancellationToken: token);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new RentalRequestException(response.StatusCode);
        return await response.Content.ReadAsByteArrayAsync(token);
    }

    public async Task<RentalReview> DecideAsync(Guid id, RentalDecision decision, RentalSession session, CancellationToken token)
    {
        using var request = WorkspaceRequest(HttpMethod.Post, $"{Reviews}/{id:D}/decision", session);
        request.Content = JsonContent.Create(decision);
        return await SendAsync<RentalReview>(request, HttpStatusCode.OK, token);
    }

    private async Task<T> WorkspaceGetAsync<T>(string path, RentalSession session, CancellationToken token) where T : class
    {
        using var request = WorkspaceRequest(HttpMethod.Get, path, session);
        return await SendAsync<T>(request, HttpStatusCode.OK, token);
    }

    private static HttpRequestMessage WorkspaceRequest(HttpMethod method, string path, RentalSession session)
    {
        if (session.UserId is not { } userId)
            throw new RentalRequestException(HttpStatusCode.Unauthorized);
        var request = new HttpRequestMessage(method, path);
        request.Options.Set(AuthenticationHeaderHandler.RequiredSession, (userId, session.Epoch));
        return request;
    }

    private static string WithCursor(string path, string? cursor) =>
        cursor is null ? path : $"{path}?cursor={Uri.EscapeDataString(cursor)}";
}
