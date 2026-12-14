using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;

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
        RoomStatus status, bool roomVerified, bool userAuthenticated, bool coordinatesVisible)
    {
        var landlordId = Guid.NewGuid();
        var room = new Room
        {
            Id = "room", Title = "Title", Description = "Description", Price = 2000000, Area = 25,
            Deposit = 1000000, Address = "Address", ThumbnailUrl = "photo", ImageUrls = ["photo"],
            RoomType = "private", Bedrooms = 1, Bathrooms = 2, Amenities = ["wifi"], HouseRules = ["quiet"],
            LandlordId = landlordId, LandlordPhone = "0123456789", Status = status, IsVerified = roomVerified,
            Latitude = 21, Longitude = 105, LastUpdatedDate = new DateTime(2026, 1, 1)
        };
        var result = new RoomDetailsMapper().ToDetails(room, userAuthenticated);
        var publiclyVisible = room.IsDisplayable;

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
            Assert.That(result.LandlordId, Is.EqualTo(publiclyVisible ? landlordId : (Guid?)null));
            Assert.That(result.LastUpdatedDate, Is.EqualTo(room.LastUpdatedDate));
            Assert.That(result.Status, Is.EqualTo(status.ToString()));
            Assert.That(result.IsVerified, Is.EqualTo(roomVerified));
            Assert.That(result.IsAvailable, Is.EqualTo(publiclyVisible));
            Assert.That(result.Address, Is.EqualTo(publiclyVisible ? room.Address : string.Empty));
            Assert.That(result.ThumbnailUrl, Is.EqualTo(publiclyVisible ? "photo" : null));
            Assert.That(result.ImageUrls, Is.EqualTo(publiclyVisible ? new[] { "photo" } : Array.Empty<string>()));
            Assert.That(result.Latitude, Is.EqualTo(coordinatesVisible ? 21d : (double?)null));
            Assert.That(result.Longitude, Is.EqualTo(coordinatesVisible ? 105d : (double?)null));
            Assert.That(result.LandlordPhone, Is.EqualTo(publiclyVisible
                ? (userAuthenticated ? room.LandlordPhone : "*** (Yêu cầu xác thực để xem)") : string.Empty));
            Assert.That(result.UnavailableMessage, Is.EqualTo(publiclyVisible ? null : "Phòng này hiện không khả dụng."));
        });
    }

    [Test]
    public void ToDetails_LegacyMissingCollectionsNullDepositAndInvalidLocationHaveSafeFallbacks()
    {
        var room = new Room
        {
            Deposit = null,
            ImageUrls = null!,
            Amenities = null!,
            HouseRules = null!,
            IsVerified = true,
            Latitude = 95,
            Longitude = 105
        };
        var result = new RoomDetailsMapper().ToDetails(room, true);
        Assert.Multiple(() =>
        {
            Assert.That(result.Deposit, Is.Null);
            Assert.That(result.FormattedDeposit, Is.Empty);
            Assert.That(result.ImageUrls, Is.Empty);
            Assert.That(result.Amenities, Is.Empty);
            Assert.That(result.HouseRules, Is.Empty);
            Assert.That(result.Latitude, Is.Null);
            Assert.That(result.Longitude, Is.Null);
            Assert.That(result.AvailableRoomCount, Is.Null);
            Assert.That(result.MaxOccupants, Is.Null);
            Assert.That(result.AvailableFrom, Is.Null);
            Assert.That(result.RentalFees, Is.Null);
            Assert.That(result.Facilities, Is.Null);
            Assert.That(result.ContactInformation, Is.Null);
        });
    }

    [Test]
    public void ToDetails_MapsAvailabilityMoveInDateFeesAmenitiesFacilitiesAndContactMasking()
    {
        var divisionCatalog = new StubDivisionCatalog();
        var mapper = new RoomDetailsMapper(divisionCatalog);
        var landlordId = Guid.NewGuid();
        var room = new Room
        {
            Id = "room-ext-01",
            Title = "Studio gần ICTU",
            Price = 2800000m,
            Deposit = 0m,
            Area = 28,
            Address = "10 Đường Z115, Phường Tân Thịnh, Tỉnh Thái Nguyên",
            Status = RoomStatus.Available,
            IsPublished = true,
            IsVerified = false,
            LandlordId = landlordId,
            Latitude = 21.5855,
            Longitude = 105.8075,
            AvailableRoomCount = 0,
            MaxOccupants = 2,
            AvailableFrom = new DateOnly(2027, 1, 15),
            Amenities = [AmenityCatalog.Codes.AirConditioner, AmenityCatalog.Codes.Wifi, AmenityCatalog.Codes.PrivateDoorLock],
            AdministrativeAddress = AdministrativeAddress.Create("19", "01840", "10 Đường Z115"),
            RentalFees = RentalFees.Create(
                electricityFee: UtilityFee.Create(UtilityFeeKind.Electricity, 3500m, FeeBillingType.PerKwh, "electricityFee"),
                waterFee: UtilityFee.Create(UtilityFeeKind.Water, 80000m, FeeBillingType.PerPersonPerMonth, "waterFee"),
                garbageFee: UtilityFee.Create(UtilityFeeKind.Garbage, null, FeeBillingType.Free, "garbageFee"),
                internetFee: UtilityFee.Create(UtilityFeeKind.Internet, 0m, FeeBillingType.IncludedInRent, "internetFee"),
                parkingFee: UtilityFee.Create(UtilityFeeKind.Parking, 50000m, FeeBillingType.PerVehiclePerMonth, "parkingFee"),
                otherFees: [AdditionalFee.Create("Vệ sinh chung", 30000m, FeeBillingType.PerRoomPerMonth)]),
            Facilities = RoomFacilities.Create(
                FacilityAccessType.Shared,
                FacilityAccessType.Private,
                FacilityAccessType.Private,
                FacilityAccessType.Shared),
            ContactInformation = ContactInformation.Create("Nguyễn Văn Chủ", "0912345678", "0912345678", LandlordType.Owner)
        };
        room.UpdateContactInformation(room.ContactInformation);

        var anonymousDto = mapper.ToDetails(room, isUserAuthenticated: false);
        var signedInDto = mapper.ToDetails(room, isUserAuthenticated: true);

        room.Status = RoomStatus.Rented;
        var unavailableDto = mapper.ToDetails(room, isUserAuthenticated: true);

        Assert.Multiple(() =>
        {
            Assert.That(anonymousDto.IsPublished, Is.True);
            Assert.That(anonymousDto.IsVerified, Is.False);
            Assert.That(anonymousDto.IsAvailable, Is.True);
            Assert.That(anonymousDto.LandlordId, Is.EqualTo(landlordId));
            Assert.That(anonymousDto.FormattedDeposit, Is.EqualTo("0 VNĐ"));
            Assert.That(anonymousDto.Latitude, Is.EqualTo(21.5855));
            Assert.That(anonymousDto.Longitude, Is.EqualTo(105.8075));
            Assert.That(anonymousDto.AvailableRoomCount, Is.Zero);
            Assert.That(anonymousDto.MaxOccupants, Is.EqualTo(2));
            Assert.That(anonymousDto.AvailableFrom, Is.EqualTo("2027-01-15"));
            Assert.That(anonymousDto.Amenities, Is.EqualTo(new[] { "aircon", "wifi", "private_door_lock" }));
            Assert.That(anonymousDto.Facilities!.BathroomType, Is.EqualTo("Private"));
            Assert.That(anonymousDto.Facilities.WashingMachineType, Is.EqualTo("Shared"));
            Assert.That(anonymousDto.RentalFees!.ElectricityFee!.Amount, Is.EqualTo(3500m));
            Assert.That(anonymousDto.RentalFees.ElectricityFee.BillingType, Is.EqualTo("PerKwh"));
            Assert.That(anonymousDto.RentalFees.GarbageFee!.Amount, Is.Null);
            Assert.That(anonymousDto.RentalFees.GarbageFee.BillingType, Is.EqualTo("Free"));
            Assert.That(anonymousDto.RentalFees.InternetFee!.BillingType, Is.EqualTo("IncludedInRent"));
            Assert.That(anonymousDto.RentalFees.OtherFees, Has.Count.EqualTo(1));
            Assert.That(anonymousDto.RentalFees.OtherFees[0].Name, Is.EqualTo("Vệ sinh chung"));
            Assert.That(anonymousDto.AdministrativeAddress!.ProvinceName, Is.EqualTo("Tỉnh Thái Nguyên"));
            Assert.That(anonymousDto.AdministrativeAddress.WardName, Is.EqualTo("Phường Tân Thịnh"));

            // Anonymous: contact name & landlord type visible, phone masked, Zalo hidden
            Assert.That(anonymousDto.LandlordPhone, Is.EqualTo("*** (Yêu cầu xác thực để xem)"));
            Assert.That(anonymousDto.ContactInformation!.ContactName, Is.EqualTo("Nguyễn Văn Chủ"));
            Assert.That(anonymousDto.ContactInformation.LandlordType, Is.EqualTo("Owner"));
            Assert.That(anonymousDto.ContactInformation.ContactPhone, Is.EqualTo("*** (Yêu cầu xác thực để xem)"));
            Assert.That(anonymousDto.ContactInformation.ContactZalo, Is.Null);

            // Signed-in: full phone & Zalo revealed
            Assert.That(signedInDto.LandlordPhone, Is.EqualTo("0912345678"));
            Assert.That(signedInDto.ContactInformation!.ContactPhone, Is.EqualTo("0912345678"));
            Assert.That(signedInDto.ContactInformation.ContactZalo, Is.EqualTo("0912345678"));

            // Unavailable: sensitive address, phone, Zalo, landlord identity, and coordinates hidden even for signed-in user
            Assert.That(unavailableDto.IsAvailable, Is.False);
            Assert.That(unavailableDto.Address, Is.Empty);
            Assert.That(unavailableDto.AdministrativeAddress, Is.Null);
            Assert.That(unavailableDto.Latitude, Is.Null);
            Assert.That(unavailableDto.Longitude, Is.Null);
            Assert.That(unavailableDto.LandlordId, Is.Null);
            Assert.That(unavailableDto.LandlordPhone, Is.Empty);
            Assert.That(unavailableDto.ContactInformation, Is.Null);
        });
    }

    [TestCase(false, false, false, ModerationStatus.Pending)]
    [TestCase(false, true, true, ModerationStatus.Pending)]
    [TestCase(false, true, false, ModerationStatus.Unpublished)]
    [TestCase(true, true, false, ModerationStatus.Rejected)]
    public void ToDetails_NonDisplayableAvailableRoom_HidesAddressPhotosCoordinatesAndContactDetails(
        bool isVerified,
        bool isPublished,
        bool requiresAdminApproval,
        ModerationStatus moderationStatus)
    {
        var mapper = new RoomDetailsMapper(new StubDivisionCatalog());
        var contact = ContactInformation.Create("Nguyễn Văn Chủ", "0912345678", "0912345678", LandlordType.Owner);
        var room = new Room
        {
            Id = "room-non-public",
            Title = "Phòng chưa công khai",
            Price = 2500000m,
            Area = 24,
            Address = "99 Đường Z115, Phường Tân Thịnh, Tỉnh Thái Nguyên",
            AdministrativeAddress = AdministrativeAddress.Create("19", "01840", "99 Đường Z115"),
            ThumbnailUrl = "https://cdn.example.test/thumb.jpg",
            CoverImageId = "photo-cover",
            ImageUrls = ["https://cdn.example.test/1.jpg", "https://cdn.example.test/2.jpg"],
            Latitude = 21.5855,
            Longitude = 105.8075,
            LandlordId = Guid.NewGuid(),
            Status = RoomStatus.Available,
            IsVerified = isVerified,
            IsPublished = isPublished,
            RequiresAdminApproval = requiresAdminApproval,
            ModerationStatus = moderationStatus
        };
        room.UpdateContactInformation(contact);

        Assert.That(room.IsDisplayable, Is.False);

        var result = mapper.ToDetails(room, isUserAuthenticated: true);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsAvailable, Is.False);
            Assert.That(result.UnavailableMessage, Is.EqualTo("Phòng này hiện không khả dụng."));
            Assert.That(result.Address, Is.Empty);
            Assert.That(result.AdministrativeAddress, Is.Null);
            Assert.That(result.Latitude, Is.Null);
            Assert.That(result.Longitude, Is.Null);
            Assert.That(result.LandlordId, Is.Null);
            Assert.That(result.LandlordPhone, Is.Empty);
            Assert.That(result.ContactInformation, Is.Null);
            Assert.That(result.ThumbnailUrl, Is.Null);
            Assert.That(result.CoverImageId, Is.Null);
            Assert.That(result.CoverImageUrl, Is.Null);
            Assert.That(result.ImageUrls, Is.Empty);
            Assert.That(result.Images, Is.Empty);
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

    private sealed class StubDivisionCatalog : IAdministrativeDivisionCatalog
    {
        public string DatasetVersion => "2025.1";
        public DateOnly EffectiveDate => new(2025, 7, 1);
        public bool ProvinceExists(string? provinceCode) => provinceCode == "19";

        public bool TryGetProvince(string? provinceCode, out AdministrativeProvinceInfo province)
        {
            if (provinceCode == "19")
            {
                province = new AdministrativeProvinceInfo("19", "Tỉnh Thái Nguyên");
                return true;
            }

            province = null!;
            return false;
        }

        public bool TryGetWard(string? wardCode, out AdministrativeWardInfo ward)
        {
            if (wardCode == "01840")
            {
                ward = new AdministrativeWardInfo("01840", "Phường Tân Thịnh", "19");
                return true;
            }

            ward = null!;
            return false;
        }

        public bool TryResolve(string? provinceCode, string? wardCode, out AdministrativeDivisionInfo division)
        {
            if (provinceCode == "19" && wardCode == "01840")
            {
                division = new AdministrativeDivisionInfo("19", "Tỉnh Thái Nguyên", "01840", "Phường Tân Thịnh");
                return true;
            }

            division = null!;
            return false;
        }
    }
}
