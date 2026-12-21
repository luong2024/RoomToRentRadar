using System.Net;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.Moderation;
using RoomToRentRadar.Services.Moderation;

namespace RoomToRentRadarUnitTests.Features.Moderation;

[TestFixture]
public sealed class AdminReportModerationServiceTests
{
    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request);
    }

    private static (AdminModerationService Service, List<HttpRequestMessage> Requests, List<string?> RequestBodies) CreateRealService(
        Func<HttpRequestMessage, string?, HttpResponseMessage> handlerFactory)
    {
        var requests = new List<HttpRequestMessage>();
        var bodies = new List<string?>();
        var handler = new StubHttpMessageHandler(async req =>
        {
            requests.Add(req);
            var body = req.Content is null ? null : await req.Content.ReadAsStringAsync();
            bodies.Add(body);
            return handlerFactory(req, body);
        });
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var apiClient = new ApiClient(httpClient);
        return (new AdminModerationService(apiClient), requests, bodies);
    }

    [Test]
    public async Task GetModerationReportsAsync_BuildsExpectedQueryAndParsesNumericAndStringEnums()
    {
        var reporter1 = Guid.NewGuid();
        var reporter2 = Guid.NewGuid();
        var landlord1 = Guid.NewGuid();
        var payloadJson = $$"""
        {
          "items": [
            {
              "reportId": "report:111",
              "roomId": "room-1",
              "roomTitleSnapshot": "Phòng trọ nghi lừa đảo",
              "roomLandlordId": "{{landlord1}}",
              "reporterUserId": "{{reporter1}}",
              "reason": 2,
              "note": "Yêu cầu chuyển cọc trước khi xem phòng",
              "status": 0,
              "createdAtUtc": "2026-12-10T08:00:00Z",
              "updatedAtUtc": "2026-12-10T08:00:00Z",
              "reviewedByUserId": null,
              "reviewedAtUtc": null,
              "resolutionNote": null,
              "eTag": "\"etag-1\""
            },
            {
              "reportId": "report:222",
              "roomId": "room-2",
              "roomTitleSnapshot": "Phòng sai giá",
              "roomLandlordId": null,
              "reporterUserId": "{{reporter2}}",
              "reason": "InaccurateInfo",
              "note": null,
              "status": "InReview",
              "createdAtUtc": "2026-12-11T09:00:00Z",
              "updatedAtUtc": "2026-12-11T09:30:00Z",
              "reviewedByUserId": null,
              "reviewedAtUtc": null,
              "resolutionNote": null,
              "eTag": "\"etag-2\""
            }
          ],
          "page": 1,
          "pageSize": 20,
          "totalCount": 25
        }
        """;

        var (service, requests, _) = CreateRealService((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
        });

        var result = await service.GetModerationReportsAsync(ModerationReportStatus.Pending, page: 1, pageSize: 20);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.TotalCount, Is.EqualTo(25));
            Assert.That(result.HasMorePages, Is.True);
            Assert.That(result.Items, Has.Count.EqualTo(2));
            Assert.That(result.Items[0].Reason, Is.EqualTo(ModerationReportReason.SuspectedScam));
            Assert.That(result.Items[0].Status, Is.EqualTo(ModerationReportStatus.Pending));
            Assert.That(result.Items[0].ETag, Is.EqualTo("\"etag-1\""));
            Assert.That(result.Items[1].Reason, Is.EqualTo(ModerationReportReason.InaccurateInfo));
            Assert.That(result.Items[1].Status, Is.EqualTo(ModerationReportStatus.InReview));
            Assert.That(requests, Has.Count.EqualTo(1));
            Assert.That(requests[0].Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(requests[0].RequestUri!.PathAndQuery, Is.EqualTo("/api/v1/moderation/reports?status=Pending&page=1&pageSize=20"));
        });
    }

    [Test]
    public async Task GetModerationReportsAsync_WhenStatusIsNull_SendsStatusAllQueryParameter()
    {
        var (service, requests, _) = CreateRealService((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"items":[],"page":2,"pageSize":10,"totalCount":0}""", Encoding.UTF8, "application/json")
        });

        var result = await service.GetModerationReportsAsync(status: null, page: 2, pageSize: 10);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(requests[0].RequestUri!.PathAndQuery, Is.EqualTo("/api/v1/moderation/reports?status=all&page=2&pageSize=10"));
        });
    }

    [Test]
    public async Task ReviewReportAsync_SendsPatchWithExpectedPayloadAndParsesUpdatedReport()
    {
        var reviewerId = Guid.NewGuid();
        var responseJson = $$"""
        {
          "reportId": "report:abc",
          "roomId": "room-10",
          "roomTitleSnapshot": "Phòng trọ ICTU",
          "roomLandlordId": null,
          "reporterUserId": "{{Guid.NewGuid()}}",
          "reason": 1,
          "note": "Giá sai",
          "status": 3,
          "createdAtUtc": "2026-12-10T08:00:00Z",
          "updatedAtUtc": "2026-12-10T10:00:00Z",
          "reviewedByUserId": "{{reviewerId}}",
          "reviewedAtUtc": "2026-12-10T10:00:00Z",
          "resolutionNote": "Đã kiểm tra, thông tin chính xác",
          "eTag": "\"etag-new\""
        }
        """;

        var (service, requests, bodies) = CreateRealService((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        });

        var result = await service.ReviewReportAsync(
            reportId: "report:abc",
            roomId: "room-10",
            targetStatus: ModerationReportStatus.Dismissed,
            resolutionNote: "  Đã kiểm tra, thông tin chính xác  ",
            expectedETag: "\"etag-old\"");

        using var doc = JsonDocument.Parse(bodies[0]!);
        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Report, Is.Not.Null);
            Assert.That(result.Report!.Status, Is.EqualTo(ModerationReportStatus.Dismissed));
            Assert.That(requests[0].Method, Is.EqualTo(HttpMethod.Patch));
            Assert.That(requests[0].RequestUri!.AbsolutePath, Is.EqualTo("/api/v1/moderation/reports/report%3Aabc"));
            Assert.That(doc.RootElement.GetProperty("roomId").GetString(), Is.EqualTo("room-10"));
            Assert.That(doc.RootElement.GetProperty("status").GetInt32(), Is.EqualTo((int)ModerationReportStatus.Dismissed));
            Assert.That(doc.RootElement.GetProperty("resolutionNote").GetString(), Is.EqualTo("Đã kiểm tra, thông tin chính xác"));
            Assert.That(doc.RootElement.GetProperty("expectedETag").GetString(), Is.EqualTo("\"etag-old\""));
        });
    }

    [Test]
    public async Task ReviewReportAsync_WhenClosingWithoutResolutionNote_ReturnsValidationErrorWithoutCallingApi()
    {
        var (service, requests, _) = CreateRealService((_, _) => new HttpResponseMessage(HttpStatusCode.OK));

        var result = await service.ReviewReportAsync("report:1", "room-1", ModerationReportStatus.Resolved, "   ");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorKind, Is.EqualTo(AdminModerationErrorKind.Validation));
            Assert.That(requests, Is.Empty);
        });
    }

    [Test]
    public async Task ReviewReportAsync_WhenServerReturnsConflict_ReturnsConflictAndRequiresRefresh()
    {
        var (service, _, _) = CreateRealService((_, _) => new HttpResponseMessage(HttpStatusCode.Conflict));

        var result = await service.ReviewReportAsync("report:1", "room-1", ModerationReportStatus.InReview);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorKind, Is.EqualTo(AdminModerationErrorKind.Conflict));
            Assert.That(result.RequiresQueueRefresh, Is.True);
        });
    }

    [Test]
    public async Task RemoveReportedListingAsync_SendsPostAndParsesResultIncludingResolvedReportsCount()
    {
        var adminId = Guid.NewGuid();
        var responseJson = $$"""
        {
          "roomId": "room-99",
          "campusId": "campus-ictu",
          "title": "Phòng trọ vi phạm",
          "status": "Pending",
          "moderationStatus": 4,
          "isVerified": false,
          "isPublished": false,
          "removalReason": "Tin giả mạo có dấu hiệu lừa đảo",
          "removedByAdminId": "{{adminId}}",
          "removedAtUtc": "2026-12-12T10:00:00Z",
          "resolvedReportsCount": 3
        }
        """;

        var (service, requests, bodies) = CreateRealService((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        });

        var result = await service.RemoveReportedListingAsync(
            "room-99",
            "  Tin giả mạo có dấu hiệu lừa đảo  ",
            reportId: "report:99",
            expectedReportETag: "\"etag-99\"");

        using var doc = JsonDocument.Parse(bodies[0]!);
        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Result, Is.Not.Null);
            Assert.That(result.Result!.ModerationStatus, Is.EqualTo(RoomModerationStatus.Removed));
            Assert.That(result.Result.ResolvedReportsCount, Is.EqualTo(3));
            Assert.That(requests[0].Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(requests[0].RequestUri!.AbsolutePath, Is.EqualTo("/api/v1/admin/rooms/room-99/remove"));
            Assert.That(doc.RootElement.GetProperty("removalReason").GetString(), Is.EqualTo("Tin giả mạo có dấu hiệu lừa đảo"));
            Assert.That(doc.RootElement.GetProperty("reportId").GetString(), Is.EqualTo("report:99"));
            Assert.That(doc.RootElement.GetProperty("expectedReportETag").GetString(), Is.EqualTo("\"etag-99\""));
        });
    }

    [Test]
    public async Task RemoveReportedListingAsync_WhenReasonTooShort_ReturnsValidationErrorWithoutCallingApi()
    {
        var (service, requests, _) = CreateRealService((_, _) => new HttpResponseMessage(HttpStatusCode.OK));

        var result = await service.RemoveReportedListingAsync("room-99", "1234");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorKind, Is.EqualTo(AdminModerationErrorKind.Validation));
            Assert.That(requests, Is.Empty);
        });
    }

    [Test]
    public async Task RemoveReportedListingAsync_WhenServerReturnsConflict_ReturnsConflictAndRequiresRefresh()
    {
        var (service, _, _) = CreateRealService((_, _) => new HttpResponseMessage(HttpStatusCode.Conflict));

        var result = await service.RemoveReportedListingAsync("room-99", "Lý do hợp lệ trên 5 ký tự");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorKind, Is.EqualTo(AdminModerationErrorKind.Conflict));
            Assert.That(result.RequiresQueueRefresh, Is.True);
        });
    }

    [Test]
    public async Task GetAdminRoomDetailAsync_FetchesAdminEndpointAndParsesRemovedListing()
    {
        var responseJson = """
        {
          "id": "room-hidden-1",
          "campusId": "campus-ictu",
          "title": "Phòng đã bị gỡ",
          "description": "Mô tả chi tiết",
          "price": 1700000,
          "deposit": 500000,
          "currency": "VND",
          "area": 20,
          "roomType": "BoardingRoom",
          "address": "Ngõ 89 Z115",
          "thumbnailUrl": null,
          "imageUrls": [],
          "amenities": ["Wi-Fi"],
          "houseRules": ["Không ồn"],
          "latitude": null,
          "longitude": null,
          "landlordId": null,
          "landlordName": "Chủ trọ A",
          "landlordEmail": "chutro@test.vn",
          "landlordPhone": "0912345678",
          "status": "Available",
          "moderationStatus": 4,
          "isVerified": false,
          "isPublished": false,
          "requiresAdminApproval": false,
          "rejectionReason": null,
          "removalReason": "Vi phạm chính sách",
          "removedAtUtc": "2026-12-15T10:00:00Z",
          "createdAt": "2026-12-01T10:00:00Z",
          "lastUpdatedAt": null
        }
        """;

        var (service, requests, _) = CreateRealService((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        });

        var result = await service.GetAdminRoomDetailAsync("room-hidden-1");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Room, Is.Not.Null);
            Assert.That(result.Room!.ModerationStatus, Is.EqualTo(RoomModerationStatus.Removed));
            Assert.That(result.Room.RemovalReason, Is.EqualTo("Vi phạm chính sách"));
            Assert.That(requests[0].Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(requests[0].RequestUri!.AbsolutePath, Is.EqualTo("/api/v1/admin/rooms/room-hidden-1"));
        });
    }
}
