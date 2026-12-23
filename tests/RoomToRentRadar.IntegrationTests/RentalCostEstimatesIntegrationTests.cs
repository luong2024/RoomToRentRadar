using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.IntegrationTests;

[TestFixture]
public class RentalCostEstimatesIntegrationTests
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
    public async Task AllEndpoints_WithoutAuthToken_ShouldReturn401Unauthorized()
    {
        var id = Guid.NewGuid();
        var calcRes = await _client.PostAsJsonAsync("/api/v1/rental-cost-estimates/calculate", new RentalCostCalculationRequest(MonthlyRent: 2_000_000m));
        var createRes = await _client.PostAsJsonAsync("/api/v1/rental-cost-estimates", new CreateRentalCostEstimateRequest(MonthlyRent: 2_000_000m));
        var listRes = await _client.GetAsync("/api/v1/rental-cost-estimates");
        var getRes = await _client.GetAsync($"/api/v1/rental-cost-estimates/{id}");
        var delRes = await _client.DeleteAsync($"/api/v1/rental-cost-estimates/{id}");

        Assert.Multiple(() =>
        {
            Assert.That(calcRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(createRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(listRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(getRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(delRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    [Test]
    public async Task AllEndpoints_WithLandlordRole_ShouldReturn403Forbidden()
    {
        var landlord = await RegisterAndLoginAsync($"landlord.calc.{Guid.NewGuid():N}@ictu.edu.vn", "LANDLORD");
        var id = Guid.NewGuid();

        using var calcReq = CreateAuthorizedJsonRequest(HttpMethod.Post, "/api/v1/rental-cost-estimates/calculate", landlord.AccessToken, new { monthlyRent = 2_000_000m });
        using var createReq = CreateAuthorizedJsonRequest(HttpMethod.Post, "/api/v1/rental-cost-estimates", landlord.AccessToken, new { monthlyRent = 2_000_000m });
        using var listReq = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/rental-cost-estimates", landlord.AccessToken);
        using var getReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/rental-cost-estimates/{id}", landlord.AccessToken);
        using var delReq = CreateAuthorizedRequest(HttpMethod.Delete, $"/api/v1/rental-cost-estimates/{id}", landlord.AccessToken);

        var calcRes = await _client.SendAsync(calcReq);
        var createRes = await _client.SendAsync(createReq);
        var listRes = await _client.SendAsync(listReq);
        var getRes = await _client.SendAsync(getReq);
        var delRes = await _client.SendAsync(delReq);

        Assert.Multiple(() =>
        {
            Assert.That(calcRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(createRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(listRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(getRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(delRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task Calculate_WithOmittedAndProvidedCosts_ReturnsBreakdownWithoutSaving()
    {
        var student = await RegisterAndLoginAsync($"student.calc.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");

        using var calcReq = CreateAuthorizedJsonRequest(
            HttpMethod.Post,
            "/api/v1/rental-cost-estimates/calculate",
            student.AccessToken,
            new
            {
                monthlyRent = 2_500_000m,
                electricityCost = 300_000m,
                internetCost = 100_000m,
                securityDeposit = 5_000_000m,
                movingFee = 200_000m
            });

        var calcRes = await _client.SendAsync(calcReq);
        Assert.That(calcRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var calculated = await calcRes.Content.ReadFromJsonAsync<RentalCostCalculationDto>();
        Assert.Multiple(() =>
        {
            Assert.That(calculated, Is.Not.Null);
            Assert.That(calculated!.MonthlyRent, Is.EqualTo(2_500_000m));
            Assert.That(calculated.ElectricityCost, Is.EqualTo(300_000m));
            Assert.That(calculated.WaterCost, Is.EqualTo(0m));
            Assert.That(calculated.InternetCost, Is.EqualTo(100_000m));
            Assert.That(calculated.ServiceFee, Is.EqualTo(0m));
            Assert.That(calculated.OtherMonthlyFee, Is.EqualTo(0m));
            Assert.That(calculated.SecurityDeposit, Is.EqualTo(5_000_000m));
            Assert.That(calculated.MovingFee, Is.EqualTo(200_000m));
            Assert.That(calculated.OtherUpfrontFee, Is.EqualTo(0m));
            Assert.That(calculated.TotalMonthlyCost, Is.EqualTo(2_900_000m));
            Assert.That(calculated.TotalUpfrontCost, Is.EqualTo(5_200_000m));
        });

        using var listReq = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/rental-cost-estimates", student.AccessToken);
        var listRes = await _client.SendAsync(listReq);
        var list = await listRes.Content.ReadFromJsonAsync<RentalCostEstimateListResultDto>();
        Assert.That(list!.TotalCount, Is.EqualTo(0));
    }

    [Test]
    public async Task ValidationFailures_Return400BadRequestWithFieldSpecificErrors()
    {
        var student = await RegisterAndLoginAsync($"student.val.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");

        // 1. Missing monthlyRent
        using var missingRentReq = CreateAuthorizedRawJsonRequest(
            HttpMethod.Post,
            "/api/v1/rental-cost-estimates/calculate",
            student.AccessToken,
            """{"electricityCost": 100000}""");
        var missingRentRes = await _client.SendAsync(missingRentReq);
        using var missingRentJson = await ReadJsonAsync(missingRentRes);

        // 2. Zero monthlyRent & negative securityDeposit
        using var negReq = CreateAuthorizedJsonRequest(
            HttpMethod.Post,
            "/api/v1/rental-cost-estimates",
            student.AccessToken,
            new { monthlyRent = 0m, securityDeposit = -500m });
        var negRes = await _client.SendAsync(negReq);
        using var negJson = await ReadJsonAsync(negRes);

        // 3. Non-numeric JSON string for numeric field
        using var nonNumericReq = CreateAuthorizedRawJsonRequest(
            HttpMethod.Post,
            "/api/v1/rental-cost-estimates/calculate",
            student.AccessToken,
            """{"monthlyRent": "not-a-number"}""");
        var nonNumericRes = await _client.SendAsync(nonNumericReq);
        using var nonNumericJson = await ReadJsonAsync(nonNumericRes);

        // 4. Malformed JSON
        using var malformedReq = CreateAuthorizedRawJsonRequest(
            HttpMethod.Post,
            "/api/v1/rental-cost-estimates/calculate",
            student.AccessToken,
            """{"monthlyRent": 2000000,""");
        var malformedRes = await _client.SendAsync(malformedReq);

        Assert.Multiple(() =>
        {
            Assert.That(missingRentRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(missingRentJson.RootElement.GetProperty("errors").TryGetProperty("monthlyRent", out _), Is.True);

            Assert.That(negRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(negJson.RootElement.GetProperty("errors").TryGetProperty("monthlyRent", out _), Is.True);
            Assert.That(negJson.RootElement.GetProperty("errors").TryGetProperty("securityDeposit", out _), Is.True);

            Assert.That(nonNumericRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(nonNumericJson.RootElement.GetProperty("errors").TryGetProperty("monthlyRent", out _), Is.True);

            Assert.That(malformedRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        });
    }

    [Test]
    public async Task CrudLifecycleAndTenantIsolation_WorksEndToEndAndIgnoresSpoofedTenantId()
    {
        var tenantA = await RegisterAndLoginAsync($"student.a.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var tenantB = await RegisterAndLoginAsync($"student.b.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var spoofedTenantId = Guid.NewGuid();

        // 1. Create first estimate for Tenant A (even with spoofed tenantId in payload)
        using var createReq1 = CreateAuthorizedJsonRequest(
            HttpMethod.Post,
            "/api/v1/rental-cost-estimates",
            tenantA.AccessToken,
            new
            {
                tenantId = spoofedTenantId,
                title = "Phòng trọ Z115",
                roomId = "room-z115-01",
                monthlyRent = 2_000_000m,
                electricityCost = 200_000m,
                waterCost = 100_000m,
                securityDeposit = 2_000_000m,
                movingFee = 150_000m
            });
        var createRes1 = await _client.SendAsync(createReq1);
        Assert.That(createRes1.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created1 = (await createRes1.Content.ReadFromJsonAsync<RentalCostEstimateDto>())!;

        await Task.Delay(25);

        // 2. Create second estimate for Tenant A
        using var createReq2 = CreateAuthorizedJsonRequest(
            HttpMethod.Post,
            "/api/v1/rental-cost-estimates",
            tenantA.AccessToken,
            new
            {
                title = "Phòng trọ Quyết Thắng",
                monthlyRent = 2_400_000m,
                serviceFee = 100_000m,
                securityDeposit = 4_800_000m
            });
        var createRes2 = await _client.SendAsync(createReq2);
        Assert.That(createRes2.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var created2 = (await createRes2.Content.ReadFromJsonAsync<RentalCostEstimateDto>())!;

        Assert.Multiple(() =>
        {
            Assert.That(created1.TenantId, Is.EqualTo(tenantA.UserId));
            Assert.That(created1.TenantId, Is.Not.EqualTo(spoofedTenantId));
            Assert.That(created1.Title, Is.EqualTo("Phòng trọ Z115"));
            Assert.That(created1.RoomId, Is.EqualTo("room-z115-01"));
            Assert.That(created1.TotalMonthlyCost, Is.EqualTo(2_300_000m));
            Assert.That(created1.TotalUpfrontCost, Is.EqualTo(2_150_000m));
            Assert.That(created1.InternetCost, Is.EqualTo(0m));
            Assert.That(created1.CreatedAt, Is.Not.EqualTo(default(DateTimeOffset)));
            Assert.That(created1.UpdatedAt, Is.Not.EqualTo(default(DateTimeOffset)));
        });

        // 3. List for Tenant A -> ordered by createdAt descending
        using var listAReq = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/rental-cost-estimates", tenantA.AccessToken);
        var listARes = await _client.SendAsync(listAReq);
        Assert.That(listARes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var listA = (await listARes.Content.ReadFromJsonAsync<RentalCostEstimateListResultDto>())!;

        Assert.Multiple(() =>
        {
            Assert.That(listA.TotalCount, Is.EqualTo(2));
            Assert.That(listA.Items.Select(x => x.Id), Is.EqualTo(new[] { created2.Id, created1.Id }));
        });

        // 4. Get by ID for Tenant A
        using var getAReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/rental-cost-estimates/{created1.Id}", tenantA.AccessToken);
        var getARes = await _client.SendAsync(getAReq);
        Assert.That(getARes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var fetchedA = (await getARes.Content.ReadFromJsonAsync<RentalCostEstimateDto>())!;
        Assert.That(fetchedA.Id, Is.EqualTo(created1.Id));

        // 5. Tenant B cannot list, view, or delete Tenant A's estimate
        using var listBReq = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/rental-cost-estimates", tenantB.AccessToken);
        using var getBReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/rental-cost-estimates/{created1.Id}", tenantB.AccessToken);
        using var delBReq = CreateAuthorizedRequest(HttpMethod.Delete, $"/api/v1/rental-cost-estimates/{created1.Id}", tenantB.AccessToken);

        var listBRes = await _client.SendAsync(listBReq);
        var listB = (await listBRes.Content.ReadFromJsonAsync<RentalCostEstimateListResultDto>())!;
        var getBRes = await _client.SendAsync(getBReq);
        var delBRes = await _client.SendAsync(delBReq);

        Assert.Multiple(() =>
        {
            Assert.That(listB.TotalCount, Is.EqualTo(0));
            Assert.That(getBRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(delBRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });

        // 6. Owner deletes estimate -> 204, then GET returns 404
        using var delAReq = CreateAuthorizedRequest(HttpMethod.Delete, $"/api/v1/rental-cost-estimates/{created1.Id}", tenantA.AccessToken);
        var delARes = await _client.SendAsync(delAReq);
        Assert.That(delARes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        using var getAfterDelReq = CreateAuthorizedRequest(HttpMethod.Get, $"/api/v1/rental-cost-estimates/{created1.Id}", tenantA.AccessToken);
        var getAfterDelRes = await _client.SendAsync(getAfterDelReq);
        Assert.That(getAfterDelRes.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Pagination_WithPageSizeAndContinuationToken_TraversesAllSavedEstimates()
    {
        var student = await RegisterAndLoginAsync($"student.page.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");
        var createdIds = new List<Guid>();

        for (var i = 0; i < 5; i++)
        {
            using var createReq = CreateAuthorizedJsonRequest(
                HttpMethod.Post,
                "/api/v1/rental-cost-estimates",
                student.AccessToken,
                new { title = $"Estimate {i}", monthlyRent = 1_500_000m + i * 100_000m });
            var res = await _client.SendAsync(createReq);
            Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            var dto = (await res.Content.ReadFromJsonAsync<RentalCostEstimateDto>())!;
            createdIds.Add(dto.Id);
            await Task.Delay(15);
        }

        using var p1Req = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/rental-cost-estimates?pageSize=2", student.AccessToken);
        var p1Res = await _client.SendAsync(p1Req);
        Assert.That(p1Res.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var p1 = (await p1Res.Content.ReadFromJsonAsync<RentalCostEstimateListResultDto>())!;

        using var p2Req = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"/api/v1/rental-cost-estimates?pageSize=2&continuationToken={Uri.EscapeDataString(p1.ContinuationToken!)}",
            student.AccessToken);
        var p2Res = await _client.SendAsync(p2Req);
        var p2 = (await p2Res.Content.ReadFromJsonAsync<RentalCostEstimateListResultDto>())!;

        using var p3Req = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"/api/v1/rental-cost-estimates?pageSize=2&continuationToken={Uri.EscapeDataString(p2.ContinuationToken!)}",
            student.AccessToken);
        var p3Res = await _client.SendAsync(p3Req);
        var p3 = (await p3Res.Content.ReadFromJsonAsync<RentalCostEstimateListResultDto>())!;

        // Invalid pageSize & invalid continuationToken -> 400 Bad Request
        using var badSizeReq = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/rental-cost-estimates?pageSize=100", student.AccessToken);
        var badSizeRes = await _client.SendAsync(badSizeReq);

        using var badTokenReq = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/rental-cost-estimates?continuationToken=not-valid-token", student.AccessToken);
        var badTokenRes = await _client.SendAsync(badTokenReq);

        var expectedOrder = createdIds.AsEnumerable().Reverse().ToList();
        var actualOrder = p1.Items.Concat(p2.Items).Concat(p3.Items).Select(x => x.Id).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(p1.Items, Has.Count.EqualTo(2));
            Assert.That(p1.TotalCount, Is.EqualTo(5));
            Assert.That(p1.HasMore, Is.True);
            Assert.That(p1.ContinuationToken, Is.Not.Null.And.Not.Empty);

            Assert.That(p2.Items, Has.Count.EqualTo(2));
            Assert.That(p2.TotalCount, Is.EqualTo(5));
            Assert.That(p2.HasMore, Is.True);
            Assert.That(p2.ContinuationToken, Is.Not.Null.And.Not.Empty);

            Assert.That(p3.Items, Has.Count.EqualTo(1));
            Assert.That(p3.TotalCount, Is.EqualTo(5));
            Assert.That(p3.HasMore, Is.False);
            Assert.That(p3.ContinuationToken, Is.Null);

            Assert.That(actualOrder, Is.EqualTo(expectedOrder));
            Assert.That(badSizeRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(badTokenRes.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        });
    }

    [Test]
    public async Task Pagination_With45EstimatesAndPageSize20_ReturnsTotalCount45OnEveryPage()
    {
        using var highLimitFactory = CreateHighRateLimitFactory();
        using var client = highLimitFactory.CreateClient();
        var student = await RegisterAndLoginAsync(client, $"student.page45.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");

        for (var i = 0; i < 45; i++)
        {
            using var createReq = CreateAuthorizedJsonRequest(
                HttpMethod.Post,
                "/api/v1/rental-cost-estimates",
                student.AccessToken,
                new { title = $"Estimate {i}", monthlyRent = 1_500_000m + i * 1_000m });
            var res = await client.SendAsync(createReq);
            Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        }

        using var p1Req = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/rental-cost-estimates?pageSize=20", student.AccessToken);
        var p1Res = await client.SendAsync(p1Req);
        Assert.That(p1Res.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var p1 = (await p1Res.Content.ReadFromJsonAsync<RentalCostEstimateListResultDto>())!;

        using var p2Req = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"/api/v1/rental-cost-estimates?pageSize=20&continuationToken={Uri.EscapeDataString(p1.ContinuationToken!)}",
            student.AccessToken);
        var p2Res = await client.SendAsync(p2Req);
        Assert.That(p2Res.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var p2 = (await p2Res.Content.ReadFromJsonAsync<RentalCostEstimateListResultDto>())!;

        using var p3Req = CreateAuthorizedRequest(
            HttpMethod.Get,
            $"/api/v1/rental-cost-estimates?pageSize=20&continuationToken={Uri.EscapeDataString(p2.ContinuationToken!)}",
            student.AccessToken);
        var p3Res = await client.SendAsync(p3Req);
        Assert.That(p3Res.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var p3 = (await p3Res.Content.ReadFromJsonAsync<RentalCostEstimateListResultDto>())!;

        Assert.Multiple(() =>
        {
            Assert.That(p1.Items, Has.Count.EqualTo(20));
            Assert.That(p1.TotalCount, Is.EqualTo(45));
            Assert.That(p1.HasMore, Is.True);

            Assert.That(p2.Items, Has.Count.EqualTo(20));
            Assert.That(p2.TotalCount, Is.EqualTo(45));
            Assert.That(p2.HasMore, Is.True);

            Assert.That(p3.Items, Has.Count.EqualTo(5));
            Assert.That(p3.TotalCount, Is.EqualTo(45));
            Assert.That(p3.HasMore, Is.False);
            Assert.That(p3.ContinuationToken, Is.Null);
        });
    }

    [Test]
    public async Task Quota_ConcurrentRequestsAt49Estimates_ReturnsOne201AndOne409AndDeleteFreesSlot()
    {
        using var highLimitFactory = CreateHighRateLimitFactory();
        using var client = highLimitFactory.CreateClient();
        var student = await RegisterAndLoginAsync(client, $"student.concurrent.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");

        Guid? firstCreatedId = null;
        for (var i = 0; i < RentalCostEstimate.MaxEstimatesPerTenant - 1; i++)
        {
            using var createReq = CreateAuthorizedJsonRequest(
                HttpMethod.Post,
                "/api/v1/rental-cost-estimates",
                student.AccessToken,
                new { title = $"Seed {i}", monthlyRent = 1_500_000m + i * 1_000m });
            var res = await client.SendAsync(createReq);
            Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            if (firstCreatedId is null)
            {
                var dto = (await res.Content.ReadFromJsonAsync<RentalCostEstimateDto>())!;
                firstCreatedId = dto.Id;
            }
        }

        using var concurrentReqA = CreateAuthorizedJsonRequest(
            HttpMethod.Post,
            "/api/v1/rental-cost-estimates",
            student.AccessToken,
            new { title = "Concurrent A", monthlyRent = 2_000_000m });
        using var concurrentReqB = CreateAuthorizedJsonRequest(
            HttpMethod.Post,
            "/api/v1/rental-cost-estimates",
            student.AccessToken,
            new { title = "Concurrent B", monthlyRent = 2_100_000m });

        var responses = await Task.WhenAll(
            client.SendAsync(concurrentReqA),
            client.SendAsync(concurrentReqB));

        var statusCodes = responses.Select(r => r.StatusCode).ToArray();

        using var listAfterConcurrentReq = CreateAuthorizedRequest(
            HttpMethod.Get,
            "/api/v1/rental-cost-estimates?pageSize=50",
            student.AccessToken);
        var listAfterConcurrentRes = await client.SendAsync(listAfterConcurrentReq);
        var listAfterConcurrent = (await listAfterConcurrentRes.Content.ReadFromJsonAsync<RentalCostEstimateListResultDto>())!;

        Assert.Multiple(() =>
        {
            Assert.That(statusCodes.Count(s => s == HttpStatusCode.Created), Is.EqualTo(1));
            Assert.That(statusCodes.Count(s => s == HttpStatusCode.Conflict), Is.EqualTo(1));
            Assert.That(listAfterConcurrent.TotalCount, Is.EqualTo(RentalCostEstimate.MaxEstimatesPerTenant));
            Assert.That(listAfterConcurrent.Items, Has.Count.EqualTo(RentalCostEstimate.MaxEstimatesPerTenant));
        });

        using var deleteReq = CreateAuthorizedRequest(
            HttpMethod.Delete,
            $"/api/v1/rental-cost-estimates/{firstCreatedId!.Value}",
            student.AccessToken);
        var deleteRes = await client.SendAsync(deleteReq);
        Assert.That(deleteRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        using var create50thAgainReq = CreateAuthorizedJsonRequest(
            HttpMethod.Post,
            "/api/v1/rental-cost-estimates",
            student.AccessToken,
            new { title = "Replacement 50th", monthlyRent = 2_200_000m });
        var create50thAgainRes = await client.SendAsync(create50thAgainReq);

        using var listFinalReq = CreateAuthorizedRequest(
            HttpMethod.Get,
            "/api/v1/rental-cost-estimates?pageSize=50",
            student.AccessToken);
        var listFinalRes = await client.SendAsync(listFinalReq);
        var listFinal = (await listFinalRes.Content.ReadFromJsonAsync<RentalCostEstimateListResultDto>())!;

        Assert.Multiple(() =>
        {
            Assert.That(create50thAgainRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(listFinal.TotalCount, Is.EqualTo(RentalCostEstimate.MaxEstimatesPerTenant));
            Assert.That(listFinal.Items, Has.Count.EqualTo(RentalCostEstimate.MaxEstimatesPerTenant));
        });
    }

    [Test]
    public async Task Validation_ExcessiveCapOrFractionalVnd_Returns400WithFieldErrors()
    {
        var student = await RegisterAndLoginAsync($"student.vnd.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");

        using var req = CreateAuthorizedJsonRequest(
            HttpMethod.Post,
            "/api/v1/rental-cost-estimates/calculate",
            student.AccessToken,
            new
            {
                monthlyRent = RentalCostBreakdown.MaxCostAmountVnd + 1m,
                electricityCost = 123_456.78m
            });

        var res = await _client.SendAsync(req);
        using var json = await ReadJsonAsync(res);

        Assert.Multiple(() =>
        {
            Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(json.RootElement.GetProperty("errors").TryGetProperty("monthlyRent", out _), Is.True);
            Assert.That(json.RootElement.GetProperty("errors").TryGetProperty("electricityCost", out _), Is.True);
        });
    }

    [Test]
    public async Task Quota_ExceedingMaxEstimatesPerTenant_Returns409Conflict()
    {
        var student = await RegisterAndLoginAsync($"student.quota.{Guid.NewGuid():N}@ictu.edu.vn", "STUDENT");

        for (var i = 0; i < RentalCostEstimate.MaxEstimatesPerTenant; i++)
        {
            using var createReq = CreateAuthorizedJsonRequest(
                HttpMethod.Post,
                "/api/v1/rental-cost-estimates",
                student.AccessToken,
                new { title = $"Quota {i}", monthlyRent = 1_500_000m });
            var res = await _client.SendAsync(createReq);
            Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        }

        using var overflowReq = CreateAuthorizedJsonRequest(
            HttpMethod.Post,
            "/api/v1/rental-cost-estimates",
            student.AccessToken,
            new { title = "Overflow", monthlyRent = 1_500_000m });
        var overflowRes = await _client.SendAsync(overflowReq);
        Assert.That(overflowRes.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }

    [Test]
    public async Task RateLimiting_ExceedingPermitLimit_Returns429TooManyRequests()
    {
        using var limitedFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RateLimiting:RentalCostEstimatePermitLimit"] = "2",
                    ["RateLimiting:RentalCostEstimateWindowSeconds"] = "60"
                });
            });
        });
        using var limitedClient = limitedFactory.CreateClient();

        var email = $"student.rl.{Guid.NewGuid():N}@ictu.edu.vn";
        await limitedClient.PostAsJsonAsync("/api/v1/auth/register", new RegisterUserRequest(email, "SecurePass123", "STUDENT"));
        var loginRes = await limitedClient.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, "SecurePass123"));
        var session = (await loginRes.Content.ReadFromJsonAsync<AuthSessionResponse>())!;

        using var req1 = CreateAuthorizedJsonRequest(HttpMethod.Post, "/api/v1/rental-cost-estimates/calculate", session.AccessToken, new { monthlyRent = 2_000_000m });
        using var req2 = CreateAuthorizedJsonRequest(HttpMethod.Post, "/api/v1/rental-cost-estimates/calculate", session.AccessToken, new { monthlyRent = 2_000_000m });
        using var req3 = CreateAuthorizedJsonRequest(HttpMethod.Post, "/api/v1/rental-cost-estimates/calculate", session.AccessToken, new { monthlyRent = 2_000_000m });

        var res1 = await limitedClient.SendAsync(req1);
        var res2 = await limitedClient.SendAsync(req2);
        var res3 = await limitedClient.SendAsync(req3);

        Assert.Multiple(() =>
        {
            Assert.That(res1.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(res2.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(res3.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        });
    }

    private Task<(Guid UserId, string AccessToken)> RegisterAndLoginAsync(string email, string role) =>
        RegisterAndLoginAsync(_client, email, role);

    private static async Task<(Guid UserId, string AccessToken)> RegisterAndLoginAsync(
        HttpClient client,
        string email,
        string role)
    {
        var registerRes = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterUserRequest(email, "SecurePass123", role));
        Assert.That(registerRes.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var loginRes = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginWithEmailRequest(email, "SecurePass123"));
        Assert.That(loginRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var session = (await loginRes.Content.ReadFromJsonAsync<AuthSessionResponse>())!;
        return (session.UserId, session.AccessToken);
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> CreateHighRateLimitFactory() =>
        _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["RateLimiting:RentalCostEstimatePermitLimit"] = "200",
                    ["RateLimiting:RentalCostEstimateWindowSeconds"] = "60"
                });
            });
        });

    private static HttpRequestMessage CreateAuthorizedRequest(HttpMethod method, string uri, string token)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static HttpRequestMessage CreateAuthorizedJsonRequest(HttpMethod method, string uri, string token, object body)
    {
        var request = CreateAuthorizedRequest(method, uri, token);
        request.Content = JsonContent.Create(body);
        return request;
    }

    private static HttpRequestMessage CreateAuthorizedRawJsonRequest(HttpMethod method, string uri, string token, string rawJson)
    {
        var request = CreateAuthorizedRequest(method, uri, token);
        request.Content = new StringContent(rawJson, Encoding.UTF8, "application/json");
        return request;
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(body);
    }
}
