using System.Text.Json;
using FluentAssertions;
using RoomToRentRadar.Models;
using RoomToRentRadar.Models.Contracts;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services;
using RoomToRentRadar.Utilities;
using Xunit;

namespace RoomToRentRadarUnitTests;

public class CompareRoomsAiTests
{
    [Fact]
    public void RoomComparisonScoreHelper_ComputesValidScoresAndVerdict()
    {
        var roomA = new RoomComparisonItemModel
        {
            Id = "room-a",
            Title = "Phòng trọ Khép kín Ngõ 168",
            ShortTitle = "Ngõ 168",
            Rent = 1_800_000,
            Area = 22,
            DistanceMeters = 320,
            Has360 = true,
            IsVerified = true
        };

        var roomB = new RoomComparisonItemModel
        {
            Id = "room-b",
            Title = "Chung cư mini Khu B",
            ShortTitle = "Khu B",
            Rent = 2_400_000,
            Area = 28,
            DistanceMeters = 850,
            Has360 = false,
            IsVerified = true
        };

        var scoreA = RoomComparisonScoreHelper.ComputeScores(roomA);
        var scoreB = RoomComparisonScoreHelper.ComputeScores(roomB);
        var verdict = RoomComparisonScoreHelper.BuildDeterministicVerdict(roomA, roomB);

        scoreA.CostScore.Should().BeGreaterThan(scoreB.CostScore);
        scoreA.DistanceScore.Should().BeGreaterThan(scoreB.DistanceScore);
        verdict.OverallSuggestion.Should().Contain(roomA.Title);
        verdict.CostBullet.Should().Contain("Ngõ 168");
        verdict.DistanceBullet.Should().Contain("Ngõ 168");
        verdict.SpaceBullet.Should().Contain("Khu B");
    }

    [Fact]
    public async Task LoadAvailableRooms_And_SlotSelection_UpdatesScoresAndAiVerdict()
    {
        var mockListings = new MockListingsService();
        var listingPage = await mockListings.GetListingsAsync("ictu-main", 1, 50, "distance");
        var vm = new CompareRoomsViewModel(mockListings, new MockCompareAiService());

        await vm.LoadAvailableRoomsAsync();

        vm.AvailableRooms.Count.Should().Be(45);
        vm.AvailableRooms.Select(r => r.Id).Should().BeEquivalentTo(listingPage.Items.Select(i => i.Id));
        vm.ComparedRooms.Count.Should().BeGreaterThanOrEqualTo(2);
        vm.HasAiVerdict.Should().BeTrue();
        vm.CostProgressA.Should().BeInRange(0.4, 1.0);
        vm.DistanceProgressB.Should().BeInRange(0.4, 1.0);
        vm.AiOverallSuggestion.Should().NotBeNullOrWhiteSpace();

        if (vm.AvailableRooms.Count >= 3)
        {
            var thirdRoom = vm.AvailableRooms[2];
            vm.SelectedSlotBRoom = thirdRoom;
            vm.Slot2!.Id.Should().Be(thirdRoom.Id);
            vm.HasAiVerdict.Should().BeTrue();
        }

        await vm.RefreshAiVerdictCommand.ExecuteAsync(null);
        vm.IsAnalyzingAi.Should().BeFalse();
        vm.StatusMessage.Should().Contain("AI");
    }

    [Fact]
    public void CompareAiContracts_MatchBackendT14_1RequestAndResponseShape()
    {
        var reqJson = JsonSerializer.Serialize(new CompareAiSummaryRequestContract
        {
            RoomAId = "room-2026-001",
            RoomBId = "room-2026-005"
        });
        reqJson.Should().Contain("\"roomAId\":\"room-2026-001\"");
        reqJson.Should().Contain("\"roomBId\":\"room-2026-005\"");
        reqJson.Should().NotContain("roomIds");

        const string backendResponseJson = """
        {
          "roomA": {
            "id": "room-2026-001",
            "title": "Phòng A",
            "rent": 1800000,
            "area": 22.5,
            "distanceMeters": 400,
            "amenitiesCount": 5,
            "costScore": 8.4,
            "distanceScore": 8.9,
            "spaceScore": 7.6,
            "overallScore": 8.3
          },
          "roomB": {
            "id": "room-2026-005",
            "title": "Phòng B",
            "rent": 2600000,
            "area": 28.0,
            "distanceMeters": 850,
            "amenitiesCount": 7,
            "costScore": 6.8,
            "distanceScore": 7.2,
            "spaceScore": 8.8,
            "overallScore": 7.6
          },
          "axes": [
            { "key": "cost", "label": "Chi phí", "scoreA": 8.4, "scoreB": 6.8, "winner": "A" },
            { "key": "distance", "label": "Khoảng cách tới ICTU", "scoreA": 8.9, "scoreB": 7.2, "winner": "A" },
            { "key": "space", "label": "Không gian & tiện ích", "scoreA": 7.6, "scoreB": 8.8, "winner": "B" }
          ],
          "winner": "A",
          "recommendedRoomId": "room-2026-001",
          "summary": "Nên chọn Phòng A vì cân bằng chi phí và khoảng cách tới ICTU.",
          "summarySource": "ai",
          "highlights": [
            "Tiết kiệm hơn 800.000đ/tháng",
            "Gần cổng ICTU hơn 450m",
            "Phòng B rộng hơn 5,5 m2"
          ]
        }
        """;

        var dto = JsonSerializer.Deserialize<CompareAiSummaryResponseContract>(backendResponseJson)!;
        var roomA = new RoomComparisonItemModel { Id = "room-2026-001", Title = "Phòng A", ShortTitle = "A", Rent = 1800000, Area = 22.5, DistanceMeters = 400 };
        var roomB = new RoomComparisonItemModel { Id = "room-2026-005", Title = "Phòng B", ShortTitle = "B", Rent = 2600000, Area = 28.0, DistanceMeters = 850 };
        var fallback = RoomComparisonScoreHelper.BuildDeterministicVerdict(roomA, roomB);

        var mapped = CompareAiContractMapper.MapToVerdict(dto, roomA, roomB, fallback);

        mapped.IsFromLiveApi.Should().BeTrue();
        mapped.ScoreA.CostScore.Should().Be(8.4);
        mapped.ScoreA.OverallScore.Should().Be(8.3);
        mapped.ScoreB.SpaceScore.Should().Be(8.8);
        mapped.WinnerTitle.Should().Be("Phòng A");
        mapped.OverallSuggestion.Should().Contain("Nên chọn Phòng A");
        mapped.CostBullet.Should().Contain("800.000");
        mapped.DistanceBullet.Should().Contain("450m");
        mapped.SpaceBullet.Should().Contain("5,5 m2");
        mapped.SourceNote.Should().Contain("Claude");
    }
}
