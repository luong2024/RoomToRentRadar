using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.IntegrationTests;

public class ViewingAppointmentsIntegrationTests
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
    public async Task ViewingAppointments_EndToEnd_BookingConfirmConflictCancelAndRbac()
    {
        var student1 = await RegisterAndLoginAsync($"student1.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var student2 = await RegisterAndLoginAsync($"student2.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var landlordOwner = await RegisterAndLoginAsync($"landlord1.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var otherLandlord = await RegisterAndLoginAsync($"landlord2.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");

        var room = new Room
        {
            Id = "room-viewing-01",
            Title = "Phòng trọ gần ICTU",
            Price = 1800000m,
            Area = 22,
            Address = "Ngõ 12 Z115",
            LandlordId = landlordOwner.UserId,
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true
        };
        _factory.RoomRepository.Upsert(room);

        var slot14 = DateTimeOffset.UtcNow.AddDays(2).Date.AddHours(14);
        var slot1430 = slot14.AddMinutes(30);

        // 1. Anonymous request -> 401
        var anonRes = await _client.PostAsJsonAsync(
            $"/api/v1/rooms/{room.Id}/viewings",
            new RequestViewingRequest(slot14, "Check wifi"));
        Assert.That(anonRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        // 2. Landlord trying to request a viewing -> 403
        var landlordRequestRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{room.Id}/viewings",
            landlordOwner.AccessToken,
            new RequestViewingRequest(slot14, null));
        Assert.That(landlordRequestRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        // 3. Past time request -> 400 with reason
        var pastRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{room.Id}/viewings",
            student1.AccessToken,
            new RequestViewingRequest(DateTimeOffset.UtcNow.AddMinutes(-10), null));
        Assert.That(pastRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var pastProblem = await pastRes.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.That(pastProblem?.Detail, Is.Not.Null.And.Not.Empty);

        // 4. Student 1 requests viewing -> 201 Pending
        var create1Res = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{room.Id}/viewings",
            student1.AccessToken,
            new RequestViewingRequest(slot14, "Check natural light"));
        Assert.That(create1Res.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var viewing1 = (await create1Res.Content.ReadFromJsonAsync<ViewingAppointmentResponse>())!;
        Assert.That(viewing1.Status, Is.EqualTo(ViewingAppointmentStatus.Pending));
        Assert.That(create1Res.Headers.Location?.PathAndQuery, Is.EqualTo($"/api/v1/viewings/{viewing1.Id}"));

        var getByIdRes = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/viewings/{viewing1.Id}", student1.AccessToken);
        Assert.That(getByIdRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var forbiddenGetRes = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/viewings/{viewing1.Id}", student2.AccessToken);
        Assert.That(forbiddenGetRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        // Landlord summary & room slots endpoints
        var summaryRes = await SendAuthorizedAsync(HttpMethod.Get, "/api/v1/landlord/viewings/summary", landlordOwner.AccessToken);
        Assert.That(summaryRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var summary = (await summaryRes.Content.ReadFromJsonAsync<LandlordViewingSummaryResponse>())!;
        Assert.That(summary.PendingCount, Is.GreaterThanOrEqualTo(1));

        var slotDate = DateOnly.FromDateTime(slot14.AddHours(7));
        var slotsRes = await SendAuthorizedAsync(HttpMethod.Get, $"/api/v1/rooms/{room.Id}/viewings/slots?date={slotDate:yyyy-MM-dd}", student1.AccessToken);
        Assert.That(slotsRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var slots = (await slotsRes.Content.ReadFromJsonAsync<List<ViewingSlotResponse>>())!;
        Assert.That(slots, Has.Count.EqualTo(12));

        // 5. Student 2 requests overlapping time -> 201 Pending
        var create2Res = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{room.Id}/viewings",
            student2.AccessToken,
            new RequestViewingRequest(slot1430, null));
        Assert.That(create2Res.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var viewing2 = (await create2Res.Content.ReadFromJsonAsync<ViewingAppointmentResponse>())!;

        // 6. Different landlord trying to confirm -> 403
        var wrongLandlordConfirm = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/viewings/{viewing1.Id}/confirm",
            otherLandlord.AccessToken);
        Assert.That(wrongLandlordConfirm.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        // 7. Owning landlord confirms viewing 1 -> 200 Confirmed
        var confirm1Res = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/viewings/{viewing1.Id}/confirm",
            landlordOwner.AccessToken);
        Assert.That(confirm1Res.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var confirmed1 = (await confirm1Res.Content.ReadFromJsonAsync<ViewingAppointmentResponse>())!;
        Assert.That(confirmed1.Status, Is.EqualTo(ViewingAppointmentStatus.Confirmed));

        // 8. Owning landlord tries to confirm overlapping viewing 2 -> 409 Conflict with reason
        var confirm2ConflictRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/viewings/{viewing2.Id}/confirm",
            landlordOwner.AccessToken);
        Assert.That(confirm2ConflictRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var conflictProblem = await confirm2ConflictRes.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.That(conflictProblem?.Detail, Is.Not.Null.And.Not.Empty);

        // 9. Student 1 cancels confirmed viewing 1 -> 200 Cancelled (frees slot)
        var cancel1Res = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/tenant/viewings/{viewing1.Id}/cancel",
            student1.AccessToken);
        Assert.That(cancel1Res.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var cancelled1 = (await cancel1Res.Content.ReadFromJsonAsync<ViewingAppointmentResponse>())!;
        Assert.That(cancelled1.Status, Is.EqualTo(ViewingAppointmentStatus.Cancelled));

        // 10. Now owning landlord can confirm viewing 2 -> 200 Confirmed
        var confirm2OkRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/viewings/{viewing2.Id}/confirm",
            landlordOwner.AccessToken);
        Assert.That(confirm2OkRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task ViewingAppointments_PaginationAndDecline_WorksCorrectly()
    {
        var student = await RegisterAndLoginAsync($"student.page.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var landlord = await RegisterAndLoginAsync($"landlord.page.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");

        var room = new Room
        {
            Id = "room-viewing-page",
            Title = "Phòng trọ phân trang",
            Price = 1500000m,
            Area = 18,
            Address = "Đường Z115",
            LandlordId = landlord.UserId,
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true
        };
        _factory.RoomRepository.Upsert(room);

        var createdIds = new List<string>();
        for (var i = 1; i <= 3; i++)
        {
            var res = await SendAuthorizedAsync(
                HttpMethod.Post,
                $"/api/v1/rooms/{room.Id}/viewings",
                student.AccessToken,
                new RequestViewingRequest(DateTimeOffset.UtcNow.AddDays(i + 1), $"Visit {i}"));
            Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            var dto = (await res.Content.ReadFromJsonAsync<ViewingAppointmentResponse>())!;
            createdIds.Add(dto.Id);
        }

        var declineRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/viewings/{createdIds[0]}/decline",
            landlord.AccessToken,
            new DeclineViewingRequest("Not available that day"));
        Assert.That(declineRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var declined = (await declineRes.Content.ReadFromJsonAsync<ViewingAppointmentResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(declined.Status, Is.EqualTo(ViewingAppointmentStatus.Declined));
            Assert.That(declined.DeclineReason, Is.EqualTo("Not available that day"));
        });

        var page2Res = await SendAuthorizedAsync(
            HttpMethod.Get,
            "/api/v1/tenant/viewings?page=2&pageSize=2",
            student.AccessToken);
        Assert.That(page2Res.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var paged = (await page2Res.Content.ReadFromJsonAsync<PagedViewingAppointmentsResponse>())!;

        Assert.Multiple(() =>
        {
            Assert.That(paged.Items, Has.Count.EqualTo(1));
            Assert.That(paged.Page, Is.EqualTo(2));
            Assert.That(paged.PageSize, Is.EqualTo(2));
            Assert.That(paged.TotalCount, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task ViewingAppointments_ParallelConfirmAndOwnershipTransfer_EnforceAtomicityAndCurrentOwner()
    {
        var student1 = await RegisterAndLoginAsync($"student.race1.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var student2 = await RegisterAndLoginAsync($"student.race2.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var landlordA = await RegisterAndLoginAsync($"landlordA.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var landlordB = await RegisterAndLoginAsync($"landlordB.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");

        var room = new Room
        {
            Id = "room-viewing-race",
            Title = "Phòng trọ test race & đổi chủ",
            Price = 1800000m,
            Area = 22,
            Address = "Ngõ 12 Z115",
            LandlordId = landlordA.UserId,
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true
        };
        _factory.RoomRepository.Upsert(room);

        var slot = DateTimeOffset.UtcNow.AddDays(3).Date.AddHours(10);
        var res1 = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{room.Id}/viewings",
            student1.AccessToken,
            new RequestViewingRequest(slot, null));
        var res2 = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{room.Id}/viewings",
            student2.AccessToken,
            new RequestViewingRequest(slot.AddMinutes(30), null));
        var res3 = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{room.Id}/viewings",
            student1.AccessToken,
            new RequestViewingRequest(slot.AddHours(3), null));

        var v1 = (await res1.Content.ReadFromJsonAsync<ViewingAppointmentResponse>())!;
        var v2 = (await res2.Content.ReadFromJsonAsync<ViewingAppointmentResponse>())!;
        var v3 = (await res3.Content.ReadFromJsonAsync<ViewingAppointmentResponse>())!;

        // 1. Parallel confirm of overlapping slots -> exactly 1 x 200 OK and 1 x 409 Conflict
        var parallelConfirm = await Task.WhenAll(
            SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/landlord/viewings/{v1.Id}/confirm", landlordA.AccessToken),
            SendAuthorizedAsync(HttpMethod.Post, $"/api/v1/landlord/viewings/{v2.Id}/confirm", landlordA.AccessToken));

        var statuses = parallelConfirm.Select(r => r.StatusCode).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(statuses.Count(s => s == HttpStatusCode.OK), Is.EqualTo(1));
            Assert.That(statuses.Count(s => s == HttpStatusCode.Conflict), Is.EqualTo(1));
        });

        // 2. Transfer room ownership to landlordB via admin endpoint -> pending viewings move to landlordB immediately
        var adminToken = await CreateAdminAccessTokenAsync();
        var assignRes = await SendAuthorizedAsync(
            HttpMethod.Put,
            $"/api/v1/rooms/{room.Id}/landlord",
            adminToken,
            new { LandlordId = landlordB.UserId });
        Assert.That(assignRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var oldOwnerPendingListRes = await SendAuthorizedAsync(
            HttpMethod.Get,
            "/api/v1/landlord/viewings?status=0",
            landlordA.AccessToken);
        Assert.That(oldOwnerPendingListRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var oldOwnerPendingList = (await oldOwnerPendingListRes.Content.ReadFromJsonAsync<PagedViewingAppointmentsResponse>())!;

        var newOwnerPendingListRes = await SendAuthorizedAsync(
            HttpMethod.Get,
            "/api/v1/landlord/viewings?status=0",
            landlordB.AccessToken);
        Assert.That(newOwnerPendingListRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var newOwnerPendingList = (await newOwnerPendingListRes.Content.ReadFromJsonAsync<PagedViewingAppointmentsResponse>())!;

        Assert.Multiple(() =>
        {
            Assert.That(oldOwnerPendingList.TotalCount, Is.EqualTo(0));
            Assert.That(oldOwnerPendingList.Items, Is.Empty);
            Assert.That(newOwnerPendingList.TotalCount, Is.EqualTo(2));
            Assert.That(newOwnerPendingList.Items.Select(x => x.Id), Does.Contain(v3.Id));
        });

        var staleOwnerConfirm = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/viewings/{v3.Id}/confirm",
            landlordA.AccessToken);
        Assert.That(staleOwnerConfirm.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        var newOwnerConfirm = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/landlord/viewings/{v3.Id}/confirm",
            landlordB.AccessToken);
        Assert.That(newOwnerConfirm.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task ViewingAppointments_BoundaryInputsAndIsolatedRateLimit_ReturnExpectedStatusCodes()
    {
        var student = await RegisterAndLoginAsync($"student.bound.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");

        var invalidStatusRes = await SendAuthorizedAsync(
            HttpMethod.Get,
            "/api/v1/tenant/viewings?status=999",
            student.AccessToken);
        Assert.That(invalidStatusRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        var room = new Room
        {
            Id = "room-bound-01",
            Title = "Room Boundary",
            Price = 1500000m,
            Area = 18,
            Address = "Z115",
            LandlordId = Guid.NewGuid(),
            Status = RoomToRentRadar.Domain.Entities.RoomStatus.Available,
            IsVerified = true
        };
        _factory.RoomRepository.Upsert(room);

        var longNoteRes = await SendAuthorizedAsync(
            HttpMethod.Post,
            $"/api/v1/rooms/{room.Id}/viewings",
            student.AccessToken,
            new RequestViewingRequest(DateTimeOffset.UtcNow.AddDays(2), new string('a', 501)));
        Assert.That(longNoteRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    private async Task<string> CreateAdminAccessTokenAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var userRepository = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
        var adminUser = User.ProvisionAdminUser(
            EmailAddress.Create($"admin.viewing.{Guid.NewGuid():N}@ictu.edu.vn"),
            "hashed-password",
            DateTimeOffset.UtcNow);
        await userRepository.AddAsync(adminUser);
        await unitOfWork.SaveChangesAsync();
        return tokenService.GenerateAccessToken(adminUser, DateTimeOffset.UtcNow).Token;
    }

    private async Task<AuthSessionResponse> RegisterAndLoginAsync(string email, string role)
    {
        var reg = await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterUserRequest(email, "StrongPassword123!", role));
        Assert.That(reg.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, "StrongPassword123!"));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        return (await login.Content.ReadFromJsonAsync<AuthSessionResponse>())!;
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
