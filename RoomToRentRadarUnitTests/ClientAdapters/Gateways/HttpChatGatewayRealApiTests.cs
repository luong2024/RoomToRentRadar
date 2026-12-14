using System.Net;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Client.Adapters;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Requests.Chat;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

/// <summary>
/// US14 / T14.2 — End-to-end tests of <see cref="RoomToRentRadar.Client.Adapters.Http.HttpChatGateway"/>
/// through <c>AddClientAdapters</c> (<c>NetworkErrorHandler</c> → <c>AuthTokenHandler</c>) against
/// the real ASP.NET Core API in-process (<see cref="TestApiFactory"/>).
/// </summary>
[TestFixture]
public class HttpChatGatewayRealApiTests
{
    private const string Password = "StrongPass123";
    private const string PublicMediaBaseUrl = "http://localhost:5000";
    private static readonly Uri EmulatorApiBase = new("http://10.0.2.2:5000");

    private TestApiFactory _factory = null!;
    private readonly List<ServiceProvider> _providers = [];

    [SetUp]
    public void SetUp()
    {
        _factory = new TestApiFactory(new TestApiHostOptions
        {
            SeedDemoRooms = false,
            SeedExtendedDemoData = false,
            SeedDemoPhotos = false,
            UseMockPush = true,
            DisableMediaBackgroundJobs = true,
            MediaPublicBaseUrl = PublicMediaBaseUrl
        });
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var provider in _providers)
        {
            provider.Dispose();
        }

        _providers.Clear();
        _factory.Dispose();
    }

    [Test]
    [CancelAfter(30000)]
    public async Task AllSixChatOperations_FullLifecycleAndAntiIdor_WorksEndToEnd()
    {
        var landlord = await CreateUserClientAsync("landlord-gw@example.com", "Chủ Trọ GW", UserRole.Landlord);
        var student = await CreateUserClientAsync("student-gw@ictu.edu.vn", "Sinh Viên GW", UserRole.Student);
        var outsider = await CreateUserClientAsync("outsider-gw@ictu.edu.vn", "Người Lạ GW", UserRole.Student);
        SeedRoom(landlord.UserId, "room-gw-1");

        var started = await student.Chat.StartConversationAsync("room-gw-1");
        Assert.Multiple(() =>
        {
            Assert.That(started.Room.Id, Is.EqualTo("room-gw-1"));
            Assert.That(started.OtherParty.Id, Is.EqualTo(landlord.UserId));
            Assert.That(started.CanSend, Is.True);
        });

        var msg1 = await student.Chat.SendMessageAsync(
            started.Id,
            new SendMessageRequest(Guid.NewGuid().ToString("D"), "Tin nhắn 1"));
        var msg2 = await student.Chat.SendMessageAsync(
            started.Id,
            new SendMessageRequest(Guid.NewGuid().ToString("D"), "Tin nhắn 2"));

        var landlordConvs = await landlord.Chat.ListMyConversationsAsync();
        Assert.Multiple(() =>
        {
            Assert.That(landlordConvs.TotalCount, Is.EqualTo(1));
            Assert.That(landlordConvs.Items[0].UnreadCount, Is.EqualTo(2));
            Assert.That(landlordConvs.Items[0].LastMessagePreview, Is.EqualTo("Tin nhắn 2"));
        });

        var header = await landlord.Chat.GetConversationAsync(started.Id);
        Assert.That(header.Id, Is.EqualTo(started.Id));

        var page1 = await landlord.Chat.GetConversationMessagesAsync(started.Id, limit: 1);
        Assert.Multiple(() =>
        {
            Assert.That(page1.Items, Has.Count.EqualTo(1));
            Assert.That(page1.Items[0].Id, Is.EqualTo(msg2.Id));
            Assert.That(page1.NextBefore, Is.Not.Null.And.Not.Empty);
        });

        var page2 = await landlord.Chat.GetConversationMessagesAsync(started.Id, before: page1.NextBefore, limit: 1);
        Assert.Multiple(() =>
        {
            Assert.That(page2.Items, Has.Count.EqualTo(1));
            Assert.That(page2.Items[0].Id, Is.EqualTo(msg1.Id));
        });

        await landlord.Chat.MarkConversationReadAsync(started.Id);
        var afterRead = await landlord.Chat.GetConversationAsync(started.Id);
        Assert.That(afterRead.UnreadCount, Is.EqualTo(0));

        // Anti-IDOR for outsider
        var outsiderEx = Assert.ThrowsAsync<ApiException>(async () =>
            await outsider.Chat.GetConversationAsync(started.Id));
        Assert.That(outsiderEx!.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task ExpiredAccessToken_ChatGatewayRefreshesAndReplaysRequest()
    {
        var landlord = await CreateUserClientAsync("landlord-ref@example.com", "Chủ Trọ Ref", UserRole.Landlord);
        var student = await CreateUserClientAsync("student-ref@ictu.edu.vn", "Sinh Viên Ref", UserRole.Student);
        SeedRoom(landlord.UserId, "room-ref-1");

        var currentRefresh = await student.Session.GetRefreshTokenAsync();
        var currentProfile = await student.Session.GetCachedUserProfileAsync();
        var expiredJwt = _factory.Jwt.CreateExpiredToken(student.UserId, role: "Student", isVerified: true);
        await student.Session.SaveSessionAsync(new AuthTokensDto(
            expiredJwt,
            currentRefresh!,
            DateTime.UtcNow.AddMinutes(-5),
            DateTime.UtcNow.AddDays(7),
            currentProfile!));

        var conv = await student.Chat.StartConversationAsync("room-ref-1");

        Assert.That(conv.Room.Id, Is.EqualTo("room-ref-1"));
        Assert.That(await student.Session.GetAccessTokenAsync(), Is.Not.EqualTo(expiredJwt));
    }

    private async Task<SignedInContext> CreateUserClientAsync(string email, string fullName, UserRole role)
    {
        var session = new InMemorySessionStore();
        var services = new ServiceCollection();
        services.AddSingleton<ISessionStore>(session);
        services.ConfigureHttpClientDefaults(builder =>
            builder.ConfigurePrimaryHttpMessageHandler(() => _factory.WebApp.Server.CreateHandler()));
        services.AddClientAdapters(new ApiOptions { BaseUrl = EmulatorApiBase });

        var provider = services.BuildServiceProvider();
        _providers.Add(provider);

        var auth = provider.GetRequiredService<IAuthGateway>();
        await auth.RegisterAsync(new RegisterUserRequest(
            email, Password, fullName, role.ToString(), role == UserRole.Landlord ? "0912345678" : null, AcceptedTerms: true, TermsVersion: "1.0"));
        var tokens = await auth.VerifyEmailAsync(new VerifyEmailRequest(email, _factory.EmailCapture.GetRequiredOtp(email)));
        await session.SaveSessionAsync(tokens);

        return new SignedInContext(tokens.User.Id, session, provider.GetRequiredService<IChatGateway>());
    }

    private void SeedRoom(string landlordId, string roomId)
    {
        using var db = _factory.OpenDatabaseConnection();
        using var cmd = db.Connection.CreateCommand();
        var now = DateTime.UtcNow.ToString("O");
        cmd.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                AddressLine, Ward, District, Latitude, Longitude,
                Status, NeedsReReview, IsSafetyVerified, VerifiedAtUtc, PublishedAtUtc,
                LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, @title, 'BoardingRoom', 1800000, 1800000, 20.0,
                'Tân Thịnh', 'Tân Thịnh', 'TP. Thái Nguyên', 21.5851, 105.8066,
                'Available', 0, 1, @now, @now,
                @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", roomId);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@title", $"Phòng {roomId}");
        cmd.Parameters.AddWithValue("@now", now);
        cmd.ExecuteNonQuery();
    }

    private sealed record SignedInContext(string UserId, InMemorySessionStore Session, IChatGateway Chat);
}
