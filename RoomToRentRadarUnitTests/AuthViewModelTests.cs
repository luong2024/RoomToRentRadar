using System.Net;
using System.Text.Json;
using NUnit.Framework;
using Refit;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services;

namespace RoomToRentRadarUnitTests;

public class AuthViewModelTests
{
    [Test]
    public async Task Register_RejectsMismatchedPasswordsThenSendsBackendContract()
    {
        var recorder = new RegisterHandler();
        using var client = new HttpClient(recorder) { BaseAddress = new Uri("http://localhost") };
        var session = new Session();
        var navigation = new Navigation();
        var vm = new AuthViewModel(RestService.For<IAuthApiService>(client), session, navigation)
        {
            FullName = " Nguyen Van A ", Email = " student@example.test ", Phone = "0123456789",
            Password = "test-password", ConfirmPassword = "different", Role = "Student"
        };

        await vm.RegisterCommand.ExecuteAsync(null);
        Assert.That(recorder.Body, Is.Null);
        Assert.That(vm.Message, Does.Contain("không trùng khớp"));

        vm.ConfirmPassword = vm.Password;
        await vm.RegisterCommand.ExecuteAsync(null);
        using var json = JsonDocument.Parse(recorder.Body!);
        Assert.That(json.RootElement.GetProperty("fullName").GetString(), Is.EqualTo("Nguyen Van A"));
        Assert.That(json.RootElement.GetProperty("email").GetString(), Is.EqualTo("student@example.test"));
        Assert.That(json.RootElement.GetProperty("phone").GetString(), Is.EqualTo("0123456789"));
        Assert.That(json.RootElement.GetProperty("role").GetString(), Is.EqualTo("Student"));
        Assert.That(json.RootElement.TryGetProperty("displayName", out _), Is.False);
        Assert.That(json.RootElement.TryGetProperty("confirmPassword", out _), Is.False);
        Assert.That(session.AccessToken, Is.EqualTo("test-token"));
        Assert.That(navigation.Route, Is.EqualTo("//main/explore-tab/rooms"));
        Assert.That(vm.Password, Is.Empty);
        Assert.That(vm.ConfirmPassword, Is.Empty);
    }

    private sealed class RegisterHandler : HttpMessageHandler
    {
        public string? Body { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent("{\"accessToken\":\"test-token\"}", System.Text.Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class Navigation : INavigationService
    {
        public string? Route { get; private set; }
        public Task GoToAsync(string route, IDictionary<string, object>? parameters = null)
        {
            Route = route;
            return Task.CompletedTask;
        }
        public Task GoBackAsync() => Task.CompletedTask;
    }

    private sealed class Session : IAuthSessionService
    {
        public bool IsAuthenticated => AccessToken is not null;
        public string? UserId => IsAuthenticated ? "student" : null;
        public string UserRole => IsAuthenticated ? "Student" : "Guest";
        public string? AccessToken { get; private set; }
        public event EventHandler? Changed { add { } remove { } }
        public Task RestoreAsync() => Task.CompletedTask;
        public Task SetTokenAsync(string token) { AccessToken = token; return Task.CompletedTask; }
        public Task SignOutAsync() { AccessToken = null; return Task.CompletedTask; }
    }
}
