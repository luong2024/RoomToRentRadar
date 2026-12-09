using System.Net;
using System.Text;
using System.Text.Json;
using Moq;
using NUnit.Framework;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.Moderation;
using RoomToRentRadar.Services.Moderation;

namespace RoomToRentRadarUnitTests.Features.Moderation;

[TestFixture]
public sealed class AdminModerationServiceTests
{
    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> syncResponder)
            : this(req => Task.FromResult(syncResponder(req)))
        {
        }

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
    public async Task GetPendingRoomsAsync_BuildsExpectedQueryAndParsesPagedResultWithNumericAndStringModerationStatus()
    {
        var roomId1 = Guid.NewGuid().ToString("N");
        var roomId2 = Guid.NewGuid().ToString("D");
        var landlordId = Guid.NewGuid();
        var payloadJson = $$"""
        {
          "items": [
            {
              "id": "{{roomId1}}",
              "campusId": "campus-ictu",
              "title": "Phòng trọ Z115 mới xây",
              "description": "Đầy đủ nội thất",
              "price": 1800000,
              "deposit": 500000,
              "currency": "VND",
              "area": 22.5,
              "roomType": "BoardingRoom",
              "address": "Ngõ 89 Z115",
              "thumbnailUrl": "https://img.test/1.jpg",
              "imageUrls": ["https://img.test/1.jpg", "https://img.test/2.jpg"],
              "amenities": ["Điều hòa", "Wi-Fi"],
              "houseRules": ["Không hút thuốc"],
              "latitude": 21.5852,
              "longitude": 105.8073,
              "landlordId": "{{landlordId}}",
              "landlordName": "Nguyễn Văn A",
              "landlordEmail": "chutro@test.vn",
              "landlordPhone": "0912345678",
              "status": "Pending",
              "moderationStatus": 0,
              "createdAt": "2026-12-01T08:00:00Z",
              "lastUpdatedAt": null
            },
            {
              "id": "{{roomId2}}",
              "campusId": "campus-ictu",
              "title": "Căn hộ mini Quyết Thắng",
              "description": "",
              "price": 2500000,
              "deposit": null,
              "currency": "VND",
              "area": 30,
              "roomType": "MiniApartment",
              "address": "Đường Quyết Thắng",
              "thumbnailUrl": null,
              "imageUrls": [],
              "amenities": [],
              "houseRules": [],
              "latitude": null,
              "longitude": null,
              "landlordId": null,
              "landlordName": null,
              "landlordEmail": null,
              "landlordPhone": "0987654321",
              "status": "Pending",
              "moderationStatus": "Pending",
              "createdAt": "2026-12-02T09:30:00Z",
              "lastUpdatedAt": null
            }
          ],
          "page": 2,
          "pageSize": 10,
          "totalCount": 25
        }
        """;

        var (service, requests, _) = CreateRealService((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
        });

        var result = await service.GetPendingRoomsAsync("campus-ictu", page: 2, pageSize: 10, sortOrder: "desc");

        Assert.Multiple(() =>
        {
            Assert.That(requests, Has.Count.EqualTo(1));
            Assert.That(requests[0].Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(requests[0].RequestUri!.PathAndQuery,
                Is.EqualTo("/api/v1/admin/rooms/pending?campusId=campus-ictu&page=2&pageSize=10&sortOrder=desc"));

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Page, Is.EqualTo(2));
            Assert.That(result.PageSize, Is.EqualTo(10));
            Assert.That(result.TotalCount, Is.EqualTo(25));
            Assert.That(result.HasMorePages, Is.True);
            Assert.That(result.Items, Has.Count.EqualTo(2));

            Assert.That(result.Items[0].Id, Is.EqualTo(roomId1));
            Assert.That(result.Items[0].ModerationStatus, Is.EqualTo(RoomModerationStatus.Pending));
            Assert.That(result.Items[0].LandlordName, Is.EqualTo("Nguyễn Văn A"));
            Assert.That(result.Items[0].Amenities, Is.EqualTo(new[] { "Điều hòa", "Wi-Fi" }));
            Assert.That(result.Items[1].ModerationStatus, Is.EqualTo(RoomModerationStatus.Pending));
        });
    }

    [Test]
    public async Task GetPendingRoomsAsync_WhenCampusIsNullOrAll_OmitsCampusQueryParam()
    {
        var (service, requests, _) = CreateRealService((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"items":[],"page":1,"pageSize":20,"totalCount":0}""", Encoding.UTF8, "application/json")
        });

        var nullResult = await service.GetPendingRoomsAsync(null, page: 1, pageSize: 20, sortOrder: "asc");
        var allResult = await service.GetPendingRoomsAsync("all", page: 1, pageSize: 20, sortOrder: "asc");

        Assert.Multiple(() =>
        {
            Assert.That(nullResult.IsSuccess, Is.True);
            Assert.That(allResult.IsSuccess, Is.True);
            Assert.That(requests[0].RequestUri!.PathAndQuery, Is.EqualTo("/api/v1/admin/rooms/pending?page=1&pageSize=20&sortOrder=asc"));
            Assert.That(requests[1].RequestUri!.PathAndQuery, Is.EqualTo("/api/v1/admin/rooms/pending?page=1&pageSize=20&sortOrder=asc"));
        });
    }

    [TestCase(0, 20, "asc")]
    [TestCase(1, 0, "asc")]
    [TestCase(1, 101, "asc")]
    [TestCase(1, 20, "invalid")]
    public async Task GetPendingRoomsAsync_WithInvalidQueryParameters_ReturnsValidationFailureWithoutHttpCall(
        int page, int pageSize, string sortOrder)
    {
        var mockApi = new Mock<IApiClient>(MockBehavior.Strict);
        var service = new AdminModerationService(mockApi.Object);

        var result = await service.GetPendingRoomsAsync("campus-ictu", page, pageSize, sortOrder);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorKind, Is.EqualTo(AdminModerationErrorKind.Validation));
        });
        mockApi.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ApproveRoomAsync_WithGuid_PostsToApproveEndpointAndParsesDecision()
    {
        var roomId = Guid.NewGuid();
        var moderatorId = Guid.NewGuid();
        var responseJson = $$"""
        {
          "roomId": "{{roomId:D}}",
          "campusId": "campus-ictu",
          "title": "Phòng trọ sạch đẹp gần ICTU",
          "status": "Available",
          "moderationStatus": 1,
          "isVerified": true,
          "moderatedBy": "{{moderatorId:D}}",
          "moderatedAt": "2026-12-07T03:00:00Z",
          "rejectionReason": null
        }
        """;

        var (service, requests, _) = CreateRealService((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        });

        var result = await service.ApproveRoomAsync(roomId);

        Assert.Multiple(() =>
        {
            Assert.That(requests, Has.Count.EqualTo(1));
            Assert.That(requests[0].Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(requests[0].RequestUri!.PathAndQuery, Is.EqualTo($"/api/v1/admin/rooms/{roomId:D}/approve"));

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Decision, Is.Not.Null);
            Assert.That(result.Decision!.ModerationStatus, Is.EqualTo(RoomModerationStatus.Approved));
            Assert.That(result.Decision.IsVerified, Is.True);
            Assert.That(result.Decision.Status, Is.EqualTo("Available"));
        });
    }

    [Test]
    public async Task RejectRoomAsync_WithValidReason_PostsTrimmedReasonBodyAndParsesDecision()
    {
        var roomId = Guid.NewGuid();
        var moderatorId = Guid.NewGuid();
        var responseJson = $$"""
        {
          "roomId": "{{roomId:D}}",
          "campusId": "campus-ictu",
          "title": "Phòng trọ mẫu",
          "status": "Pending",
          "moderationStatus": "Rejected",
          "isVerified": false,
          "moderatedBy": "{{moderatorId:D}}",
          "moderatedAt": "2026-12-07T03:05:00Z",
          "rejectionReason": "Ảnh mờ và thiếu thông tin diện tích"
        }
        """;

        var (service, requests, bodies) = CreateRealService((_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
        });

        var result = await service.RejectRoomAsync(roomId, "  Ảnh mờ và thiếu thông tin diện tích  ");

        Assert.Multiple(() =>
        {
            Assert.That(requests, Has.Count.EqualTo(1));
            Assert.That(requests[0].Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(requests[0].RequestUri!.PathAndQuery, Is.EqualTo($"/api/v1/admin/rooms/{roomId:D}/reject"));

            Assert.That(bodies[0], Is.Not.Null);
            using var doc = JsonDocument.Parse(bodies[0]!);
            Assert.That(doc.RootElement.GetProperty("reason").GetString(), Is.EqualTo("Ảnh mờ và thiếu thông tin diện tích"));

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(result.Decision, Is.Not.Null);
            Assert.That(result.Decision!.ModerationStatus, Is.EqualTo(RoomModerationStatus.Rejected));
            Assert.That(result.Decision.IsVerified, Is.False);
            Assert.That(result.Decision.RejectionReason, Is.EqualTo("Ảnh mờ và thiếu thông tin diện tích"));
        });
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("ngắn")]
    [TestCase("  1234  ")]
    public async Task RejectRoomAsync_WithTooShortOrEmptyReason_ReturnsValidationFailureWithoutHttpCall(string reason)
    {
        var mockApi = new Mock<IApiClient>(MockBehavior.Strict);
        var service = new AdminModerationService(mockApi.Object);

        var result = await service.RejectRoomAsync(Guid.NewGuid(), reason);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorKind, Is.EqualTo(AdminModerationErrorKind.Validation));
        });
        mockApi.VerifyNoOtherCalls();
    }

    [Test]
    public async Task RejectRoomAsync_WithReasonExceeding500Chars_ReturnsValidationFailureWithoutHttpCall()
    {
        var mockApi = new Mock<IApiClient>(MockBehavior.Strict);
        var service = new AdminModerationService(mockApi.Object);

        var result = await service.RejectRoomAsync(Guid.NewGuid(), new string('a', 501));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorKind, Is.EqualTo(AdminModerationErrorKind.Validation));
        });
        mockApi.VerifyNoOtherCalls();
    }

    [TestCase(HttpStatusCode.BadRequest, AdminModerationErrorKind.Validation, false)]
    [TestCase(HttpStatusCode.Unauthorized, AdminModerationErrorKind.Unauthorized, false)]
    [TestCase(HttpStatusCode.Forbidden, AdminModerationErrorKind.Forbidden, false)]
    [TestCase(HttpStatusCode.NotFound, AdminModerationErrorKind.NotFound, true)]
    [TestCase(HttpStatusCode.Conflict, AdminModerationErrorKind.Conflict, true)]
    [TestCase(HttpStatusCode.InternalServerError, AdminModerationErrorKind.Server, false)]
    public async Task ApproveAndReject_MapHttpStatusCodesCorrectly(
        HttpStatusCode statusCode,
        AdminModerationErrorKind expectedKind,
        bool expectedRequiresRefresh)
    {
        var (service, _, _) = CreateRealService((_, _) => new HttpResponseMessage(statusCode)
        {
            Content = new StringContent("""{"title":"Error"}""", Encoding.UTF8, "application/problem+json")
        });

        var roomId = Guid.NewGuid();
        var approveResult = await service.ApproveRoomAsync(roomId);
        var rejectResult = await service.RejectRoomAsync(roomId, "Địa chỉ không chính xác");

        Assert.Multiple(() =>
        {
            Assert.That(approveResult.IsSuccess, Is.False);
            Assert.That(approveResult.ErrorKind, Is.EqualTo(expectedKind));
            Assert.That(approveResult.RequiresQueueRefresh, Is.EqualTo(expectedRequiresRefresh));
            Assert.That(approveResult.ErrorMessage, Is.Not.Null.And.Not.Empty);

            Assert.That(rejectResult.IsSuccess, Is.False);
            Assert.That(rejectResult.ErrorKind, Is.EqualTo(expectedKind));
            Assert.That(rejectResult.RequiresQueueRefresh, Is.EqualTo(expectedRequiresRefresh));
            Assert.That(rejectResult.ErrorMessage, Is.Not.Null.And.Not.Empty);
        });
    }

    [TestCase(HttpStatusCode.BadRequest, AdminModerationErrorKind.Validation)]
    [TestCase(HttpStatusCode.Unauthorized, AdminModerationErrorKind.Unauthorized)]
    [TestCase(HttpStatusCode.Forbidden, AdminModerationErrorKind.Forbidden)]
    [TestCase(HttpStatusCode.InternalServerError, AdminModerationErrorKind.Server)]
    public async Task GetPendingRoomsAsync_MapsHttpStatusCodesCorrectly(
        HttpStatusCode statusCode,
        AdminModerationErrorKind expectedKind)
    {
        var (service, _, _) = CreateRealService((_, _) => new HttpResponseMessage(statusCode));

        var result = await service.GetPendingRoomsAsync("campus-ictu", 1, 20, "asc");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorKind, Is.EqualTo(expectedKind));
            Assert.That(result.ErrorMessage, Is.Not.Null.And.Not.Empty);
        });
    }

    [Test]
    public async Task GetPendingRoomsAsync_WhenNetworkFails_ReturnsNetworkError()
    {
        var mockApi = new Mock<IApiClient>();
        mockApi
            .Setup(c => c.GetAsync<RoomToRentRadar.Models.RoomListings.PagedResponse<PendingRoomModerationItem>>(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("Connection refused"));

        var service = new AdminModerationService(mockApi.Object);
        var result = await service.GetPendingRoomsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.ErrorKind, Is.EqualTo(AdminModerationErrorKind.Network));
            Assert.That(result.ErrorMessage, Does.Contain("kết nối"));
        });
    }
}
