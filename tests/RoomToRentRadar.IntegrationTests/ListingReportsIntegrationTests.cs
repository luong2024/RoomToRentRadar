using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.IntegrationTests;

public class ListingReportsIntegrationTests
{
    private AuthWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        Environment.SetEnvironmentVariable("CosmosDb__AccountEndpoint", "in-memory");
        Environment.SetEnvironmentVariable("CosmosDb__DatabaseName", "IntegrationTestDb");

        _factory = new AuthWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task ListingReports_EndToEnd_SubmitDuplicateRbacAndModerationReview()
    {
        var studentAuth = await RegisterAndLoginAsync("student.reporter@ictu.edu.vn", "STUDENT");
        var landlordAuth = await RegisterAndLoginAsync("landlord.owner@ictu.edu.vn", "LANDLORD");
        var adminToken = await CreateAdminAccessTokenAsync();

        var room = new Room
        {
            Id = "room-report-01",
            Title = "Phòng trọ nghi ngờ sai giá",
            Price = 1500000m,
            Area = 20,
            Address = "Đường Z115",
            LandlordId = landlordAuth.UserId,
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true
        };
        _factory.RoomRepository.Upsert(room);

        var submitPayload = new SubmitListingReportRequest(ReportReason.InaccurateInfo, "Giá thực tế là 2.5 triệu");

        // 1. Anonymous -> 401
        var anonResponse = await _client.PostAsJsonAsync($"/api/v1/rooms/{room.Id}/reports", submitPayload);
        Assert.That(anonResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        // 2. Owner landlord self-report -> 400
        var selfReportResponse = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{room.Id}/reports",
            landlordAuth.AccessToken,
            submitPayload);
        Assert.That(selfReportResponse.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // 3. Student submits report -> 201 Created
        var studentSubmit = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{room.Id}/reports",
            studentAuth.AccessToken,
            submitPayload);
        Assert.That(studentSubmit.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var submittedDto = await studentSubmit.Content.ReadFromJsonAsync<ListingReportSubmittedDto>();
        Assert.Multiple(() =>
        {
            Assert.That(submittedDto, Is.Not.Null);
            Assert.That(submittedDto!.Status, Is.EqualTo(ReportStatus.Pending));
            Assert.That(submittedDto.RoomId, Is.EqualTo(room.Id));
        });

        // 4. Duplicate active report from same student -> 409 Conflict
        var duplicateSubmit = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{room.Id}/reports",
            studentAuth.AccessToken,
            submitPayload);
        Assert.That(duplicateSubmit.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

        // 5. Student cannot access moderation queue -> 403 Forbidden
        var studentQueue = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/moderation/reports", studentAuth.AccessToken);
        Assert.That(studentQueue.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        // 6. Admin reads moderation queue -> 200 OK with room snapshot
        var adminQueue = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/moderation/reports?status=Pending", adminToken);
        Assert.That(adminQueue.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var queuePage = await adminQueue.Content.ReadFromJsonAsync<PagedResult<ModerationReportItemDto>>();
        Assert.That(queuePage, Is.Not.Null);
        Assert.That(queuePage!.Items, Has.Count.EqualTo(1));
        var queuedItem = queuePage.Items[0];
        Assert.That(queuedItem.RoomTitleSnapshot, Is.EqualTo(room.Title));

        // 7. Stale ETag review -> 409 Conflict
        var staleReview = await SendAuthorizedAsync(
            HttpMethod.Patch,
            $"/api/v1/moderation/reports/{queuedItem.ReportId}",
            adminToken,
            new ReviewListingReportRequest(room.Id, ReportStatus.Resolved, "Đã xử lý", "stale-etag"));
        Assert.That(staleReview.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));

        // 8. Admin transitions Pending -> InReview -> Resolved using returned ETag -> 200 OK
        var inReviewRes = await SendAuthorizedAsync(
            HttpMethod.Patch,
            $"/api/v1/moderation/reports/{queuedItem.ReportId}",
            adminToken,
            new ReviewListingReportRequest(room.Id, ReportStatus.InReview, "Đang kiểm tra", queuedItem.ETag));
        Assert.That(inReviewRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var inReviewDto = await inReviewRes.Content.ReadFromJsonAsync<ModerationReportItemDto>();
        Assert.Multiple(() =>
        {
            Assert.That(inReviewDto!.Status, Is.EqualTo(ReportStatus.InReview));
            Assert.That(inReviewDto.ETag, Is.Not.Null.And.Not.EqualTo(queuedItem.ETag));
        });

        var validReview = await SendAuthorizedAsync(
            HttpMethod.Patch,
            $"/api/v1/moderation/reports/{queuedItem.ReportId}",
            adminToken,
            new ReviewListingReportRequest(room.Id, ReportStatus.Resolved, "Đã yêu cầu chủ phòng sửa giá", inReviewDto!.ETag));
        Assert.That(validReview.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var reviewedDto = await validReview.Content.ReadFromJsonAsync<ModerationReportItemDto>();
        Assert.That(reviewedDto!.Status, Is.EqualTo(ReportStatus.Resolved));

        // 9. Wrong roomId (partition mismatch) -> 404 NotFound
        var wrongRoomRes = await SendAuthorizedAsync(
            HttpMethod.Patch,
            $"/api/v1/moderation/reports/{queuedItem.ReportId}",
            adminToken,
            new ReviewListingReportRequest("wrong-room-id", ReportStatus.Dismissed, "Wrong room"));
        Assert.That(wrongRoomRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        // 10. Invalid status filter -> 400 BadRequest
        var invalidStatusRes = await SendAuthorizedAsync(
            HttpMethod.Get,
            "/api/v1/moderation/reports?status=999",
            adminToken);
        Assert.That(invalidStatusRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // 11. Reporter can submit a new report after previous report is Resolved (and Status serializes as string for MAUI client)
        var resubmitRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{room.Id}/reports",
            studentAuth.AccessToken,
            new SubmitListingReportRequest(ReportReason.Other, "Giá vẫn chưa cập nhật"));
        Assert.That(resubmitRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var resubmitJson = await resubmitRes.Content.ReadAsStringAsync();
        Assert.That(resubmitJson, Does.Contain("\"status\":\"Pending\""));
    }

    [Test]
    public async Task ConcurrentDuplicateReportSubmissions_OnlyOneSucceeds_AndSecondReturns409()
    {
        var studentAuth = await RegisterAndLoginAsync($"concurrent.reporter.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var room = new Room
        {
            Id = $"room-concurrent-report-{Guid.NewGuid():N}",
            Title = "Phòng test gửi trùng đồng thời",
            Price = 1500000m,
            Area = 20,
            Address = "Thái Nguyên",
            LandlordId = Guid.NewGuid(),
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true
        };
        _factory.RoomRepository.Upsert(room);

        var payload = new SubmitListingReportRequest(ReportReason.InaccurateInfo, "Concurrent test");
        var tasks = new[]
        {
            SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/rooms/{room.Id}/reports", studentAuth.AccessToken, payload),
            SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/rooms/{room.Id}/reports", studentAuth.AccessToken, payload)
        };
        var responses = await Task.WhenAll(tasks);

        var statusCodes = responses.Select(r => r.StatusCode).OrderBy(c => (int)c).ToArray();
        Assert.That(statusCodes, Is.EqualTo(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }));
    }

    [Test]
    public async Task ModerationQueuePagination_ReturnsAccuratePagePageSizeAndTotalCount()
    {
        var adminToken = await CreateAdminAccessTokenAsync();
        for (var i = 0; i < 25; i++)
        {
            var student = await RegisterAndLoginAsync($"pager.student.{i}.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
            var room = new Room
            {
                Id = $"room-page-{i:D2}-{Guid.NewGuid():N}",
                Title = $"Phòng {i:D2}",
                Price = 1500000m,
                Area = 20,
                Address = "Thái Nguyên",
                LandlordId = Guid.NewGuid(),
                Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
                IsVerified = true
            };
            _factory.RoomRepository.Upsert(room);

            var submit = await SendAuthorizedAsync(
                HttpMethod.Post,
                $"/api/v1/rooms/{room.Id}/reports",
                student.AccessToken,
                new SubmitListingReportRequest(ReportReason.InaccurateInfo, $"Note {i}"));
            Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        }

        var page2Res = await SendAuthorizedAsync(
            HttpMethod.Get,
            "/api/v1/moderation/reports?status=Pending&page=2&pageSize=10",
            adminToken);
        Assert.That(page2Res.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var page2 = await page2Res.Content.ReadFromJsonAsync<PagedResult<ModerationReportItemDto>>();

        Assert.Multiple(() =>
        {
            Assert.That(page2, Is.Not.Null);
            Assert.That(page2!.Page, Is.EqualTo(2));
            Assert.That(page2.PageSize, Is.EqualTo(10));
            Assert.That(page2.TotalCount, Is.EqualTo(25));
            Assert.That(page2.Items, Has.Count.EqualTo(10));
        });
    }

    [Test]
    public async Task SubmitReportRateLimitExhausted_DoesNotBlockAuthenticationEndpoints()
    {
        using var isolatedFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:ListingReportPermitLimit", "2");
            builder.UseSetting("RateLimiting:ListingReportWindowSeconds", "60");
            builder.UseSetting("RateLimiting:AuthPermitLimit", "20");
            builder.UseSetting("RateLimiting:AuthWindowSeconds", "60");
        });
        using var client = isolatedFactory.CreateClient();

        var email = $"ratelimit.student.{Guid.NewGuid():N}@ictu.edu.vn";
        var reg = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterUserRequest(email, "StrongPassword123!", "STUDENT", TermsAccepted: true, TermsVersion: "2026-01", PrivacyAccepted: true, PrivacyVersion: "2026-01", AgeConfirmed: true, TermsDocumentHash: AuthWebApplicationFactory.TestTermsDocumentHash, PrivacyDocumentHash: AuthWebApplicationFactory.TestPrivacyDocumentHash));
        Assert.That(reg.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, "StrongPassword123!"));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var auth = (await login.Content.ReadFromJsonAsync<AuthSessionResponse>())!;

        for (var i = 0; i < 2; i++)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/rooms/missing-room-{i}/reports")
            {
                Content = JsonContent.Create(new SubmitListingReportRequest(ReportReason.InaccurateInfo))
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
            var res = await client.SendAsync(req);
            Assert.That(res.StatusCode, Is.Not.EqualTo(HttpStatusCode.TooManyRequests));
        }

        // 3rd report request hits ListingReports 429
        var limitedReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/rooms/missing-room-2/reports")
        {
            Content = JsonContent.Create(new SubmitListingReportRequest(ReportReason.InaccurateInfo))
        };
        limitedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        var limitedRes = await client.SendAsync(limitedReq);
        Assert.That(limitedRes.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));

        // Authentication endpoints must NOT be affected by ListingReports quota exhaustion
        var authAfterLimit = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, "StrongPassword123!"));
        Assert.That(authAfterLimit.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task GetModerationQueue_StatusAllReturnsAllFourStatuses_WhileOmittedStatusDefaultsToPending()
    {
        var adminToken = await CreateAdminAccessTokenAsync();
        var landlordAuth = await RegisterAndLoginAsync("landlord.allstatus@ictu.edu.vn", "LANDLORD");
        var now = DateTimeOffset.UtcNow;

        using (var scope = _factory.Services.CreateScope())
        {
            var reportRepo = scope.ServiceProvider.GetRequiredService<IListingReportRepository>();
            var reviewerId = Guid.NewGuid();

            var pending = ListingReport.Create("room-all-1", "Phòng Pending", landlordAuth.UserId, Guid.NewGuid(), ReportReason.InaccurateInfo, "Pending note", now.AddMinutes(-4));
            var inReview = ListingReport.Create("room-all-2", "Phòng InReview", landlordAuth.UserId, Guid.NewGuid(), ReportReason.SuspectedScam, "InReview note", now.AddMinutes(-3));
            inReview.ApplyReviewDecision(ReportStatus.InReview, reviewerId, null, now.AddMinutes(-2));

            var resolved = ListingReport.Create("room-all-3", "Phòng Resolved", landlordAuth.UserId, Guid.NewGuid(), ReportReason.AlreadyRented, "Resolved note", now.AddMinutes(-2));
            resolved.ApplyReviewDecision(ReportStatus.Resolved, reviewerId, "Đã xử lý xong", now.AddMinutes(-1));

            var dismissed = ListingReport.Create("room-all-4", "Phòng Dismissed", landlordAuth.UserId, Guid.NewGuid(), ReportReason.DuplicateListing, "Dismissed note", now.AddMinutes(-1));
            dismissed.ApplyReviewDecision(ReportStatus.Dismissed, reviewerId, "Không có vi phạm", now);

            await reportRepo.AddAsync(pending);
            await reportRepo.AddAsync(inReview);
            await reportRepo.AddAsync(resolved);
            await reportRepo.AddAsync(dismissed);
        }

        // 1. Omitted status -> preserves backward-compatible default (Pending only)
        var defaultResp = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/moderation/reports?page=1&pageSize=20", adminToken);
        Assert.That(defaultResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var defaultQueue = await defaultResp.Content.ReadFromJsonAsync<PagedResult<ModerationReportItemDto>>();
        Assert.Multiple(() =>
        {
            Assert.That(defaultQueue, Is.Not.Null);
            Assert.That(defaultQueue!.TotalCount, Is.EqualTo(1));
            Assert.That(defaultQueue.Items.Single().Status, Is.EqualTo(ReportStatus.Pending));
        });

        // 2. status=all -> returns all four statuses
        var allResp = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/moderation/reports?status=all&page=1&pageSize=20", adminToken);
        Assert.That(allResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var allQueue = await allResp.Content.ReadFromJsonAsync<PagedResult<ModerationReportItemDto>>();
        Assert.Multiple(() =>
        {
            Assert.That(allQueue, Is.Not.Null);
            Assert.That(allQueue!.TotalCount, Is.EqualTo(4));
            Assert.That(allQueue.Items.Select(i => i.Status), Is.EquivalentTo(new[]
            {
                ReportStatus.Pending,
                ReportStatus.InReview,
                ReportStatus.Resolved,
                ReportStatus.Dismissed
            }));
        });

        // 3. Invalid status -> 400 BadRequest
        var invalidResp = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/moderation/reports?status=invalid", adminToken);
        Assert.That(invalidResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    private async Task<AuthSessionResponse> RegisterAndLoginAsync(string email, string role)
    {
        var reg = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterUserRequest(email, "StrongPassword123!", role, TermsAccepted: true, TermsVersion: "2026-01", PrivacyAccepted: true, PrivacyVersion: "2026-01", AgeConfirmed: true, TermsDocumentHash: AuthWebApplicationFactory.TestTermsDocumentHash, PrivacyDocumentHash: AuthWebApplicationFactory.TestPrivacyDocumentHash));
        Assert.That(reg.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, "StrongPassword123!"));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        return (await login.Content.ReadFromJsonAsync<AuthSessionResponse>())!;
    }

    private async Task<string> CreateAdminAccessTokenAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var userRepository = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
        var adminUser = User.ProvisionAdminUser(
            EmailAddress.Create("admin.moderator@ictu.edu.vn"),
            "hashed-password",
            DateTimeOffset.UtcNow);
        await userRepository.AddAsync(adminUser);
        await unitOfWork.SaveChangesAsync();
        return tokenService.GenerateAccessToken(adminUser, DateTimeOffset.UtcNow).Token;
    }

    private Task<HttpResponseMessage> SendAuthorizedAsync(HttpMethod method, string url, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return _client.SendAsync(request);
    }
}
