using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Controllers;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services;
using RoomToRentRadar.Api.Services.Ai;
using RoomToRentRadar.Api.Services.Compare;
using RoomToRentRadar.Shared.Dtos;
using Xunit;

namespace RoomToRentRadarUnitTests;

/// <summary>US14 / T14.1 — chấm điểm 3 trục /10 và tóm tắt AI (có fallback theo luật).</summary>
public sealed class RoomComparisonServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeAiTextGenerator(string? reply) : IAiTextGenerator
    {
        public string? LastSystemPrompt { get; private set; }

        public IReadOnlyList<AiChatTurn> LastTurns { get; private set; } = [];

        public bool IsEnabled => reply is not null;

        public Task<string?> GenerateAsync(
            string systemPrompt,
            IReadOnlyList<AiChatTurn> turns,
            CancellationToken cancellationToken = default)
        {
            LastSystemPrompt = systemPrompt;
            LastTurns = turns;
            return Task.FromResult(reply);
        }
    }

    /// <summary>Chi phí 8,0 · Khoảng cách 9,7 · Không gian 7,2 =&gt; tổng 8,3.</summary>
    private static ListingDocument RoomA() => new()
    {
        Id = "room-a",
        Title = "Studio gần cổng ICTU",
        Rent = 1_600_000m,
        DistanceMeters = 400,
        Area = 20,
        Amenities = ["Wifi", "Điều hòa", "Nóng lạnh", "WC riêng"],
        Status = ListingAvailabilityStatus.Available,
        IsVerified = true
    };

    /// <summary>Chi phí 5,0 · Khoảng cách 7,0 · Không gian 10,0 =&gt; tổng 7,3.</summary>
    private static ListingDocument RoomB() => new()
    {
        Id = "room-b",
        Title = "Căn hộ mini rộng",
        Rent = 2_500_000m,
        DistanceMeters = 1200,
        Area = 30,
        Amenities = ["Wifi", "Điều hòa", "Nóng lạnh", "WC riêng", "Ban công", "Máy giặt"],
        Status = ListingAvailabilityStatus.Available,
        IsVerified = true
    };

    private static RoomComparisonService CreateSut(IAiTextGenerator? ai = null, params ListingDocument[] extra) =>
        new(
            new InMemoryListingRepository([RoomA(), RoomB(), .. extra]),
            ai ?? new DisabledAiTextGenerator(),
            new FixedTimeProvider());

    private static CompareAiSummaryRequest Request(string a = "room-a", string b = "room-b") =>
        new() { RoomAId = a, RoomBId = b };

    [Theory]
    [InlineData(1_000_000, 10.0)]
    [InlineData(1_600_000, 8.0)]
    [InlineData(2_500_000, 5.0)]
    [InlineData(800_000, 10.0)]
    [InlineData(9_000_000, 1.0)]
    public void CostScore_DropsOnePointPer300k(decimal rent, double expected) =>
        RoomComparisonScorer.CostScore(rent).Should().Be(expected);

    [Theory]
    [InlineData(150, 10.0)]
    [InlineData(400, 9.7)]
    [InlineData(1200, 7.0)]
    [InlineData(10_000, 1.0)]
    public void DistanceScore_DropsOnePointPer300m(double meters, double expected) =>
        RoomComparisonScorer.DistanceScore(meters).Should().Be(expected);

    [Theory]
    [InlineData(20, 4, 7.2)]
    [InlineData(30, 6, 10.0)]
    [InlineData(45, 0, 6.0)]
    [InlineData(0, 0, 1.0)]
    public void SpaceScore_CombinesAreaAndAmenities(double area, int amenities, double expected) =>
        RoomComparisonScorer.SpaceScore(area, amenities).Should().Be(expected);

    [Fact]
    public async Task Compare_ScoresBothRoomsOnThreeAxesAndPicksHigherOverall()
    {
        var result = await CreateSut().CompareAsync(Request());

        result.RoomA.Should().BeEquivalentTo(new
        {
            Id = "room-a", CostScore = 8.0, DistanceScore = 9.7, SpaceScore = 7.2, OverallScore = 8.3, AmenitiesCount = 4
        });
        result.RoomB.Should().BeEquivalentTo(new
        {
            Id = "room-b", CostScore = 5.0, DistanceScore = 7.0, SpaceScore = 10.0, OverallScore = 7.3, AmenitiesCount = 6
        });
        result.Axes.Select(a => (a.Key, a.Winner)).Should().Equal(
            (CompareAxisKeys.Cost, CompareWinner.A),
            (CompareAxisKeys.Distance, CompareWinner.A),
            (CompareAxisKeys.Space, CompareWinner.B));
        result.Winner.Should().Be(CompareWinner.A);
        result.RecommendedRoomId.Should().Be("room-a");
        result.GeneratedAt.Should().Be(Now);
    }

    [Fact]
    public async Task AiDisabled_UsesRuleBasedSummaryWithSameConclusion()
    {
        var result = await CreateSut().CompareAsync(Request());

        result.SummarySource.Should().Be(CompareSummarySource.Rule);
        result.Highlights.Should().Equal(
            "Chi phí: Phòng A rẻ hơn 900.000 đ/tháng.",
            "Đi lại: Phòng A gần ICTU hơn 800 m.",
            "Không gian: Phòng B rộng hơn 10 m², Phòng B có thêm 2 tiện ích.",
            "Kết luận: nên chọn Phòng A (8,3/10) nhờ ưu thế giá thuê và khoảng cách tới ICTU; Phòng B hợp hơn nếu bạn ưu tiên không gian và tiện ích.");
        result.Summary.Should().Be(string.Join(" ", result.Highlights));
    }

    [Fact]
    public async Task AiEnabled_UsesAiSummary_AndGroundsPromptInComputedFacts()
    {
        var ai = new FakeAiTextGenerator("  Phòng A rẻ và gần trường hơn, rất hợp với sinh viên.  ");

        var result = await CreateSut(ai).CompareAsync(Request());

        result.SummarySource.Should().Be(CompareSummarySource.Ai);
        result.Summary.Should().Be("Phòng A rẻ và gần trường hơn, rất hợp với sinh viên.");
        result.Highlights.Should().HaveCount(4, "UI vẫn cần các ý so sánh theo luật");
        result.RecommendedRoomId.Should().Be("room-a", "AI chỉ viết lời, không đổi kết luận");

        ai.LastSystemPrompt.Should().Contain("Chỉ dùng số liệu được cung cấp");
        var facts = ai.LastTurns.Should().ContainSingle().Subject;
        facts.IsUser.Should().BeTrue();
        facts.Text.Should().Contain("1.600.000 đ").And.Contain("2.500.000 đ").And.Contain("Phòng nên chọn: Phòng A.");
    }

    [Fact]
    public async Task AiReturnsNothing_FallsBackToRuleSummary()
    {
        var result = await CreateSut(new FakeAiTextGenerator(null)).CompareAsync(Request());

        result.SummarySource.Should().Be(CompareSummarySource.Rule);
        result.Summary.Should().StartWith("Chi phí: Phòng A rẻ hơn");
    }

    [Fact]
    public async Task IdenticalRooms_AreATie_WithNoRecommendedRoom()
    {
        var twin = RoomA();
        twin.Id = "room-a-twin";

        var result = await CreateSut(extra: twin).CompareAsync(Request("room-a", "room-a-twin"));

        result.Winner.Should().Be(CompareWinner.Tie);
        result.RecommendedRoomId.Should().BeNull();
        result.Axes.Should().OnlyContain(a => a.Winner == CompareWinner.Tie);
        result.Highlights.Should().Equal(
            "Chi phí: hai phòng cùng giá thuê.",
            "Đi lại: hai phòng cách ICTU như nhau.",
            "Không gian: hai phòng tương đương về diện tích và tiện ích.",
            "Kết luận: hai phòng ngang điểm (8,3 và 8,3/10), hãy chọn theo tiêu chí bạn ưu tiên.");
    }

    [Fact]
    public async Task RentedButApprovedRoom_CanStillBeCompared()
    {
        var rented = RoomB();
        rented.Id = "room-rented";
        rented.Status = ListingAvailabilityStatus.Rented;

        var result = await CreateSut(extra: rented).CompareAsync(Request("room-a", "room-rented"));

        result.RoomB.Id.Should().Be("room-rented");
    }

    [Theory]
    [InlineData("", "room-b")]
    [InlineData("room-a", "  ")]
    [InlineData("room-a", "ROOM-A")]
    public async Task InvalidRequest_ThrowsValidationException(string roomA, string roomB)
    {
        var act = () => CreateSut().CompareAsync(Request(roomA, roomB));

        await act.Should().ThrowAsync<RequestValidationException>();
    }

    [Fact]
    public async Task UnknownOrUnapprovedRoom_ThrowsNotFound()
    {
        var pending = RoomB();
        pending.Id = "room-pending";
        pending.ModerationStatus = ListingModerationStatus.PendingReview;
        var sut = CreateSut(extra: pending);

        await sut.Invoking(s => s.CompareAsync(Request("room-a", "missing")))
            .Should().ThrowAsync<CompareRoomNotFoundException>();
        await sut.Invoking(s => s.CompareAsync(Request("room-a", "room-pending")))
            .Should().ThrowAsync<CompareRoomNotFoundException>()
            .Where(e => e.ListingId == "room-pending");
    }

    [Fact]
    public async Task Controller_Returns200WithComparison()
    {
        var controller = new CompareController(CreateSut())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var response = await controller.AiSummary(Request());

        response.Result.Should().BeOfType<OkObjectResult>()
            .Which.Value.Should().BeOfType<CompareAiSummaryResponse>()
            .Which.Winner.Should().Be(CompareWinner.A);
    }

    [Fact]
    public async Task Controller_UnknownRoom_Returns404()
    {
        var controller = new CompareController(CreateSut())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var response = await controller.AiSummary(Request("room-a", "missing"));

        response.Result.Should().BeOfType<ObjectResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status404NotFound);
    }
}
