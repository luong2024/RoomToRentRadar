using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.RentalConfirmations;

namespace RoomToRentRadar.Services.RentalConfirmations;

public interface IRentalConfirmationService
{
    Task<RentalConfirmation> SubmitAsync(RentalSubmission submission, CancellationToken cancellationToken);
    Task<RentalConfirmationPage> GetHistoryAsync(string? cursor, CancellationToken cancellationToken);
    Task<RentalConfirmation> GetDetailAsync(Guid requestId, CancellationToken cancellationToken);
    Task<RentalConfirmation?> FindSubmissionResultAsync(RentalSubmission submission, CancellationToken cancellationToken);
    Task<RentalConfirmation?> CloseSubmissionAsync(RentalSubmission submission, CancellationToken cancellationToken);
}

public sealed class RentalRequestException(
    HttpStatusCode status, string? code = null, IReadOnlyDictionary<string, string[]>? errors = null,
    TimeSpan? retryAfter = null) : HttpRequestException("Rental confirmation request failed.", null, status)
{
    public string? Code { get; } = code;
    public IReadOnlyDictionary<string, string[]>? Errors { get; } = errors;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

public sealed partial class RentalConfirmationService(HttpClient httpClient) : IRentalConfirmationService, IRentalWorkspaceService
{
    private const string Path = "api/v1/rental-confirmation-requests";

    public async Task<RentalConfirmation> SubmitAsync(RentalSubmission submission, CancellationToken cancellationToken)
    {
        var route = submission.RequestId is { } id ? $"{Path}/{id:D}/resubmit" : Path;
        using var request = new HttpRequestMessage(HttpMethod.Post, route);
        if (submission.SessionUserId is { } userId)
            request.Options.Set(AuthenticationHeaderHandler.RequiredSession, (userId, submission.SessionEpoch));
        request.Headers.Add("Idempotency-Key", submission.Key.ToString("D"));
        var form = new MultipartFormDataContent();
        request.Content = form;
        if (submission.RoomId is not null)
            form.Add(new StringContent(submission.RoomId), "roomId");
        form.Add(new StringContent(submission.MoveInDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), "moveInDate");
        if (submission.ExpectedVersion is { } version)
            form.Add(new StringContent(version.ToString(CultureInfo.InvariantCulture)), "expectedSubmissionVersion");
        if (submission.Upload is { } file)
        {
            var part = new ByteArrayContent(file.Data);
            part.Headers.ContentType = new MediaTypeHeaderValue(file.MediaType);
            form.Add(part, "contract", "contract");
        }

        var expected = submission.RequestId.HasValue ? HttpStatusCode.OK : HttpStatusCode.Created;
        return await SendAsync<RentalConfirmation>(request, expected, cancellationToken);
    }

    public async Task<RentalConfirmationPage> GetHistoryAsync(string? cursor, CancellationToken cancellationToken)
    {
        var route = cursor is null ? $"{Path}?limit=20" : $"{Path}?limit=20&cursor={Uri.EscapeDataString(cursor)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        return await SendAsync<RentalConfirmationPage>(request, HttpStatusCode.OK, cancellationToken);
    }

    public async Task<RentalConfirmation> GetDetailAsync(Guid requestId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Path}/{requestId:D}");
        return await SendAsync<RentalConfirmation>(request, HttpStatusCode.OK, cancellationToken);
    }

    public Task<RentalConfirmation?> FindSubmissionResultAsync(RentalSubmission submission, CancellationToken cancellationToken) =>
        ResolveSubmissionAsync(submission, close: false, cancellationToken);

    public Task<RentalConfirmation?> CloseSubmissionAsync(RentalSubmission submission, CancellationToken cancellationToken) =>
        ResolveSubmissionAsync(submission, close: true, cancellationToken);

    private async Task<RentalConfirmation?> ResolveSubmissionAsync(
        RentalSubmission submission, bool close, CancellationToken cancellationToken)
    {
        var path = $"{Path}/submissions/{submission.Key:D}" + (close ? "/close" : "");
        if (submission.RequestId is { } id)
            path += $"?requestId={id:D}";
        using var request = new HttpRequestMessage(close ? HttpMethod.Post : HttpMethod.Get, path);
        if (submission.SessionUserId is { } userId)
            request.Options.Set(AuthenticationHeaderHandler.RequiredSession, (userId, submission.SessionEpoch));

        return await SendAsync<RentalConfirmation>(request, HttpStatusCode.OK, cancellationToken,
            close ? HttpStatusCode.NoContent : HttpStatusCode.NotFound);
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage request, HttpStatusCode expected, CancellationToken cancellationToken) where T : class =>
        (await SendAsync<T>(request, expected, cancellationToken, null))!;

    private async Task<T?> SendAsync<T>(HttpRequestMessage request, HttpStatusCode expected, CancellationToken cancellationToken,
        HttpStatusCode? emptyResult)
        where T : class
    {
        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (response.StatusCode == emptyResult)
            return null;
        if (response.StatusCode == expected)
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw new JsonException("The rental confirmation response was empty.");

        Problem? problem = null;
        if (response.Content.Headers.ContentType?.MediaType is "application/problem+json" or "application/json")
        {
            try
            {
                problem = await response.Content.ReadFromJsonAsync<Problem>(cancellationToken);
            }
            catch (JsonException)
            {
                // Reverse proxies and fallback handlers may return a status without a problem body.
            }
        }

        var retry = response.Headers.RetryAfter;
        var delay = retry?.Delta ?? (retry?.Date is { } date ? date - DateTimeOffset.UtcNow : (TimeSpan?)null);
        throw new RentalRequestException(response.StatusCode, problem?.Code, problem?.Errors,
            delay is { } value && value > TimeSpan.Zero ? value : null);
    }

    private sealed record Problem(string? Code, Dictionary<string, string[]>? Errors);
}
