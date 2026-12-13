using FluentAssertions;
using RoomToRentRadar.Models;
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
}
