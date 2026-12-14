using System.Net;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;

namespace RoomToRentRadarUnitTests.ClientAdapters.Gateways;

/// <summary>T12.2 / US12 — <c>reportRoom</c> HTTP gateway contract tests (UC-15, BR-RPT-01..03).</summary>
[TestFixture]
public class HttpReportGatewayTests
{
    private static readonly DateTime FixedCreatedAt = new(2026, 11, 30, 8, 30, 0, DateTimeKind.Utc);

    private static (HttpReportGateway Gateway, StubHttpMessageHandler Stub, HttpClient Client) Create(
        Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var stub = new StubHttpMessageHandler(responder);
        var client = new HttpClient(stub) { BaseAddress = new Uri("http://localhost") };
        return (new HttpReportGateway(client), stub, client);
    }

    private static HttpResponseMessage CreatedReport(string id = "rpt-1") => new(HttpStatusCode.Created)
    {
        Content = new StringContent(
            JsonSerializer.Serialize(
                new ReportCreatedDto(id, ReportStatus.Open, FixedCreatedAt),
                ApiResponseReader.JsonOptions),
            Encoding.UTF8,
            "application/json")
    };

    private static HttpResponseMessage Problem(HttpStatusCode status, string errorCode, string? errorsJson = null)
    {
        var extra = errorsJson is null ? string.Empty : $",\"errors\":{errorsJson}";
        return new HttpResponseMessage(status)
        {
            Content = new StringContent(
                $$"""{"title":"Error","status":{{(int)status}},"errorCode":"{{errorCode}}"{{extra}}}""",
                Encoding.UTF8,
                "application/problem+json")
        };
    }

    [Test]
    public async Task ReportRoomAsync_ValidRequest_PostsCamelCaseJsonWithStringEnumAndReturns201Dto()
    {
        var (gateway, stub, client) = Create(_ => CreatedReport("rpt-42"));
        using var _ = client;

        var result = await gateway.ReportRoomAsync(
            "room-abc-123",
            new CreateReportRequest(ReportReason.IncorrectInformation, "Rent differs from phone call."));

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/rooms/room-abc-123/reports"));
            Assert.That(recorded.BodyAsString, Is.EqualTo("""{"reason":"IncorrectInformation","note":"Rent differs from phone call.","conversationId":null}"""));
            Assert.That(recorded.Authorization, Is.Null, "AuthTokenHandler attaches Bearer, not the gateway.");
            Assert.That(result.Id, Is.EqualTo("rpt-42"));
            Assert.That(result.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(result.CreatedAtUtc, Is.EqualTo(FixedCreatedAt));
        });
    }

    [Test]
    public async Task ReportRoomAsync_RoomIdWithSpecialCharacters_EscapesPathSegment()
    {
        var (gateway, stub, client) = Create(_ => CreatedReport());
        using var _ = client;

        await gateway.ReportRoomAsync("room/with space", new CreateReportRequest(ReportReason.Scam, null));

        var recorded = stub.Requests.Single();
        Assert.That(recorded.Uri.AbsoluteUri, Does.EndWith("/api/rooms/room%2Fwith%20space/reports"));
    }

    [Test]
    public async Task ReportRoomAsync_NullNote_ReturnsCreatedDto()
    {
        var (gateway, stub, client) = Create(_ => CreatedReport("rpt-null-note"));
        using var _ = client;

        var result = await gateway.ReportRoomAsync("room-1", new CreateReportRequest(ReportReason.AlreadyRented, null));

        Assert.Multiple(() =>
        {
            Assert.That(result.Id, Is.EqualTo("rpt-null-note"));
            Assert.That(stub.Requests.Single().BodyAsString, Is.EqualTo("""{"reason":"AlreadyRented","note":null,"conversationId":null}"""));
        });
    }

    [TestCase(HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed)]
    [TestCase(HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized)]
    [TestCase(HttpStatusCode.NotFound, ProblemCodes.RoomNotFound)]
    [TestCase(HttpStatusCode.Conflict, ProblemCodes.AlreadyReported)]
    [TestCase(HttpStatusCode.TooManyRequests, ProblemCodes.RateLimited)]
    public async Task ReportRoomAsync_ProblemDetailsError_ThrowsApiExceptionWithStatusAndErrorCode(
        HttpStatusCode status,
        string errorCode)
    {
        var (gateway, _, client) = Create(_ => Problem(status, errorCode));
        using var __ = client;

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.ReportRoomAsync("room-1", new CreateReportRequest(ReportReason.Scam, null)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(status));
            Assert.That(ex.ErrorCode, Is.EqualTo(errorCode));
        });

        await Task.CompletedTask;
    }

    [Test]
    public async Task ReportRoomAsync_ValidationErrorWithFieldErrors_PreservesFieldErrorsDictionary()
    {
        var (gateway, _, client) = Create(_ =>
            Problem(HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed, """{"note":["Note is required for Other."]}"""));
        using var __ = client;

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.ReportRoomAsync("room-1", new CreateReportRequest(ReportReason.Other, null)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
            Assert.That(ex.ValidationErrors, Is.Not.Null);
            Assert.That(ex.ValidationErrors!, Does.ContainKey("note"));
        });

        await Task.CompletedTask;
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task ReportRoomAsync_BlankRoomId_ThrowsArgumentException(string roomId)
    {
        var (gateway, stub, client) = Create(_ => CreatedReport());
        using var _ = client;

        Assert.ThrowsAsync<ArgumentException>(async () =>
            await gateway.ReportRoomAsync(roomId, new CreateReportRequest(ReportReason.Scam, null)));
        Assert.That(stub.Requests, Is.Empty);

        await Task.CompletedTask;
    }

    [Test]
    public async Task ReportRoomAsync_NullRequest_ThrowsArgumentNullException()
    {
        var (gateway, stub, client) = Create(_ => CreatedReport());
        using var _ = client;

        Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await gateway.ReportRoomAsync("room-1", null!));
        Assert.That(stub.Requests, Is.Empty);

        await Task.CompletedTask;
    }

    [Test]
    public async Task ReportUserAsync_ValidRequest_PostsCamelCaseJsonAndEscapesUserId()
    {
        var (gateway, stub, client) = Create(_ => CreatedReport("rpt-u1"));
        using var _ = client;

        var result = await gateway.ReportUserAsync(
            "user/with space",
            new CreateReportRequest(ReportReason.Harassment, "Abusive messages."));

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Uri.AbsolutePath, Is.EqualTo("/api/users/user%2Fwith%20space/reports"));
            Assert.That(recorded.BodyAsString, Is.EqualTo("""{"reason":"Harassment","note":"Abusive messages.","conversationId":null}"""));
            Assert.That(result.Id, Is.EqualTo("rpt-u1"));
            Assert.That(result.Status, Is.EqualTo(ReportStatus.Open));
        });
    }

    [Test]
    public async Task ReportUserAsync_WithConversationId_SerializesConversationId()
    {
        var (gateway, stub, client) = Create(_ => CreatedReport("rpt-u2"));
        using var _ = client;

        await gateway.ReportUserAsync(
            "user-9",
            new CreateReportRequest(ReportReason.Harassment, "Chat abuse.", "conv-55"));

        Assert.That(
            stub.Requests.Single().BodyAsString,
            Is.EqualTo("""{"reason":"Harassment","note":"Chat abuse.","conversationId":"conv-55"}"""));
    }

    [Test]
    public async Task ListMyReportsAsync_WithFilters_SendsExpectedQueryAndDeserializesPagedMyReports()
    {
        var expectedItem = new MyReportDto(
            Id: "rpt-u1",
            TargetType: ReportTargetType.User,
            TargetId: "landlord-1",
            TargetSummary: "Nguyen Chu Tro",
            Reason: ReportReason.Scam,
            Note: "Deposit scam",
            Status: ReportStatus.ActionTaken,
            CreatedAtUtc: FixedCreatedAt,
            ResolvedAtUtc: FixedCreatedAt.AddHours(2),
            ResolutionNote: "Account locked.");

        var payload = new PagedResult<MyReportDto>([expectedItem], 1, 2, 10);
        var (gateway, stub, client) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(payload, ApiResponseReader.JsonOptions),
                Encoding.UTF8,
                "application/json")
        });
        using var _ = client;

        var result = await gateway.ListMyReportsAsync(
            status: ReportStatus.ActionTaken,
            targetType: ReportTargetType.User,
            pageNumber: 2,
            pageSize: 10);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Path, Is.EqualTo("/api/me/reports"));
            Assert.That(recorded.Uri.Query, Is.EqualTo("?status=ActionTaken&targetType=User&pageNumber=2&pageSize=10"));
            Assert.That(result.TotalCount, Is.EqualTo(1));
            Assert.That(result.Items[0], Is.EqualTo(expectedItem));
        });
    }

    // ----------------------------------------------------------------- T18.4 / US18 Extended Gateway Tests

    [TestCase("")]
    [TestCase("   ")]
    public async Task ReportUserAsync_BlankUserId_ThrowsArgumentExceptionWithoutSendingRequest(string userId)
    {
        var (gateway, stub, client) = Create(_ => CreatedReport());
        using var _ = client;

        Assert.ThrowsAsync<ArgumentException>(async () =>
            await gateway.ReportUserAsync(userId, new CreateReportRequest(ReportReason.Harassment, null)));
        Assert.That(stub.Requests, Is.Empty);

        await Task.CompletedTask;
    }

    [Test]
    public async Task ReportUserAsync_NullRequest_ThrowsArgumentNullExceptionWithoutSendingRequest()
    {
        var (gateway, stub, client) = Create(_ => CreatedReport());
        using var _ = client;

        Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await gateway.ReportUserAsync("user-1", null!));
        Assert.That(stub.Requests, Is.Empty);

        await Task.CompletedTask;
    }

    [TestCase(HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed)]
    [TestCase(HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized)]
    [TestCase(HttpStatusCode.NotFound, ProblemCodes.NotFound)]
    [TestCase(HttpStatusCode.Conflict, ProblemCodes.AlreadyReported)]
    [TestCase(HttpStatusCode.TooManyRequests, ProblemCodes.RateLimited)]
    public async Task ReportUserAsync_ProblemDetailsError_ThrowsApiExceptionWithStatusAndErrorCode(
        HttpStatusCode status,
        string errorCode)
    {
        var (gateway, _, client) = Create(_ => Problem(status, errorCode, """{"note":["Required"]}"""));
        using var __ = client;

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.ReportUserAsync("user-1", new CreateReportRequest(ReportReason.Other, null)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(status));
            Assert.That(ex.ErrorCode, Is.EqualTo(errorCode));
            Assert.That(ex.ValidationErrors, Does.ContainKey("note"));
        });

        await Task.CompletedTask;
    }

    [TestCase(null, null, 1, 20, "?pageNumber=1&pageSize=20")]
    [TestCase(ReportStatus.Open, null, 1, 20, "?status=Open&pageNumber=1&pageSize=20")]
    [TestCase(null, ReportTargetType.Listing, 3, 15, "?targetType=Listing&pageNumber=3&pageSize=15")]
    public async Task ListMyReportsAsync_FilterCombinations_BuildsExpectedQueryString(
        ReportStatus? status,
        ReportTargetType? targetType,
        int pageNumber,
        int pageSize,
        string expectedQuery)
    {
        var payload = new PagedResult<MyReportDto>([], 0, pageNumber, pageSize);
        var (gateway, stub, client) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(payload, ApiResponseReader.JsonOptions),
                Encoding.UTF8,
                "application/json")
        });
        using var _ = client;

        var result = await gateway.ListMyReportsAsync(status, targetType, pageNumber, pageSize);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Path, Is.EqualTo("/api/me/reports"));
            Assert.That(recorded.Uri.Query, Is.EqualTo(expectedQuery));
            Assert.That(result.Items, Is.Empty);
        });
    }

    [TestCase(0, 20)]
    [TestCase(1, 0)]
    [TestCase(-1, 10)]
    public async Task ListMyReportsAsync_OutOfRangePaging_ThrowsArgumentOutOfRangeWithoutSendingRequest(
        int pageNumber,
        int pageSize)
    {
        var (gateway, stub, client) = Create(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var _ = client;

        Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await gateway.ListMyReportsAsync(pageNumber: pageNumber, pageSize: pageSize));
        Assert.That(stub.Requests, Is.Empty);

        await Task.CompletedTask;
    }

    [TestCase(HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed)]
    [TestCase(HttpStatusCode.Unauthorized, ProblemCodes.Unauthorized)]
    public async Task ListMyReportsAsync_ProblemDetailsError_ThrowsApiExceptionWithStatusAndErrorCode(
        HttpStatusCode status,
        string errorCode)
    {
        var (gateway, _, client) = Create(_ => Problem(status, errorCode));
        using var __ = client;

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.ListMyReportsAsync(ReportStatus.Open, ReportTargetType.User));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(status));
            Assert.That(ex.ErrorCode, Is.EqualTo(errorCode));
        });

        await Task.CompletedTask;
    }
}
