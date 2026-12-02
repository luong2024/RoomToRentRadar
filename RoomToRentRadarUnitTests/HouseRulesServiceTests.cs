using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Controllers;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services.HouseRules;
using RoomToRentRadar.Shared.Dtos;
using Xunit;

namespace RoomToRentRadarUnitTests;

public sealed class HouseRulesServiceTests
{
    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    private static (HouseRulesService Service, InMemoryListingRepository Repo, FakeTimeProvider Clock) CreateSut(
        string landlordId = "landlord-01",
        string listingId = "room-2026-hr-1")
    {
        var listing = new ListingDocument
        {
            Id = listingId,
            Title = "Phòng test nội quy",
            Status = ListingAvailabilityStatus.Available,
            IsVerified = true,
            Landlord = new LandlordDocument { Id = landlordId, Name = "Chủ trọ Test", Phone = "0988000111" },
            HouseRules = new HouseRulesDocument
            {
                Version = 1,
                UpdatedAt = new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.Zero),
                QuietHours = "22:00 - 06:00",
                GuestPolicy = "Không qua đêm",
                CookingRules = "Nấu bếp chung",
                ParkingRules = "Tối đa 1 xe máy"
            }
        };

        var repo = new InMemoryListingRepository([listing]);
        var historyRepo = new InMemoryHouseRulesHistoryRepository();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        return (new HouseRulesService(repo, historyRepo, clock), repo, clock);
    }

    [Fact]
    public async Task GetByListingIdAsync_ReturnsCurrentRules_WithEmptyHistoryInitially()
    {
        var (service, _, _) = CreateSut();

        var result = await service.GetByListingIdAsync("room-2026-hr-1");

        result.ListingId.Should().Be("room-2026-hr-1");
        result.Version.Should().Be(1);
        result.QuietHours.Should().Be("22:00 - 06:00");
        result.History.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateHouseRulesAsync_IncrementsVersionAndAppendsPreviousSnapshotsInHistory()
    {
        var (service, _, clock) = CreateSut();

        var v2 = await service.UpdateHouseRulesAsync("room-2026-hr-1", "landlord-01", new UpdateHouseRulesRequestDto
        {
            QuietHours = "23:00 - 06:00",
            GuestPolicy = "Đăng ký trước với chủ trọ",
            CookingRules = "Được nấu trong phòng",
            ParkingRules = "Miễn phí 1 xe"
        });

        v2.Version.Should().Be(2);
        v2.UpdatedAt.Should().Be(clock.GetUtcNow());
        v2.QuietHours.Should().Be("23:00 - 06:00");
        v2.History.Should().ContainSingle(h => h.Version == 1 && h.QuietHours == "22:00 - 06:00");

        clock.Advance(TimeSpan.FromHours(2));
        var v3 = await service.UpdateHouseRulesAsync("room-2026-hr-1", "landlord-01", new UpdateHouseRulesRequestDto
        {
            QuietHours = "23:30 - 05:30",
            GuestPolicy = "Không giới hạn trước 22h",
            CookingRules = "Bếp từ",
            ParkingRules = "Có thẻ xe"
        });

        v3.Version.Should().Be(3);
        v3.History.Select(h => h.Version).Should().Equal(2, 1);
    }

    [Fact]
    public async Task UpdateHouseRulesAsync_ThrowsForbidden_WhenDifferentLandlord()
    {
        var (service, _, _) = CreateSut(landlordId: "landlord-01");

        Func<Task> act = () => service.UpdateHouseRulesAsync("room-2026-hr-1", "landlord-other", new UpdateHouseRulesRequestDto
        {
            QuietHours = "22:00 - 06:00"
        });

        await act.Should().ThrowAsync<HouseRulesForbiddenException>();
    }

    [Fact]
    public async Task UpdateHouseRulesAsync_ThrowsNotFound_WhenListingMissing()
    {
        var (service, _, _) = CreateSut();

        Func<Task> act = () => service.UpdateHouseRulesAsync("missing-room", "landlord-01", new UpdateHouseRulesRequestDto
        {
            QuietHours = "22:00 - 06:00"
        });

        await act.Should().ThrowAsync<HouseRulesNotFoundException>();
    }

    [Fact]
    public async Task UpdateHouseRulesAsync_ThrowsValidation_WhenAllFieldsBlankOrTooLong()
    {
        var (service, _, _) = CreateSut();

        Func<Task> blankAct = () => service.UpdateHouseRulesAsync("room-2026-hr-1", "landlord-01", new UpdateHouseRulesRequestDto());
        await blankAct.Should().ThrowAsync<HouseRulesValidationException>();

        Func<Task> longAct = () => service.UpdateHouseRulesAsync("room-2026-hr-1", "landlord-01", new UpdateHouseRulesRequestDto
        {
            QuietHours = new string('a', HouseRulesService.MaxRuleLength + 1)
        });
        await longAct.Should().ThrowAsync<HouseRulesValidationException>();
    }

    [Fact]
    public async Task Controller_PutHouseRules_Returns401WithoutUserHeader_And200WithOwnerHeader()
    {
        var (service, _, _) = CreateSut();
        var controller = new HouseRulesController(service)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var unauthorizedResult = await controller.UpdateHouseRules("room-2026-hr-1", new UpdateHouseRulesRequestDto
        {
            QuietHours = "22:30 - 06:00"
        });
        (unauthorizedResult.Result as ObjectResult)?.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);

        controller.HttpContext.Request.Headers["X-User-Id"] = "landlord-01";
        var okResult = await controller.UpdateHouseRules("room-2026-hr-1", new UpdateHouseRulesRequestDto
        {
            QuietHours = "22:30 - 06:00"
        });
        var ok = okResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var payload = ok.Value.Should().BeOfType<HouseRulesResponseDto>().Subject;
        payload.Version.Should().Be(2);
    }
}
