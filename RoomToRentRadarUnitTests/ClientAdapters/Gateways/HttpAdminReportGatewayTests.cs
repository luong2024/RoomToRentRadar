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

[TestFixture]
public class HttpAdminReportGatewayTests
{
    private static readonly DateTime FixedCreatedAt = new(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc);

    private static (HttpAdminGateway Gateway, StubHttpMessageHandler Stub, HttpClient Client) Create(
        Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var stub = new StubHttpMessageHandler(responder);
        var client = new HttpClient(stub) { BaseAddress = new Uri("http://localhost") };
        return (new HttpAdminGateway(client), stub, client);
    }

    private static HttpResponseMessage JsonResponse<T>(T payload, HttpStatusCode status = HttpStatusCode.OK) => new(status)
    {
        Content = new StringContent(
            JsonSerializer.Serialize(payload, ApiResponseReader.JsonOptions),
            Encoding.UTF8,
            "application/json")
    };

    private static HttpResponseMessage Problem(HttpStatusCode status, string errorCode) => new(status)
    {
        Content = new StringContent(
            $$"""{"title":"Error","status":{{(int)status}},"errorCode":"{{errorCode}}"}""",
            Encoding.UTF8,
            "application/problem+json")
    };

    private static ReportDto SampleReport(ReportStatus status = ReportStatus.Open) => new(
        "rpt-1",
        "room-1",
        "Cheap room near ICTU",
        ListingStatus.Available,
        "u-1",
        "Lê Minh",
        ReportReason.Scam,
        "Landlord asked for deposit.",
        status,
        true,
        FixedCreatedAt,
        status == ReportStatus.Open ? null : FixedCreatedAt.AddHours(1),
        status == ReportStatus.Open ? null : "Suspended until verified.",
        ReportTargetType.Listing,
        null,
        null,
        null,
        status == ReportStatus.ActionTaken ? ReportEnforcementAction.SuspendListing : null,
        null,
        status == ReportStatus.Open ? 1 : 2);

    [Test]
    public async Task ListReportsAsync_WithStatusAndPaging_SendsExpectedQueryAndReadsPagedResult()
    {
        var (gateway, stub, client) = Create(_ => JsonResponse(new PagedResult<ReportDto>([SampleReport()], 1, 2, 10)));
        using var _ = client;

        var result = await gateway.ListReportsAsync(ReportStatus.Open, pageNumber: 2, pageSize: 10);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Path, Is.EqualTo("/api/admin/reports"));
            Assert.That(recorded.Uri.Query, Is.EqualTo("?status=Open&pageNumber=2&pageSize=10"));
            Assert.That(result.Items, Has.Count.EqualTo(1));
            Assert.That(result.Items[0].Id, Is.EqualTo("rpt-1"));
        });
    }

    [Test]
    public async Task ListReportsAsync_WithoutStatus_OmitsStatusQueryParameter()
    {
        var (gateway, stub, client) = Create(_ => JsonResponse(new PagedResult<ReportDto>([], 0, 1, 20)));
        using var _ = client;

        await gateway.ListReportsAsync();

        var recorded = stub.Requests.Single();
        Assert.That(recorded.Uri.Query, Is.EqualTo("?pageNumber=1&pageSize=20"));
    }

    [Test]
    public async Task ListReportsAsync_WithTargetTypeAndReason_IncludesBothQueryParameters()
    {
        var (gateway, stub, client) = Create(_ => JsonResponse(new PagedResult<ReportDto>([], 0, 1, 20)));
        using var _ = client;

        await gateway.ListReportsAsync(
            status: ReportStatus.Open,
            pageNumber: 1,
            pageSize: 20,
            targetType: ReportTargetType.User,
            reason: ReportReason.Harassment);

        var recorded = stub.Requests.Single();
        Assert.That(recorded.Uri.Query, Is.EqualTo("?status=Open&targetType=User&reason=Harassment&pageNumber=1&pageSize=20"));
    }

    [Test]
    public async Task GetReportDetailAsync_ValidId_GetsDetailAndRewritesLoopbackCoverThumbUrl()
    {
        var payload = new ReportDetailDto(
            Id: "rpt-1",
            TargetType: ReportTargetType.Listing,
            Reason: ReportReason.Scam,
            Note: "Deposit scam",
            Status: ReportStatus.Open,
            IsHighPriority: true,
            ViolationHistoryCount: 2,
            OpenReportsCount: 3,
            Reporter: new ReportReporterContextDto("u-1", "Lê Minh", "minh@example.com", UserRole.Student),
            Listing: new ReportListingContextDto(
                "room-1",
                "Cheap room",
                ListingStatus.Available,
                1_800_000,
                "12 Z115, Quyet Thang, TP. Thai Nguyen",
                "http://localhost:5000/media/rooms/room-1/thumb.jpg",
                "ll-1",
                "Chủ Trọ",
                "ll@example.com",
                "0912345678",
                true,
                false),
            TargetUser: null,
            ChatSnippet: null,
            ResolvedByUserId: null,
            ResolvedByUserName: null,
            EnforcementAction: null,
            ResolutionNote: null,
            CreatedAtUtc: FixedCreatedAt,
            ResolvedAtUtc: null,
            Version: 3);

        var stub = new StubHttpMessageHandler(_ => JsonResponse(payload));
        using var client = new HttpClient(stub) { BaseAddress = new Uri("http://10.0.2.2:5000") };
        var gateway = new HttpAdminGateway(client);

        var detail = await gateway.GetReportDetailAsync("rpt-1");

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(recorded.Path, Is.EqualTo("/api/admin/reports/rpt-1"));
            Assert.That(detail.ViolationHistoryCount, Is.EqualTo(2));
            Assert.That(detail.Version, Is.EqualTo(3));
            Assert.That(detail.Listing!.CoverThumbUrl, Is.EqualTo("http://10.0.2.2:5000/media/rooms/room-1/thumb.jpg"));
        });
    }

    [Test]
    public async Task ResolveReportAsync_ValidRequest_SendsStrongIfMatchAndCamelCaseJson()
    {
        var (gateway, stub, client) = Create(_ => JsonResponse(SampleReport(ReportStatus.ActionTaken)));
        using var _ = client;

        var result = await gateway.ResolveReportAsync(
            "rpt-1",
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Suspended until verified."),
            expectedVersion: 1);

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/admin/reports/rpt-1/resolve"));
            Assert.That(recorded.Headers["If-Match"].Single(), Is.EqualTo("\"1\""));
            Assert.That(recorded.BodyAsString, Is.EqualTo("""{"resolution":"ActionTaken","action":"SuspendListing","note":"Suspended until verified."}"""));
            Assert.That(result.Status, Is.EqualTo(ReportStatus.ActionTaken));
        });
    }

    [Test]
    public async Task ResolveReportAsync_ReportIdWithSpecialCharacters_EscapesPathSegment()
    {
        var (gateway, stub, client) = Create(_ => JsonResponse(SampleReport(ReportStatus.Dismissed)));
        using var _ = client;

        await gateway.ResolveReportAsync(
            "rpt/with space",
            new ResolveReportRequest(ReportResolution.Dismissed, null, null),
            expectedVersion: 2);

        var recorded = stub.Requests.Single();
        Assert.That(recorded.Uri.AbsolutePath, Is.EqualTo("/api/admin/reports/rpt%2Fwith%20space/resolve"));
    }

    [Test]
    public void ResolveReportAsync_NonPositiveExpectedVersion_ThrowsArgumentOutOfRangeException()
    {
        var (gateway, _, client) = Create(_ => JsonResponse(SampleReport(ReportStatus.Dismissed)));
        using var _ = client;

        Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await gateway.ResolveReportAsync("rpt-1", new ResolveReportRequest(ReportResolution.Dismissed), expectedVersion: 0));
    }

    [Test]
    public async Task ResolveReportAsync_WhenPreconditionFailed_ThrowsApiExceptionWithEtagMismatch()
    {
        var (gateway, _, client) = Create(_ => Problem(HttpStatusCode.PreconditionFailed, ProblemCodes.EtagMismatch));
        using var _ = client;

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.ResolveReportAsync("rpt-1", new ResolveReportRequest(ReportResolution.Dismissed, null, "Note"), expectedVersion: 1));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.PreconditionFailed));
            Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.EtagMismatch));
        });
    }
}
