using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadarUnitTests.Compare.Fixtures;

namespace RoomToRentRadarUnitTests.Compare;

/// <summary>
/// US10 / T10.2 (Group 1) — Comprehensive integration tests for live <c>GET /api/rooms/compare</c>
/// against <see cref="CompareTestFactory"/> + <see cref="CompareDatasetSeeder"/> + <see cref="CompareOracle"/>.
/// Verifies all 13 fields of <see cref="CompareRoomDto"/>, parity with <c>GET /api/rooms/{roomId}</c>,
/// campus precedence (BR-CMP-01..03), unavailable rooms (UC-13 A2), anti-IDOR visibility across all roles
/// (BR-LST-04a), runtime id count/duplicate validation, adversarial inputs, and concurrent SQLite reads.
/// </summary>
[TestFixture]
public class CompareEndpointOracleIntegrationTests
{
    private CompareTestFactory _factory = null!;
    private IReadOnlyList<CompareSeedRoom> _dataset = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        _dataset = CompareDatasetSeeder.CreateDataset();
        _factory = new CompareTestFactory();
        _factory.Seed(_dataset);
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _factory.Dispose();
    }

    [Test]
    public async Task CompareRooms_ThreeAvailableRoomsInReversedOrder_MatchesOracleAndRoomDetailExactly()
    {
        // API-01, API-02, API-03: Guest (anonymous) compares 3 rooms covering PerCubicMeter, PerPerson, Included,
        // verified SafetyScore, SortOrder=0 cover thumb vs null cover, and exact requested order preservation.
        var orderedIds = new[]
        {
            CompareDatasetSeeder.BigSafeId,
            CompareDatasetSeeder.CheapSmallId,
            CompareDatasetSeeder.MidBalancedId
        };
        var ictu = CompareDatasetSeeder.Campus("ICTU");

        var response = await _factory.GetAsAsync($"/api/rooms/compare?ids={string.Join(",", orderedIds)}");
        var body = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        var comparison = JsonSerializer.Deserialize<ComparisonDto>(body, CompareTestFactory.JsonOptions);
        Assert.That(comparison, Is.Not.Null);
        Assert.That(comparison!.CampusId, Is.EqualTo("ICTU"));
        Assert.That(comparison.Rooms.Select(r => r.Id).ToArray(), Is.EqualTo(orderedIds));

        foreach (var actual in comparison.Rooms)
        {
            var seed = _dataset.Single(r => r.Id == actual.Id);
            var expected = CompareDatasetSeeder.ToExpectedCompareDto(seed, ictu, CompareTestFactory.MediaPublicBaseUrl);

            // Cross-check live GET /api/rooms/{id} parity on the same room.
            var detailResponse = await _factory.GetAsAsync($"/api/rooms/{actual.Id}");
            var detail = await detailResponse.Content.ReadFromJsonAsync<RoomDetailDto>(CompareTestFactory.JsonOptions);

            Assert.Multiple(() =>
            {
                Assert.That(actual.Title, Is.EqualTo(expected.Title));
                Assert.That(actual.CoverThumbUrl, Is.EqualTo(expected.CoverThumbUrl), "BR-MED-05 cover thumb URL");
                Assert.That(actual.Status, Is.EqualTo(expected.Status));
                Assert.That(actual.MonthlyRentVnd, Is.EqualTo(expected.MonthlyRentVnd));
                Assert.That(actual.DepositVnd, Is.EqualTo(expected.DepositVnd));
                Assert.That(actual.AreaM2, Is.EqualTo(expected.AreaM2));
                Assert.That(actual.RoomType, Is.EqualTo(expected.RoomType));
                Assert.That(actual.DistanceKm, Is.EqualTo(expected.DistanceKm), "BR-SRCH-03 distance parity");
                Assert.That(actual.Amenities, Is.EqualTo(expected.Amenities));
                Assert.That(actual.SafetyScore, Is.EqualTo(expected.SafetyScore), "BR-LST-08 safety score");
                Assert.That(actual.IsSafetyVerified, Is.EqualTo(expected.IsSafetyVerified));
                Assert.That(actual.EstimatedMonthlyTotalVnd, Is.EqualTo(expected.EstimatedMonthlyTotalVnd), "BR-LST-03 utility estimate");
                Assert.That(actual.ValueMetrics, Is.EqualTo(expected.ValueMetrics), "BR-CPR-04 value metrics");
                Assert.That(actual.DistanceKm, Is.EqualTo(detail!.DistanceKm));
                Assert.That(actual.SafetyScore, Is.EqualTo(detail.Safety.Score));
                Assert.That(actual.EstimatedMonthlyTotalVnd, Is.EqualTo(detail.Utilities.EstimatedMonthlyTotalVnd));
                Assert.That(actual.ValueMetrics!.MonthlyCostBreakdown.EstimatedMonthlyTotalVnd,
                    Is.EqualTo(detail.Utilities.EstimatedMonthlyTotalVnd), "BR-CPR-04 breakdown total parity");
            });
        }

        // Anti-PII check (GUARDRAILS §1.5.6): CompareRoomDto response never leaks landlord phone/email.
        Assert.Multiple(() =>
        {
            Assert.That(body, Does.Not.Contain("phoneNumber"));
            Assert.That(body, Does.Not.Contain("0988111222"));
            Assert.That(body, Does.Not.Contain("owner@compare.local"));
        });
    }

    [Test]
    public async Task CompareRooms_SupplementalGoldenRooms_PreservesNullVsZeroTrimmedNoteAndMatchesOracleBestValue()
    {
        // BR-CPR-04 / BR-LST-03: isolated factory seeded only with the value-metrics golden rooms so the
        // null-vs-zero breakdown semantics and Best Value eligibility can be asserted on their own.
        var ictu = CompareDatasetSeeder.Campus("ICTU");
        var supplemental = CompareDatasetSeeder.CreateValueMetricsSupplementalRooms();
        var seedById = supplemental.ToDictionary(room => room.Id);

        using var factory = new CompareTestFactory();
        factory.Seed(supplemental);

        var incompleteFirstOrder = new[]
        {
            CompareDatasetSeeder.ValueIncompleteNoteId,
            CompareDatasetSeeder.ValueFullGoldenId,
            CompareDatasetSeeder.ValuePerPersonRoundId
        };
        var perPersonFirstOrder = new[]
        {
            CompareDatasetSeeder.ValuePerPersonRoundId,
            CompareDatasetSeeder.ValueIncompleteNoteId,
            CompareDatasetSeeder.ValueFullGoldenId
        };

        // Token-level JSON assertions (camelCase) on the incomplete-first order.
        var firstResponse = await factory.GetAsAsync($"/api/rooms/compare?ids={string.Join(",", incompleteFirstOrder)}");
        var firstBody = await firstResponse.Content.ReadAsStringAsync();
        Assert.That(firstResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), firstBody);

        using (var doc = JsonDocument.Parse(firstBody))
        {
            var rooms = doc.RootElement.GetProperty("rooms");
            var incompleteBreakdown = rooms.EnumerateArray()
                .Single(r => r.GetProperty("id").GetString() == CompareDatasetSeeder.ValueIncompleteNoteId)
                .GetProperty("valueMetrics")
                .GetProperty("monthlyCostBreakdown");
            var fullBreakdown = rooms.EnumerateArray()
                .Single(r => r.GetProperty("id").GetString() == CompareDatasetSeeder.ValueFullGoldenId)
                .GetProperty("valueMetrics")
                .GetProperty("monthlyCostBreakdown");

            Assert.Multiple(() =>
            {
                Assert.That(incompleteBreakdown.GetProperty("estimatedElectricityVnd").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(incompleteBreakdown.GetProperty("internetFeeVnd").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(incompleteBreakdown.GetProperty("estimatedWaterVnd").GetInt64(), Is.Zero,
                    "Included water is 0, not null (BR-CPR-04).");
                Assert.That(incompleteBreakdown.GetProperty("parkingFeeVnd").GetInt64(), Is.Zero,
                    "Declared free parking is 0, not null (BR-CPR-04).");
                Assert.That(incompleteBreakdown.GetProperty("waterPriceUnit").GetString(), Is.EqualTo("Included"));
                Assert.That(incompleteBreakdown.GetProperty("otherFeesNote").GetString(), Is.EqualTo("Phí rác theo hợp đồng"));

                Assert.That(fullBreakdown.GetProperty("estimatedElectricityVnd").ValueKind, Is.EqualTo(JsonValueKind.Number));
                Assert.That(fullBreakdown.GetProperty("estimatedWaterVnd").ValueKind, Is.EqualTo(JsonValueKind.Number));
                Assert.That(fullBreakdown.GetProperty("internetFeeVnd").ValueKind, Is.EqualTo(JsonValueKind.Number));
                Assert.That(fullBreakdown.GetProperty("parkingFeeVnd").GetInt64(), Is.EqualTo(50_000));
            });
        }

        // DTO equality plus Best Value winners must hold in every requested id order.
        foreach (var order in new[] { incompleteFirstOrder, perPersonFirstOrder })
        {
            var response = await factory.GetAsAsync($"/api/rooms/compare?ids={string.Join(",", order)}");
            var body = await response.Content.ReadAsStringAsync();
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);

            var comparison = JsonSerializer.Deserialize<ComparisonDto>(body, CompareTestFactory.JsonOptions);
            Assert.That(comparison, Is.Not.Null);
            Assert.That(comparison!.Rooms.Select(r => r.Id), Is.EqualTo(order));

            var expectedRooms = order
                .Select(id => CompareDatasetSeeder.ToExpectedCompareDto(seedById[id], ictu, CompareTestFactory.MediaPublicBaseUrl))
                .ToList();

            Assert.Multiple(() =>
            {
                for (var i = 0; i < order.Length; i++)
                {
                    Assert.That(comparison.Rooms[i].EstimatedMonthlyTotalVnd,
                        Is.EqualTo(expectedRooms[i].EstimatedMonthlyTotalVnd), $"{order[i]} BR-LST-03 total");
                    Assert.That(comparison.Rooms[i].ValueMetrics,
                        Is.EqualTo(expectedRooms[i].ValueMetrics), $"{order[i]} BR-CPR-04 value metrics");
                }
            });

            var bestValue = CompareOracle.EvaluateValueMetricsBestValue(expectedRooms);

            Assert.Multiple(() =>
            {
                Assert.That(
                    bestValue.WinningRoomIds(CompareValueMetricRow.RentPerM2, expectedRooms),
                    Is.EquivalentTo(new[] { CompareDatasetSeeder.ValueIncompleteNoteId, CompareDatasetSeeder.ValueFullGoldenId }),
                    "Incomplete and full-golden rooms tie at 100,000 VND/m² rent.");

                Assert.That(
                    bestValue.WinningRoomIds(CompareValueMetricRow.EstimatedMonthlyCostPerM2, expectedRooms),
                    Is.EqualTo(new[] { CompareDatasetSeeder.ValuePerPersonRoundId }),
                    "Only the complete-utility per-person room can win estimated cost per m² (105,001 vs 121,200).");

                Assert.That(
                    bestValue.WinningRoomIds(CompareValueMetricRow.EstimatedMoveInCost, expectedRooms),
                    Is.EqualTo(new[] { CompareDatasetSeeder.ValuePerPersonRoundId }),
                    "Lowest move-in cost is the per-person room (1,500,005 vs 2,000,000 / 3,500,000).");

                var incompleteIndex = Array.IndexOf(order, CompareDatasetSeeder.ValueIncompleteNoteId);
                Assert.That(bestValue.WinningColumns(CompareValueMetricRow.EstimatedMonthlyCostPerM2),
                    Does.Not.Contain(incompleteIndex),
                    "Incomplete utility pricing is excluded from cost per m² even at 100,000 VND/m².");
                Assert.That(bestValue.IsBestValue(CompareValueMetricRow.EstimatedMonthlyCostPerM2, incompleteIndex), Is.False);
            });
        }
    }

    [Test]
    public async Task CompareRooms_CampusResolutionPriority_ExplicitOverridesProfileOverridesDefault()
    {
        // API-04 (BR-CMP-01..03): Guest -> ICTU, Student(TUEBA) -> TUEBA, Explicit TNUE -> TNUE.
        var ids = $"{CompareDatasetSeeder.MidBalancedId},{CompareDatasetSeeder.BigSafeId}";
        var mid = _dataset.Single(r => r.Id == CompareDatasetSeeder.MidBalancedId);
        var big = _dataset.Single(r => r.Id == CompareDatasetSeeder.BigSafeId);

        var guestResp = await _factory.GetAsAsync($"/api/rooms/compare?ids={ids}");
        var studentProfileResp = await _factory.GetAsAsync(
            $"/api/rooms/compare?ids={ids}",
            CompareDatasetSeeder.StudentTuebaId,
            "Student");
        var explicitOverrideResp = await _factory.GetAsAsync(
            $"/api/rooms/compare?ids={ids}&campusId=TNUE",
            CompareDatasetSeeder.StudentTuebaId,
            "Student");

        Assert.Multiple(() =>
        {
            Assert.That(guestResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(studentProfileResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(explicitOverrideResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });

        var guestDto = (await guestResp.Content.ReadFromJsonAsync<ComparisonDto>(CompareTestFactory.JsonOptions))!;
        var profileDto = (await studentProfileResp.Content.ReadFromJsonAsync<ComparisonDto>(CompareTestFactory.JsonOptions))!;
        var explicitDto = (await explicitOverrideResp.Content.ReadFromJsonAsync<ComparisonDto>(CompareTestFactory.JsonOptions))!;

        var ictu = CompareDatasetSeeder.Campus("ICTU");
        var tueba = CompareDatasetSeeder.Campus("TUEBA");
        var tnue = CompareDatasetSeeder.Campus("TNUE");

        Assert.Multiple(() =>
        {
            Assert.That(guestDto.CampusId, Is.EqualTo("ICTU"));
            Assert.That(guestDto.Rooms[0].DistanceKm, Is.EqualTo(CompareOracle.CalculateDistanceKm(mid.Latitude, mid.Longitude, ictu)));
            Assert.That(guestDto.Rooms[1].DistanceKm, Is.EqualTo(CompareOracle.CalculateDistanceKm(big.Latitude, big.Longitude, ictu)));

            Assert.That(profileDto.CampusId, Is.EqualTo("TUEBA"));
            Assert.That(profileDto.Rooms[0].DistanceKm, Is.EqualTo(CompareOracle.CalculateDistanceKm(mid.Latitude, mid.Longitude, tueba)));
            Assert.That(profileDto.Rooms[1].DistanceKm, Is.EqualTo(CompareOracle.CalculateDistanceKm(big.Latitude, big.Longitude, tueba)));

            Assert.That(explicitDto.CampusId, Is.EqualTo("TNUE"));
            Assert.That(explicitDto.Rooms[0].DistanceKm, Is.EqualTo(CompareOracle.CalculateDistanceKm(mid.Latitude, mid.Longitude, tnue)));
            Assert.That(explicitDto.Rooms[1].DistanceKm, Is.EqualTo(CompareOracle.CalculateDistanceKm(big.Latitude, big.Longitude, tnue)));
            Assert.That(explicitDto.Rooms[1].DistanceKm, Is.LessThan(explicitDto.Rooms[0].DistanceKm),
                "BigSafe is 0.2 km from TNUE and becomes the closest room after switching campus.");
        });
    }

    [Test]
    public async Task CompareRooms_AvailableRentedAndUnpublishedTogether_Returns200WithStatusesIntact()
    {
        // API-05 (UC-13 A2, BR-LST-04a): unavailable rooms stay in comparison with their exact status.
        var ids = $"{CompareDatasetSeeder.MidBalancedId},{CompareDatasetSeeder.RentedCheapestId},{CompareDatasetSeeder.UnpublishedId}";

        var response = await _factory.GetAsAsync($"/api/rooms/compare?ids={ids}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var dto = (await response.Content.ReadFromJsonAsync<ComparisonDto>(CompareTestFactory.JsonOptions))!;
        Assert.Multiple(() =>
        {
            Assert.That(dto.Rooms.Select(r => r.Id), Is.EqualTo(new[]
            {
                CompareDatasetSeeder.MidBalancedId,
                CompareDatasetSeeder.RentedCheapestId,
                CompareDatasetSeeder.UnpublishedId
            }));
            Assert.That(dto.Rooms.Select(r => r.Status), Is.EqualTo(new[]
            {
                ListingStatus.Available,
                ListingStatus.Rented,
                ListingStatus.Unpublished
            }));
        });
    }

    [Test]
    public async Task CompareRooms_UnverifiedSafetyRoom_ReturnsDeclaredSafetyScoreAndVerifiedFalse()
    {
        // BR-LST-08: cmp-tie-rent has IsSafetyVerified=false with 3 declared features -> score 3, isSafetyVerified=false.
        var ids = $"{CompareDatasetSeeder.MidBalancedId},{CompareDatasetSeeder.TieRentId}";

        var response = await _factory.GetAsAsync($"/api/rooms/compare?ids={ids}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var dto = (await response.Content.ReadFromJsonAsync<ComparisonDto>(CompareTestFactory.JsonOptions))!;
        Assert.Multiple(() =>
        {
            Assert.That(dto.Rooms[0].SafetyScore, Is.EqualTo(4));
            Assert.That(dto.Rooms[0].IsSafetyVerified, Is.True);
            Assert.That(dto.Rooms[1].SafetyScore, Is.EqualTo(3));
            Assert.That(dto.Rooms[1].IsSafetyVerified, Is.False);
        });
    }

    [TestCase("/api/rooms/compare")]
    [TestCase("/api/rooms/compare?ids=")]
    [TestCase("/api/rooms/compare?ids=   ")]
    [TestCase("/api/rooms/compare?ids=cmp-cheap-small")]
    [TestCase("/api/rooms/compare?ids=cmp-cheap-small,cmp-mid-balanced,cmp-big-safe,cmp-tie-rent")]
    [TestCase("/api/rooms/compare?ids=cmp-cheap-small,cmp-cheap-small")]
    [TestCase("/api/rooms/compare?ids=cmp-cheap-small,%20cmp-cheap-small%20,cmp-mid-balanced")]
    [TestCase("/api/rooms/compare?ids=cmp-cheap-small,,cmp-mid-balanced")]
    [TestCase("/api/rooms/compare?ids=cmp-cheap-small,cmp-mid-balanced,")]
    public async Task CompareRooms_InvalidCountBlankOrDuplicateIds_Returns400ValidationFailed(string url)
    {
        // API-06, API-07: runtime 0/1/4/blank/duplicate id boundaries return problem+json VALIDATION_FAILED.
        var response = await _factory.GetAsAsync(url);
        var body = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), body);
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        using var doc = JsonDocument.Parse(body);
        Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task CompareRooms_UnknownCampusId_Returns400CampusNotFound()
    {
        // API-08
        var url = $"/api/rooms/compare?ids={CompareDatasetSeeder.CheapSmallId},{CompareDatasetSeeder.MidBalancedId}&campusId=UNKNOWN_CAMPUS";
        var response = await _factory.GetAsAsync(url);
        var body = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), body);
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        using var doc = JsonDocument.Parse(body);
        Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.CampusNotFound));
    }

    [TestCase(CompareDatasetSeeder.PendingId)]
    [TestCase(CompareDatasetSeeder.SuspendedId)]
    public async Task CompareRooms_HiddenRooms_EnforceAntiIdorAcrossRolesAndMatchMissingRoomError(string hiddenRoomId)
    {
        // API-09, API-10, API-11 (BR-LST-04a, GUARDRAILS §1.5.6):
        // Guest, Student, and non-owner Landlord receive 404 ROOM_NOT_FOUND indistinguishable from missing room;
        // Owner and Admin receive 200 OK.
        var hiddenUrl = $"/api/rooms/compare?ids={CompareDatasetSeeder.CheapSmallId},{hiddenRoomId}";
        var missingUrl = $"/api/rooms/compare?ids={CompareDatasetSeeder.CheapSmallId},missing-room-id";

        var missingResp = await _factory.GetAsAsync(missingUrl);
        var guestResp = await _factory.GetAsAsync(hiddenUrl);
        var studentResp = await _factory.GetAsAsync(hiddenUrl, CompareDatasetSeeder.StudentTuebaId, "Student");
        var otherLandlordResp = await _factory.GetAsAsync(hiddenUrl, CompareDatasetSeeder.OtherLandlordId, "Landlord");
        var ownerResp = await _factory.GetAsAsync(hiddenUrl, CompareDatasetSeeder.OwnerLandlordId, "Landlord");
        var adminResp = await _factory.GetAsAsync(hiddenUrl, CompareDatasetSeeder.AdminUserId, "Admin");

        var missingBody = await missingResp.Content.ReadAsStringAsync();
        var guestBody = await guestResp.Content.ReadAsStringAsync();
        var studentBody = await studentResp.Content.ReadAsStringAsync();
        var otherBody = await otherLandlordResp.Content.ReadAsStringAsync();

        using var missingDoc = JsonDocument.Parse(missingBody);
        using var guestDoc = JsonDocument.Parse(guestBody);
        using var studentDoc = JsonDocument.Parse(studentBody);
        using var otherDoc = JsonDocument.Parse(otherBody);

        Assert.Multiple(() =>
        {
            Assert.That(missingResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(guestResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(studentResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(otherLandlordResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(missingDoc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.RoomNotFound));
            Assert.That(guestDoc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.RoomNotFound));
            Assert.That(studentDoc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.RoomNotFound));
            Assert.That(otherDoc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.RoomNotFound));
            Assert.That(guestBody, Does.Not.Contain("Flagged by moderation"));
            Assert.That(guestBody, Does.Not.Contain("Compare Suspended Room"));
            Assert.That(guestBody, Does.Not.Contain("Compare Pending Review Room"));
            Assert.That(ownerResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(adminResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    [Test]
    public async Task CompareRooms_AdversarialSqlInjectionInputAndConcurrentRequests_StaySafeAndConsistent()
    {
        // API-12 (GUARDRAILS §1.5.5): SQLi payload must not trigger 500 or leak rows;
        // 20 parallel readers run against a real file-backed SQLite database (WAL/connection pool, matching T04.3).
        var sqliUrl = $"/api/rooms/compare?ids={CompareDatasetSeeder.CheapSmallId},{Uri.EscapeDataString("' OR 1=1--")}";
        var sqliResp = await _factory.GetAsAsync(sqliUrl);

        Assert.That(sqliResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        using var fileFactory = new CompareTestFactory(useFileDatabase: true);
        fileFactory.Seed(_dataset);

        var validUrl = $"/api/rooms/compare?ids={CompareDatasetSeeder.CheapSmallId},{CompareDatasetSeeder.MidBalancedId},{CompareDatasetSeeder.BigSafeId}";
        var tasks = Enumerable.Range(0, 20)
            .Select(_ => fileFactory.GetAsAsync(validUrl))
            .ToArray();
        var responses = await Task.WhenAll(tasks);

        foreach (var resp in responses)
        {
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var dto = await resp.Content.ReadFromJsonAsync<ComparisonDto>(CompareTestFactory.JsonOptions);
            Assert.That(dto!.Rooms.Select(r => r.Id), Is.EqualTo(new[]
            {
                CompareDatasetSeeder.CheapSmallId,
                CompareDatasetSeeder.MidBalancedId,
                CompareDatasetSeeder.BigSafeId
            }));
        }
    }
}
