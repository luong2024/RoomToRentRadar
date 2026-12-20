using System.Net;
using NUnit.Framework;
using RoomToRentRadar.Services;

namespace RoomToRentRadarUnitTests;

public class AuthHeaderHandlerTests
{
    [TestCase(null)]
    [TestCase("signed-token")]
    public async Task Request_UsesCurrentSessionInsteadOfDevelopmentIdentity(string? token)
    {
        var recorder = new RecordingHandler();
        using var handler = new AuthHeaderHandler(new Session(token)) { InnerHandler = recorder };
        using var client = new HttpClient(handler);
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://localhost/api/v1/listings");
        request.Headers.Add("X-User-Id", "demo-account");
        using var response = await client.SendAsync(request);
        Assert.That(recorder.HasLegacyHeader, Is.False);
        Assert.That(recorder.Token, Is.EqualTo(token));
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public bool HasLegacyHeader { get; private set; }
        public string? Token { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HasLegacyHeader = request.Headers.Contains("X-User-Id");
            Token = request.Headers.Authorization?.Parameter;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private sealed class Session(string? token) : IAuthSessionService
    {
        public bool IsAuthenticated => token is not null;
        public string? UserId => IsAuthenticated ? "student" : null;
        public string UserRole => IsAuthenticated ? "Student" : "Guest";
        public string? AccessToken => token;
        public event EventHandler? Changed { add { } remove { } }
        public Task RestoreAsync() => Task.CompletedTask;
        public Task SetTokenAsync(string value) => throw new NotSupportedException();
        public Task SignOutAsync() => Task.CompletedTask;
    }
}
