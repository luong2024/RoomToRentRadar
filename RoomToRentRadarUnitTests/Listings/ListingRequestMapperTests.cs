using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Services.Listings.Core;

namespace RoomToRentRadarUnitTests.Listings;

[TestFixture]
public sealed class ListingRequestMapperTests
{
    [Test]
    public void Map_ValidForm_MapsEveryContractField()
    {
        var form = CreateValidForm();
        form.Amenities = [Amenity.Wifi, Amenity.Bed];
        form.SafetyFeatures = [SafetyFeature.Cctv];
        form.MaxOccupants = 3;
        form.AvailableFrom = new DateOnly(2026, 12, 20);

        var request = ListingRequestMapper.Map(form, [new PhotoSelection("photo-1", PhotoKind.Standard, true)]);

        Assert.That(request.Title, Is.EqualTo("Phòng sạch gần ICTU"));
        Assert.That(request.Description, Is.EqualTo("Có ban công và chỗ để xe."));
        Assert.That(request.RoomType, Is.EqualTo(RoomType.BoardingRoom));
        Assert.That(request.MonthlyRentVnd, Is.EqualTo(2_500_000));
        Assert.That(request.DepositVnd, Is.EqualTo(2_500_000));
        Assert.That(request.AreaM2, Is.EqualTo(25));
        Assert.That(request.MaxOccupants, Is.EqualTo(3));
        Assert.That(request.Furnishing, Is.EqualTo(Furnishing.Basic));
        Assert.That(request.AvailableFrom, Is.EqualTo(new DateOnly(2026, 12, 20)));
        Assert.That(request.Address.AddressLine, Is.EqualTo("12 Chu Văn An"));
        Assert.That(request.Address.Ward, Is.EqualTo("Tân Thịnh"));
        Assert.That(request.Address.District, Is.EqualTo("TP. Thái Nguyên"));
        Assert.That(request.Address.ProvinceId, Is.Null);
        Assert.That(request.Address.ProvinceName, Is.Null);
        Assert.That(request.Address.WardId, Is.Null);
        Assert.That(request.Address.WardName, Is.Null);
        Assert.That(request.Address.HamletId, Is.Null);
        Assert.That(request.Address.HamletName, Is.Null);
        Assert.That(request.Address.StreetName, Is.Null);
        Assert.That(request.Location.Latitude, Is.EqualTo(21.5851));
        Assert.That(request.Location.Longitude, Is.EqualTo(105.8066));
        Assert.That(request.Amenities, Is.EqualTo(new[] { Amenity.Wifi, Amenity.Bed }));
        Assert.That(request.SafetyFeatures, Is.EqualTo(new[] { SafetyFeature.Cctv }));
        Assert.That(request.PhotoIds, Is.EqualTo(new[] { "photo-1" }));
        Assert.That(request.HouseRules, Is.Null);
    }

    [Test]
    public void RequestShape_OnlyWhitelistedContractProperties()
    {
        var expected = new[]
        {
            "Title", "Description", "RoomType", "MonthlyRentVnd", "DepositVnd", "AreaM2", "MaxOccupants",
            "Furnishing", "AvailableFrom", "Address", "Location", "Utilities", "Amenities", "SafetyFeatures",
            "PhotoIds", "HouseRules"
        };

        var actual = typeof(UpsertListingRequest).GetProperties().Select(property => property.Name).ToArray();

        Assert.That(actual, Is.EquivalentTo(expected));
        Assert.That(actual, Does.Not.Contain("Status"));
        Assert.That(actual, Does.Not.Contain("IsVerified"));
        Assert.That(actual, Does.Not.Contain("LandlordId"));
        Assert.That(actual, Does.Not.Contain("CreatedAtUtc"));
    }

    [Test]
    public void Map_TrimsStrings_AndEmptiesOptionalTextToNull()
    {
        var form = CreateValidForm();
        form.TitleText = "   Phòng sạch gần ICTU   ";
        form.DescriptionText = "   ";
        form.AddressLine = "  12 Chu Văn An  ";
        form.Ward = "  Tân Thịnh ";
        form.District = "  TP. Thái Nguyên  ";
        form.OtherFeesNote = "   ";

        var request = ListingRequestMapper.Map(form, [CreateCoverSelection()]);

        Assert.That(request.Title, Is.EqualTo("Phòng sạch gần ICTU"));
        Assert.That(request.Description, Is.Null);
        Assert.That(request.Address.AddressLine, Is.EqualTo("12 Chu Văn An"));
        Assert.That(request.Address.Ward, Is.EqualTo("Tân Thịnh"));
        Assert.That(request.Address.District, Is.EqualTo("TP. Thái Nguyên"));
    }

    [Test]
    public void Map_EmptyDistrict_UsesDefaultDistrict()
    {
        var form = CreateValidForm();
        form.District = "   ";

        var request = ListingRequestMapper.Map(form, [CreateCoverSelection()]);

        Assert.That(request.Address.District, Is.EqualTo("TP. Thái Nguyên"));
    }

    [Test]
    public void Map_CatalogAddress_SendsIdsAndCanonicalNames()
    {
        var form = CreateValidForm();
        form.ProvinceId = "19";
        form.ProvinceName = "Thái Nguyên";
        form.WardId = "W1";
        form.WardName = "Tân Thịnh";
        form.HamletId = "H1";
        form.HamletName = "Ngõ 5";

        var request = ListingRequestMapper.Map(form, [CreateCoverSelection()]);

        Assert.Multiple(() =>
        {
            Assert.That(request.Address.ProvinceId, Is.EqualTo("19"));
            Assert.That(request.Address.ProvinceName, Is.EqualTo("Thái Nguyên"));
            Assert.That(request.Address.WardId, Is.EqualTo("W1"));
            Assert.That(request.Address.WardName, Is.EqualTo("Tân Thịnh"));
            Assert.That(request.Address.HamletId, Is.EqualTo("H1"));
            Assert.That(request.Address.HamletName, Is.EqualTo("Ngõ 5"));
            Assert.That(request.Address.Ward, Is.EqualTo("Tân Thịnh"));
            Assert.That(request.Address.District, Is.EqualTo("Thái Nguyên"));
            Assert.That(request.Address.StreetName, Is.Null);
        });
    }

    [Test]
    public void Map_BlankCatalogFields_FallBackToLegacyText()
    {
        var form = CreateValidForm();
        form.ProvinceId = "  ";
        form.ProvinceName = string.Empty;
        form.WardId = "  ";
        form.WardName = "   ";
        form.HamletId = string.Empty;
        form.HamletName = "  ";

        var request = ListingRequestMapper.Map(form, [CreateCoverSelection()]);

        Assert.Multiple(() =>
        {
            Assert.That(request.Address.ProvinceId, Is.Null);
            Assert.That(request.Address.ProvinceName, Is.Null);
            Assert.That(request.Address.WardId, Is.Null);
            Assert.That(request.Address.WardName, Is.Null);
            Assert.That(request.Address.HamletId, Is.Null);
            Assert.That(request.Address.HamletName, Is.Null);
            Assert.That(request.Address.Ward, Is.EqualTo("Tân Thịnh"));
            Assert.That(request.Address.District, Is.EqualTo("TP. Thái Nguyên"));
            Assert.That(request.Address.StreetName, Is.Null);
        });
    }

    [Test]
    public void Map_DefaultFurnishing_IsUnfurnished()
    {
        var form = CreateValidForm();
        form.Furnishing = default;

        var request = ListingRequestMapper.Map(form, [CreateCoverSelection()]);

        Assert.That(request.Furnishing, Is.EqualTo(Furnishing.Unfurnished));
        Assert.That((int)request.Furnishing, Is.EqualTo(1));
    }

    [TestCase(Furnishing.Unfurnished)]
    [TestCase(Furnishing.Basic)]
    [TestCase(Furnishing.Full)]
    public void Map_DefinedFurnishing_IsPreserved(Furnishing furnishing)
    {
        var form = CreateValidForm();
        form.Furnishing = furnishing;

        Assert.That(ListingRequestMapper.Map(form, [CreateCoverSelection()]).Furnishing, Is.EqualTo(furnishing));
    }

    [Test]
    public void Map_AllUtilityInputsEmpty_ReturnsNullUtilities()
    {
        var form = CreateValidForm();
        form.ElectricityPriceVndPerKwh = null;
        form.WaterPriceVnd = null;
        form.InternetFeeVnd = null;
        form.ParkingFeeVnd = null;
        form.OtherFeesNote = "  ";
        form.WaterPriceUnit = WaterPriceUnit.Included;

        Assert.That(ListingRequestMapper.Map(form, [CreateCoverSelection()]).Utilities, Is.Null);
    }

    [Test]
    public void Map_ElectricityOnly_ReturnsUtilitiesWithIncludedWater()
    {
        var form = CreateValidForm();
        form.WaterPriceVnd = null;
        form.InternetFeeVnd = null;
        form.ParkingFeeVnd = null;
        form.OtherFeesNote = string.Empty;
        form.WaterPriceUnit = WaterPriceUnit.Included;

        var utilities = ListingRequestMapper.Map(form, [CreateCoverSelection()]).Utilities;

        Assert.That(utilities, Is.Not.Null);
        Assert.That(utilities!.ElectricityPriceVndPerKwh, Is.EqualTo(3_500));
        Assert.That(utilities.WaterPriceVnd, Is.Null);
        Assert.That(utilities.WaterPriceUnit, Is.EqualTo(WaterPriceUnit.Included));
    }

    [Test]
    public void Map_WaterPerPerson_IsPreserved()
    {
        var form = CreateValidForm();
        form.WaterPriceUnit = WaterPriceUnit.PerPerson;
        form.WaterPriceVnd = 30_000;

        var utilities = ListingRequestMapper.Map(form, [CreateCoverSelection()]).Utilities;

        Assert.That(utilities!.WaterPriceUnit, Is.EqualTo(WaterPriceUnit.PerPerson));
        Assert.That(utilities.WaterPriceVnd, Is.EqualTo(30_000));
    }

    [Test]
    public void Map_WaterAtZero_UsesIncludedUnit()
    {
        var form = CreateValidForm();
        form.WaterPriceVnd = 0;
        form.WaterPriceUnit = WaterPriceUnit.PerCubicMeter;

        var utilities = ListingRequestMapper.Map(form, [CreateCoverSelection()]).Utilities;

        Assert.That(utilities!.WaterPriceUnit, Is.EqualTo(WaterPriceUnit.Included));
    }

    [Test]
    public void Map_WaterPriceWithIncludedUnit_NeverSendsZeroUnit()
    {
        var form = CreateValidForm();
        form.WaterPriceVnd = 5_000;
        form.WaterPriceUnit = WaterPriceUnit.Included;

        var utilities = ListingRequestMapper.Map(form, [CreateCoverSelection()]).Utilities;

        Assert.That(utilities!.WaterPriceUnit, Is.EqualTo(WaterPriceUnit.Included));
        Assert.That((int)utilities.WaterPriceUnit, Is.Not.EqualTo(0));
    }

    [Test]
    public void Map_EmptyAmenitiesAndSafety_ReturnsNullLists()
    {
        var form = CreateValidForm();

        var request = ListingRequestMapper.Map(form, [CreateCoverSelection()]);

        Assert.That(request.Amenities, Is.Null);
        Assert.That(request.SafetyFeatures, Is.Null);
    }

    [Test]
    public void Map_RemovesDuplicateAndUndefinedSelections()
    {
        var form = CreateValidForm();
        form.Amenities = [Amenity.Wifi, Amenity.Wifi, (Amenity)999];
        form.SafetyFeatures = [SafetyFeature.Cctv, SafetyFeature.Cctv];

        var request = ListingRequestMapper.Map(form, [CreateCoverSelection()]);

        Assert.That(request.Amenities, Is.EqualTo(new[] { Amenity.Wifi }));
        Assert.That(request.SafetyFeatures, Is.EqualTo(new[] { SafetyFeature.Cctv }));
    }

    [Test]
    public void Map_CoverPhotoMovesToFirstPosition()
    {
        var photos = new List<PhotoSelection>
        {
            new("photo-1", PhotoKind.Standard, false),
            new("photo-2", PhotoKind.Standard, true),
            new("photo-3", PhotoKind.Standard, false)
        };

        var request = ListingRequestMapper.Map(CreateValidForm(), photos);

        Assert.That(request.PhotoIds, Is.EqualTo(new[] { "photo-2", "photo-1", "photo-3" }));
    }

    [Test]
    public void Map_PanoramaIsNeverTheCover()
    {
        var photos = new List<PhotoSelection>
        {
            new("panorama-1", PhotoKind.Panorama, true),
            new("standard-1", PhotoKind.Standard, false)
        };

        var request = ListingRequestMapper.Map(CreateValidForm(), photos);

        Assert.That(request.PhotoIds, Is.EqualTo(new[] { "standard-1", "panorama-1" }));
    }

    [Test]
    public void Map_KeepsDisplayOrderAfterCover()
    {
        var photos = new List<PhotoSelection>
        {
            new("photo-1", PhotoKind.Standard, false),
            new("photo-2", PhotoKind.Standard, false),
            new("photo-3", PhotoKind.Standard, true),
            new("photo-4", PhotoKind.Panorama, false)
        };

        var request = ListingRequestMapper.Map(CreateValidForm(), photos);

        Assert.That(request.PhotoIds, Is.EqualTo(new[] { "photo-3", "photo-1", "photo-2", "photo-4" }));
    }

    [Test]
    public void Map_DuplicateAndBlankPhotoIds_AreRemoved()
    {
        var photos = new List<PhotoSelection>
        {
            new("photo-1", PhotoKind.Standard, true),
            new("photo-1", PhotoKind.Standard, false),
            new("  ", PhotoKind.Standard, false),
            new("photo-2", PhotoKind.Standard, false)
        };

        var request = ListingRequestMapper.Map(CreateValidForm(), photos);

        Assert.That(request.PhotoIds, Is.EqualTo(new[] { "photo-1", "photo-2" }));
    }

    [Test]
    public void Map_TrimsPhotoIds()
    {
        var photos = new List<PhotoSelection> { new("  photo-1  ", PhotoKind.Standard, true) };

        Assert.That(ListingRequestMapper.Map(CreateValidForm(), photos).PhotoIds, Is.EqualTo(new[] { "photo-1" }));
    }

    [Test]
    public void Map_UnvalidatedRoomType_Throws()
    {
        var form = CreateValidForm();
        form.RoomType = null;

        Assert.Throws<InvalidOperationException>(() => ListingRequestMapper.Map(form, [CreateCoverSelection()]));
    }

    private static ListingEditorFormState CreateValidForm() => new()
    {
        TitleText = "Phòng sạch gần ICTU",
        DescriptionText = "Có ban công và chỗ để xe.",
        RoomType = RoomType.BoardingRoom,
        Furnishing = Furnishing.Basic,
        MonthlyRentVnd = 2_500_000,
        DepositVnd = 2_500_000,
        AreaM2 = 25,
        AddressLine = "12 Chu Văn An",
        Ward = "Tân Thịnh",
        District = ListingEditorFormState.DefaultDistrict,
        Latitude = 21.5851,
        Longitude = 105.8066,
        HasConfirmedPin = true,
        ElectricityPriceVndPerKwh = 3_500,
        WaterPriceVnd = 25_000,
        WaterPriceUnit = WaterPriceUnit.PerCubicMeter,
        InternetFeeVnd = 100_000,
        ParkingFeeVnd = 50_000
    };

    private static PhotoSelection CreateCoverSelection() => new("photo-1", PhotoKind.Standard, true);
}
