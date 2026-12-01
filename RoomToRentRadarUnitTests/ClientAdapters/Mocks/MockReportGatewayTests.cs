using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;

namespace RoomToRentRadarUnitTests.ClientAdapters.Mocks;

/// <summary>T12.2 / US12 — Debug-only <see cref="MockReportGateway"/> business-rule fidelity tests (BR-RPT-01..03, UC-15).</summary>
[TestFixture]
public class MockReportGatewayTests
{
    private static AuthTokensDto MakeTokens(string userId) => new(
        "access-" + userId,
        "refresh-" + userId,
        DateTime.UtcNow.AddMinutes(30),
        DateTime.UtcNow.AddDays(7),
        new UserProfileDto(userId, $"{userId}@ictu.edu.vn", "Test Student", "Student", "Local", null, null, true, DateTime.UtcNow));

    [Test]
    public async Task ReportRoomAsync_ValidNonOtherWithoutNote_ReturnsOpenReportCreatedDto()
    {
        var fixedUtc = new DateTime(2026, 11, 30, 2, 0, 0, DateTimeKind.Utc);
        var gateway = new MockReportGateway(null, () => fixedUtc);

        var created = await gateway.ReportRoomAsync("seed-z115", new CreateReportRequest(ReportReason.Scam, null));

        Assert.Multiple(() =>
        {
            Assert.That(created.Id, Is.Not.Empty);
            Assert.That(created.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(created.CreatedAtUtc, Is.EqualTo(fixedUtc));
        });
    }

    [Test]
    public async Task ReportRoomAsync_OtherWithValidNote_ReturnsOpenReport()
    {
        var gateway = new MockReportGateway();

        var created = await gateway.ReportRoomAsync(
            "seed-z115",
            new CreateReportRequest(ReportReason.Other, "Fake photos from another province."));

        Assert.That(created.Status, Is.EqualTo(ReportStatus.Open));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("    ")]
    public async Task ReportRoomAsync_OtherWithoutNote_Throws400ValidationFailed(string? note)
    {
        var gateway = new MockReportGateway();

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.ReportRoomAsync("seed-z115", new CreateReportRequest(ReportReason.Other, note)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(ex.ValidationErrors, Is.Not.Null);
            Assert.That(ex.ValidationErrors!, Does.ContainKey("note"));
        });

        await Task.CompletedTask;
    }

    [Test]
    public async Task ReportRoomAsync_NoteAt500Chars_Succeeds_AndAt501Chars_Throws400ValidationFailed()
    {
        var gateway = new MockReportGateway();

        var ok = await gateway.ReportRoomAsync("room-500", new CreateReportRequest(ReportReason.Other, new string('a', 500)));
        Assert.That(ok.Status, Is.EqualTo(ReportStatus.Open));

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.ReportRoomAsync("room-501", new CreateReportRequest(ReportReason.Other, new string('a', 501))));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        });
    }

    [Test]
    public async Task ReportRoomAsync_InvalidEnumReason_Throws400ValidationFailed()
    {
        var gateway = new MockReportGateway();

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.ReportRoomAsync("seed-z115", new CreateReportRequest((ReportReason)999, "bad enum")));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        });

        await Task.CompletedTask;
    }

    [Test]
    public async Task ReportRoomAsync_DuplicateOpenReportSameUserAndRoom_Throws409AlreadyReported()
    {
        var gateway = new MockReportGateway();
        await gateway.ReportRoomAsync("seed-z115", new CreateReportRequest(ReportReason.AlreadyRented, null));

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.ReportRoomAsync("seed-z115", new CreateReportRequest(ReportReason.Duplicate, null)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.AlreadyReported));
        });
    }

    [Test]
    public async Task ReportRoomAsync_SameRoomDifferentUsers_AllowsBoth()
    {
        var store = new InMemorySessionStore();
        var gateway = new MockReportGateway(store);

        await store.SaveSessionAsync(MakeTokens("student-1"));
        var first = await gateway.ReportRoomAsync("seed-z115", new CreateReportRequest(ReportReason.Scam, null));

        await store.SaveSessionAsync(MakeTokens("student-2"));
        var second = await gateway.ReportRoomAsync("seed-z115", new CreateReportRequest(ReportReason.Scam, null));

        Assert.That(first.Id, Is.Not.EqualTo(second.Id));
    }

    [Test]
    public async Task ReportRoomAsync_UnauthenticatedWhenSessionStoreProvided_Throws401Unauthorized()
    {
        var store = new InMemorySessionStore();
        var gateway = new MockReportGateway(store);

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.ReportRoomAsync("seed-z115", new CreateReportRequest(ReportReason.Scam, null)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.Unauthorized));
        });

        await Task.CompletedTask;
    }

    [Test]
    public async Task ReportRoomAsync_EleventhReportSameCalendarDay_Throws429RateLimited_AndResetsNextDay()
    {
        var currentUtc = new DateTime(2026, 11, 30, 16, 30, 0, DateTimeKind.Utc); // 23:30 Asia/Ho_Chi_Minh
        var gateway = new MockReportGateway(null, () => currentUtc);

        for (var i = 1; i <= MockReportGateway.DailyReportLimit; i++)
        {
            await gateway.ReportRoomAsync($"room-{i}", new CreateReportRequest(ReportReason.Duplicate, null));
        }

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.ReportRoomAsync("room-11", new CreateReportRequest(ReportReason.Duplicate, null)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
            Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.RateLimited));
        });

        // 45 minutes later = 00:15 next calendar day in Asia/Ho_Chi_Minh (UTC+7).
        currentUtc = currentUtc.AddMinutes(45);
        var nextDay = await gateway.ReportRoomAsync("room-11", new CreateReportRequest(ReportReason.Duplicate, null));
        Assert.That(nextDay.Status, Is.EqualTo(ReportStatus.Open));
    }

    [Test]
    public async Task ReportRoomAsync_MissingRoom_Throws404RoomNotFound()
    {
        var gateway = new MockReportGateway(null, null, new HashSet<string>(StringComparer.Ordinal) { "seed-z115" });

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.ReportRoomAsync("non-existent-room", new CreateReportRequest(ReportReason.Scam, null)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.RoomNotFound));
        });

        await Task.CompletedTask;
    }

    [Test]
    public async Task ReportRoomAsync_MissingPrefixSentinel_Throws404RoomNotFound()
    {
        var gateway = new MockReportGateway();

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.ReportRoomAsync("missing-room-404", new CreateReportRequest(ReportReason.Scam, null)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.RoomNotFound));
        });

        await Task.CompletedTask;
    }
}
