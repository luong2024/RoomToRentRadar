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

/// <summary>T12.3 / US12 — <c>listReports</c> and <c>resolveReport</c> HTTP gateway contract tests (UC-42, BR-RPT-04..05).</summary>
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
        status == ReportStatus.Open ? null : "Suspended until verified.");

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
    public async Task ListReportsAsync_WithTargetType_IncludesTargetTypeQueryParameter()
    {
        var (gateway, stub, client) = Create(_ => JsonResponse(new PagedResult<ReportDto>([], 0, 1, 20)));
        using var _ = client;

        await gateway.ListReportsAsync(status: ReportStatus.Open, pageNumber: 1, pageSize: 20, targetType: ReportTargetType.User);

        var recorded = stub.Requests.Single();
        Assert.That(recorded.Uri.Query, Is.EqualTo("?status=Open&targetType=User&pageNumber=1&pageSize=20"));
    }

    [Test]
    public async Task ResolveReportAsync_ValidRequest_PostsCamelCaseJsonAndReturnsUpdatedDto()
    {
        var (gateway, stub, client) = Create(_ => JsonResponse(SampleReport(ReportStatus.ActionTaken)));
        using var _ = client;

        var result = await gateway.ResolveReportAsync(
            "rpt-1",
            new ResolveReportRequest(ReportResolution.ActionTaken, "Suspended until verified.", true));

        var recorded = stub.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(recorded.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(recorded.Path, Is.EqualTo("/api/admin/reports/rpt-1/resolve"));
            Assert.That(recorded.BodyAsString, Is.EqualTo("""{"resolution":"ActionTaken","note":"Suspended until verified.","suspendListing":true,"lockUser":false}"""));
            Assert.That(result.Status, Is.EqualTo(ReportStatus.ActionTaken));
        });
    }

    [Test]
    public async Task ResolveReportAsync_ReportIdWithSpecialCharacters_EscapesPathSegment()
    {
        var (gateway, stub, client) = Create(_ => JsonResponse(SampleReport(ReportStatus.Dismissed)));
        using var _ = client;

        await gateway.ResolveReportAsync("rpt/with space", new ResolveReportRequest(ReportResolution.Dismissed, "Not valid", false));

        var recorded = stub.Requests.Single();
        Assert.That(recorded.Uri.AbsolutePath, Is.EqualTo("/api/admin/reports/rpt%2Fwith%20space/resolve"));
    }

    [Test]
    public async Task ResolveReportAsync_WhenConflict_ThrowsApiExceptionWithProblemCode()
    {
        var (gateway, _, client) = Create(_ => Problem(HttpStatusCode.Conflict, ProblemCodes.ConcurrencyConflict));
        using var _ = client;

        var ex = Assert.ThrowsAsync<ApiException>(async () =>
            await gateway.ResolveReportAsync("rpt-1", new ResolveReportRequest(ReportResolution.Dismissed, "Note", false)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(ex.ErrorCode, Is.EqualTo(ProblemCodes.ConcurrencyConflict));
        });
    }
}
