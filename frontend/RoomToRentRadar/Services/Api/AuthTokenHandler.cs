using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;

namespace RoomToRentRadar.Services.Api
{
    /// <summary>
    /// Adds the active session to API requests and invalidates that session when the API rejects it.
    /// </summary>
    public sealed class AuthTokenHandler : DelegatingHandler
    {
        private readonly AuthTokenStore _tokens;
        private readonly ILogger<AuthTokenHandler> _logger;
        private readonly Uri _apiBaseAddress;
        internal static readonly HttpRequestOptionsKey<bool> SkipSession = new("RoomToRentRadar.SkipAuthSession");

        public AuthTokenHandler(AuthTokenStore tokens, ILogger<AuthTokenHandler> logger, Uri? apiBaseAddress = null)
        {
            _tokens = tokens;
            _logger = logger;
            _apiBaseAddress = apiBaseAddress ?? ApiEndpoint.BaseAddress;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Headers.Authorization is not null ||
                (request.Options.TryGetValue(SkipSession, out var skipSession) && skipSession) ||
                request.RequestUri is not { IsAbsoluteUri: true } requestUri ||
                !string.Equals(requestUri.Authority, _apiBaseAddress.Authority, StringComparison.OrdinalIgnoreCase) ||
                requestUri.Scheme != _apiBaseAddress.Scheme)
            {
                return await base.SendAsync(request, cancellationToken);
            }

            await _tokens.LoadAsync().WaitAsync(cancellationToken);
            var session = _tokens.CurrentSession;
            if (session is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

            var response = await base.SendAsync(request, cancellationToken);

            if (session is not null && response.StatusCode == HttpStatusCode.Unauthorized)
            {
                _logger.LogInformation("API rejected the session used for the request (401).");
                await _tokens.ClearIfCurrentAsync(session);
            }

            return response;
        }
    }
}
