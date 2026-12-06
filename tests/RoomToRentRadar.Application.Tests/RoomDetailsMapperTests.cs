using RoomToRentRadar.Application.UseCases;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Tests;

public class RoomDetailsMapperTests
{
    [TestCase(RoomStatus.Available, true, true, true)]
    [TestCase(RoomStatus.Available, true, false, true)]
    [TestCase(RoomStatus.Available, false, true, false)]
    [TestCase(RoomStatus.Rented, true, true, false)]
    [TestCase(RoomStatus.Pending, false, false, false)]
    [TestCase(RoomStatus.UnderMaintenance, true, true, false)]
    public void ToDetails_PreservesAvailabilityAndVerificationVisibility(
        RoomStatus status, bool roomVerified, bool userVerified, bool coordinatesVisible)
    {
        var room = new Room
        {
            Id = "room", Title = "Title", Description = "Description", Price = 2000000, Area = 25,
            Deposit = 1000000, Address = "Address", ThumbnailUrl = "photo", ImageUrls = ["photo"],
            RoomType = "private", Bedrooms = 1, Bathrooms = 2, Amenities = ["wifi"], HouseRules = ["quiet"],
            LandlordPhone = "0123456789", Status = status, IsVerified = roomVerified,
            Latitude = 21, Longitude = 105, LastUpdatedDate = new DateTime(2026, 1, 1)
        };
        var result = new RoomDetailsMapper().ToDetails(room, userVerified);
        var available = status == RoomStatus.Available;

        Assert.Multiple(() =>
        {
            Assert.That(result.Id, Is.EqualTo(room.Id));
            Assert.That(result.Title, Is.EqualTo(room.Title));
            Assert.That(result.Description, Is.EqualTo(room.Description));
            Assert.That(result.Price, Is.EqualTo(room.Price));
            Assert.That(result.FormattedPrice, Is.EqualTo($"{room.Price:N0} VNĐ"));
            Assert.That(result.Deposit, Is.EqualTo(room.Deposit));
            Assert.That(result.FormattedDeposit, Is.EqualTo($"{room.Deposit:N0} VNĐ"));
            Assert.That(result.Area, Is.EqualTo(room.Area));
            Assert.That(result.FormattedArea, Is.EqualTo($"{room.Area} m²"));
            Assert.That(result.RoomType, Is.EqualTo(room.RoomType));
            Assert.That(result.Bedrooms, Is.EqualTo(1));
            Assert.That(result.Bathrooms, Is.EqualTo(2));
            Assert.That(result.Amenities, Is.EqualTo(room.Amenities));
            Assert.That(result.HouseRules, Is.EqualTo(room.HouseRules));
            Assert.That(result.LastUpdatedDate, Is.EqualTo(room.LastUpdatedDate));
            Assert.That(result.Status, Is.EqualTo(status.ToString()));
            Assert.That(result.IsVerified, Is.EqualTo(roomVerified));
            Assert.That(result.IsAvailable, Is.EqualTo(available));
            Assert.That(result.Address, Is.EqualTo(available ? room.Address : string.Empty));
            Assert.That(result.ThumbnailUrl, Is.EqualTo(available ? "photo" : null));
            Assert.That(result.ImageUrls, Is.EqualTo(available ? new[] { "photo" } : Array.Empty<string>()));
            Assert.That(result.Latitude, Is.EqualTo(coordinatesVisible ? 21d : (double?)null));
            Assert.That(result.Longitude, Is.EqualTo(coordinatesVisible ? 105d : (double?)null));
            Assert.That(result.LandlordPhone, Is.EqualTo(available
                ? (userVerified ? room.LandlordPhone : "*** (Yêu cầu xác thực để xem)") : string.Empty));
            Assert.That(result.UnavailableMessage, Is.EqualTo(available ? null : "Phòng này hiện không khả dụng."));
        });
    }

    [Test]
    public void ToDetails_LegacyMissingCollectionsAndInvalidLocationHaveSafeFallbacks()
    {
        var room = new Room { ImageUrls = null!, Amenities = null!, HouseRules = null!, IsVerified = true, Latitude = 95, Longitude = 105 };
        var result = new RoomDetailsMapper().ToDetails(room, true);
        Assert.Multiple(() =>
        {
            Assert.That(result.ImageUrls, Is.Empty);
            Assert.That(result.Amenities, Is.Empty);
            Assert.That(result.HouseRules, Is.Empty);
            Assert.That(result.Latitude, Is.Null);
            Assert.That(result.Longitude, Is.Null);
        });
    }

    [Test]
    public void ToSimilarRoom_MapsSummaryWithoutApplyingDetailMasking()
    {
        var room = new Room { Id = "other", Title = "Title", Price = 1234, Area = 12.5, Address = "Address", ThumbnailUrl = "photo", RoomType = "shared", IsVerified = true };
        var result = new RoomDetailsMapper().ToSimilarRoom(room);
        Assert.Multiple(() =>
        {
            Assert.That(result.Id, Is.EqualTo(room.Id));
            Assert.That(result.Title, Is.EqualTo(room.Title));
            Assert.That(result.Price, Is.EqualTo(room.Price));
            Assert.That(result.FormattedPrice, Is.EqualTo($"{room.Price:N0} VNĐ"));
            Assert.That(result.Area, Is.EqualTo(room.Area));
            Assert.That(result.FormattedArea, Is.EqualTo($"{room.Area} m²"));
            Assert.That(result.Address, Is.EqualTo(room.Address));
            Assert.That(result.ThumbnailUrl, Is.EqualTo(room.ThumbnailUrl));
            Assert.That(result.RoomType, Is.EqualTo(room.RoomType));
            Assert.That(result.IsVerified, Is.True);
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" ")]
    public void QueryValidator_RejectsEmptyIdWithExistingParameterName(string? id)
    {
        var error = Assert.Throws<ArgumentException>(() => new RoomDetailsQueryValidator().Validate(id!));
        Assert.That(error!.ParamName, Is.EqualTo("roomId"));
        Assert.That(error.Message, Does.StartWith("Mã phòng không được để trống."));
    }
}
