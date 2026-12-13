using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Controllers;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Api.Repositories;
using RoomToRentRadar.Api.Services;
using RoomToRentRadar.Api.Services.Recommendations;
using RoomToRentRadar.Shared.Dtos;
using Xunit;

namespace RoomToRentRadarUnitTests;

/// <summary>US13 / T13.2 — gợi ý phòng theo hồ sơ giá/khoảng cách của danh sách đã lưu.</summary>
public sealed class FavouriteRecommendationServiceTests
{
    private const string UserId = "student-01";

    private static ListingDocument Listing(
        string id,
        decimal rent,
        double distance,
        string roomType = "Studio",
        string status = ListingAvailabilityStatus.Available,
        bool verified = true,
        string campusId = CampusIds.IctuMain) => new()
        {
            Id = id,
            CampusId = campusId,
            Title = $"Phòng {id}",
            Rent = rent,
            DistanceMeters = distance,
            RoomType = roomType,
            Status = status,
            IsVerified = verified
        };

    /// <summary>
    /// Đã lưu: saved-a (1,8tr, 400 m) và saved-b (2,0tr, 600 m), đều Studio
    /// =&gt; hồ sơ: giá 1.530.000–2.300.000, trung bình 1.900.000, tối đa 750 m, loại Studio.
    /// </summary>
    private static List<ListingDocument> Catalog() =>
    [
        Listing("saved-a", 1_800_000m, 400),
        Listing("saved-b", 2_000_000m, 600),
        Listing("c1-best", 1_900_000m, 500),
        Listing("c2-cheap-far", 1_600_000m, 700, roomType: "Khép kín"),
        Listing("c3-out-of-profile", 3_500_000m, 2000),
        Listing("c4-rented", 1_950_000m, 300, status: ListingAvailabilityStatus.Rented),
        Listing("c5-unverified", 1_850_000m, 350, verified: false),
        Listing("c6-other-campus", 1_900_000m, 200, campusId: CampusIds.TnuCenter),
        Listing("c7-in-budget-far", 2_200_000m, 1200)
    ];

    private static async Task<FavouriteRecommendationService> CreateSutAsync(
        IEnumerable<ListingDocument> listings,
        params (string ListingId, decimal SavedRent)[] favourites)
    {
        var favouriteRepo = new InMemoryFavouriteRepository();
        if (favourites.Length > 0)
        {
            await favouriteRepo.SaveAsync(new UserFavouritesDocument
            {
                Id = $"fav-{UserId}",
                UserId = UserId,
                Items = favourites
                    .Select(f => new FavouriteRecord { ListingId = f.ListingId, SavedRent = f.SavedRent })
                    .ToList()
            });
        }

        return new FavouriteRecommendationService(favouriteRepo, new InMemoryListingRepository(listings));
    }

    private static Task<FavouriteRecommendationService> CreateSutWithSavedAsync() =>
        CreateSutAsync(Catalog(), ("saved-a", 1_800_000m), ("saved-b", 2_000_000m));

    [Fact]
    public async Task WithFavourites_BuildsProfileFromSavedRentsDistancesAndRoomTypes()
    {
        var service = await CreateSutWithSavedAsync();

        var result = await service.GetRecommendationsAsync(UserId);

        result.BasedOnFavourites.Should().BeTrue();
        result.SavedCount.Should().Be(2);
        result.Profile.Should().NotBeNull();
        result.Profile!.CampusId.Should().Be(CampusIds.IctuMain);
        result.Profile.MinRent.Should().Be(1_530_000m);
        result.Profile.MaxRent.Should().Be(2_300_000m);
        result.Profile.TargetRent.Should().Be(1_900_000m);
        result.Profile.MaxDistanceMeters.Should().Be(750);
        result.Profile.RoomTypes.Should().Equal("Studio");
    }

    [Fact]
    public async Task WithFavourites_ReturnsOnlyPublicUnsavedRoomsOfSameCampus_RankedByProfileMatch()
    {
        var service = await CreateSutWithSavedAsync();

        var result = await service.GetRecommendationsAsync(UserId);

        result.Items.Select(i => i.Listing.Id)
            .Should().Equal("c1-best", "c7-in-budget-far", "c2-cheap-far", "c3-out-of-profile");
        result.Items.Should().OnlyContain(i => i.Listing.IsVerified && i.Listing.Status == ListingAvailabilityStatus.Available);
        result.Items.Select(i => i.Listing.Id).Should().NotContain(["saved-a", "saved-b", "c4-rented", "c5-unverified", "c6-other-campus"]);
        result.Items.Select(i => i.MatchScore).Take(3).Should().BeInDescendingOrder();
    }

    [Fact]
    public async Task BestMatch_HasHighScoreAndExplainsPriceDistanceAndRoomType()
    {
        var service = await CreateSutWithSavedAsync();

        var best = (await service.GetRecommendationsAsync(UserId)).Items[0];

        best.MatchesProfile.Should().BeTrue();
        best.MatchScore.Should().BeApproximately(88.3, 0.1);
        best.Reasons.Should().HaveCount(3);
        best.Reasons[0].Should().Contain("1.900.000 đ");
        best.Reasons[1].Should().Contain("500 m");
        best.Reasons[2].Should().Contain("Studio");
    }

    [Fact]
    public async Task RoomOutsideBothPriceAndDistanceRange_IsRankedLastAndNotMarkedAsMatch()
    {
        var service = await CreateSutWithSavedAsync();

        var last = (await service.GetRecommendationsAsync(UserId)).Items[^1];

        last.Listing.Id.Should().Be("c3-out-of-profile");
        last.MatchesProfile.Should().BeFalse();
    }

    [Theory]
    [InlineData(null, 4)]
    [InlineData(10, 4)]
    [InlineData(3, 3)]
    [InlineData(1, 2)]
    [InlineData(-5, 2)]
    public async Task Limit_IsClampedBetweenTwoAndFour(int? requested, int expectedCount)
    {
        var service = await CreateSutWithSavedAsync();

        var result = await service.GetRecommendationsAsync(UserId, requested);

        result.Items.Should().HaveCount(expectedCount);
    }

    [Fact]
    public async Task NoFavourites_FallsBackToNearestPublicRoomsOnDefaultCampus()
    {
        var service = await CreateSutAsync(Catalog());

        var result = await service.GetRecommendationsAsync(UserId);

        result.BasedOnFavourites.Should().BeFalse();
        result.Profile.Should().BeNull();
        result.SavedCount.Should().Be(0);
        result.Items.Select(i => i.Listing.Id)
            .Should().Equal("saved-a", "c1-best", "saved-b", "c2-cheap-far");
        result.Items.Should().OnlyContain(i => i.Reasons.Single().StartsWith("Gần trường"));
    }

    [Fact]
    public async Task FavouritesPointingToDeletedListings_AreIgnored()
    {
        var service = await CreateSutAsync(Catalog(), ("deleted-room", 1_500_000m));

        var result = await service.GetRecommendationsAsync(UserId);

        result.BasedOnFavourites.Should().BeFalse();
        result.Items.Should().NotBeEmpty();
    }

    [Fact]
    public async Task CampusOverride_RecommendsFromRequestedCampusOnly()
    {
        var service = await CreateSutWithSavedAsync();

        var result = await service.GetRecommendationsAsync(UserId, campusId: CampusIds.TnuCenter);

        result.Profile!.CampusId.Should().Be(CampusIds.TnuCenter);
        result.Items.Select(i => i.Listing.Id).Should().Equal("c6-other-campus");
    }

    [Fact]
    public async Task SavedRentZero_FallsBackToCurrentListingRent()
    {
        var service = await CreateSutAsync(Catalog(), ("saved-a", 0m));

        var result = await service.GetRecommendationsAsync(UserId);

        result.Profile!.TargetRent.Should().Be(1_800_000m);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BlankUserId_ThrowsValidationException(string userId)
    {
        var service = await CreateSutAsync(Catalog());

        var act = () => service.GetRecommendationsAsync(userId);

        await act.Should().ThrowAsync<RequestValidationException>();
    }

    [Fact]
    public async Task Controller_WithoutUser_Returns401()
    {
        var controller = new FavouriteRecommendationsController(await CreateSutAsync(Catalog()))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

        var response = await controller.Get();

        response.Result.Should().BeOfType<ObjectResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }

    [Fact]
    public async Task Controller_WithUserHeader_Returns200WithRecommendations()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers[ControllerIdentityHelper.UserIdHeader] = UserId;
        var controller = new FavouriteRecommendationsController(await CreateSutWithSavedAsync())
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext }
        };

        var response = await controller.Get(limit: 2);

        var body = response.Result.Should().BeOfType<OkObjectResult>()
            .Which.Value.Should().BeOfType<FavouriteRecommendationsResponse>().Subject;
        body.UserId.Should().Be(UserId);
        body.Items.Should().HaveCount(2);
    }
}
