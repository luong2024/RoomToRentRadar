using System.Net;

namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>
/// ADR-014: asks again for a tile that failed for a passing reason (429 or 5xx), a few times and with
/// growing pauses. A server that asks for a long pause is not asked again (tile usage policy).
/// </summary>
public sealed class TileRetryHandler(
    HttpMessageHandler inner,
    int maxRetries,
    Func<TimeSpan, CancellationToken, Task>? pause = null) : DelegatingHandler(inner)
{
    private static readonly TimeSpan FirstPause = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(5);

    private readonly Func<TimeSpan, CancellationToken, Task> _pause = pause ?? Task.Delay;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (attempt >= maxRetries || !IsPassing(response.StatusCode))
            {
                return response;
            }

            var wait = response.Headers.RetryAfter is { } asked
                ? asked.Delta ?? asked.Date - DateTimeOffset.UtcNow ?? FirstPause
                : FirstPause * (1 << attempt);
            // A date already past (the phone clock runs ahead of the server) still gets a polite pause.
            if (wait < TimeSpan.Zero)
            {
                wait = FirstPause;
            }

            if (wait > LongestPause)
            {
                return response;
            }

            response.Dispose();
            await _pause(wait, cancellationToken);
        }
    }

    private static bool IsPassing(HttpStatusCode status) =>
        status == HttpStatusCode.TooManyRequests || (int)status >= 500;
}
