using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Services.Listings.Core;

namespace RoomToRentRadarUnitTests.Listings;

[TestFixture]
public sealed class ListingFormValidatorTests
{
    private static readonly DateTime UtcNow = new(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);

    [Test]
    public void ValidateDetailsStep_ValidForm_IsValid()
    {
        var result = ListingFormValidator.ValidateDetailsStep(CreateValidForm());

        Assert.That(result.IsValid, Is.True);
    }

    [TestCase(9, false)]
    [TestCase(10, true)]
    [TestCase(100, true)]
    [TestCase(101, false)]
    public void ValidateDetailsStep_TitleBoundaries(int length, bool expectedValid)
    {
        var form = CreateValidForm();
        form.TitleText = new string('a', length);

        var result = ListingFormValidator.ValidateDetailsStep(form);

        Assert.That(result.IsValid, Is.EqualTo(expectedValid));
        if (!expectedValid)
        {
            Assert.That(result.GetError(ListingFormFields.Title), Is.EqualTo("ListingEditor_Err_Title"));
        }
    }

    [Test]
    public void ValidateDetailsStep_TitleWhitespaceOnly_IsInvalid()
    {
        var form = CreateValidForm();
        form.TitleText = "          ";

        Assert.That(ListingFormValidator.ValidateDetailsStep(form).GetError(ListingFormFields.Title), Is.EqualTo("ListingEditor_Err_Title"));
    }

    [Test]
    public void ValidateDetailsStep_MissingRoomType_IsInvalid()
    {
        var form = CreateValidForm();
        form.RoomType = null;

        Assert.That(ListingFormValidator.ValidateDetailsStep(form).GetError(ListingFormFields.RoomType), Is.EqualTo("ListingEditor_Err_RoomType"));
    }

    [TestCase(99_999, false)]
    [TestCase(100_000, true)]
    [TestCase(50_000_000, true)]
    [TestCase(50_000_001, false)]
    public void ValidateDetailsStep_RentBoundaries(long rent, bool expectedValid)
    {
        var form = CreateValidForm();
        form.MonthlyRentVnd = rent;
        form.DepositVnd = 0;

        var result = ListingFormValidator.ValidateDetailsStep(form);

        Assert.That(result.IsValid, Is.EqualTo(expectedValid));
        if (!expectedValid)
        {
            Assert.That(result.GetError(ListingFormFields.MonthlyRentVnd), Is.EqualTo("ListingEditor_Err_Rent"));
        }
    }

    [Test]
    public void ValidateDetailsStep_MissingRent_IsInvalid()
    {
        var form = CreateValidForm();
        form.MonthlyRentVnd = null;

        Assert.That(ListingFormValidator.ValidateDetailsStep(form).GetError(ListingFormFields.MonthlyRentVnd), Is.EqualTo("ListingEditor_Err_Rent"));
    }

    [Test]
    public void ValidateDetailsStep_DepositZero_IsValid()
    {
        var form = CreateValidForm();
        form.DepositVnd = 0;

        Assert.That(ListingFormValidator.ValidateDetailsStep(form).IsValid, Is.True);
    }

    [Test]
    public void ValidateDetailsStep_DepositAtThreeTimesRent_IsValid()
    {
        var form = CreateValidForm();
        form.DepositVnd = 3 * form.MonthlyRentVnd!.Value;

        Assert.That(ListingFormValidator.ValidateDetailsStep(form).IsValid, Is.True);
    }

    [Test]
    public void ValidateDetailsStep_DepositAboveThreeTimesRent_IsInvalid()
    {
        var form = CreateValidForm();
        form.DepositVnd = 3 * form.MonthlyRentVnd!.Value + 1;

        Assert.That(ListingFormValidator.ValidateDetailsStep(form).GetError(ListingFormFields.DepositVnd), Is.EqualTo("ListingEditor_Err_Deposit"));
    }

    [Test]
    public void ValidateDetailsStep_NegativeDeposit_IsInvalid()
    {
        var form = CreateValidForm();
        form.DepositVnd = -1;

        Assert.That(ListingFormValidator.ValidateDetailsStep(form).GetError(ListingFormFields.DepositVnd), Is.EqualTo("ListingEditor_Err_Deposit"));
    }

    [TestCase(4.99, false)]
    [TestCase(5.0, true)]
    [TestCase(200.0, true)]
    [TestCase(200.01, false)]
    public void ValidateDetailsStep_AreaBoundaries(double area, bool expectedValid)
    {
        var form = CreateValidForm();
        form.AreaM2 = area;

        var result = ListingFormValidator.ValidateDetailsStep(form);

        Assert.That(result.IsValid, Is.EqualTo(expectedValid));
        if (!expectedValid)
        {
            Assert.That(result.GetError(ListingFormFields.AreaM2), Is.EqualTo("ListingEditor_Err_Area"));
        }
    }

    [Test]
    public void ValidateDetailsStep_NaNOrInfinityArea_IsInvalid()
    {
        var nanForm = CreateValidForm();
        nanForm.AreaM2 = double.NaN;
        var infinityForm = CreateValidForm();
        infinityForm.AreaM2 = double.PositiveInfinity;

        Assert.That(ListingFormValidator.ValidateDetailsStep(nanForm).GetError(ListingFormFields.AreaM2), Is.EqualTo("ListingEditor_Err_Area"));
        Assert.That(ListingFormValidator.ValidateDetailsStep(infinityForm).GetError(ListingFormFields.AreaM2), Is.EqualTo("ListingEditor_Err_Area"));
    }

    [TestCase(null, true)]
    [TestCase(1, true)]
    [TestCase(10, true)]
    [TestCase(0, false)]
    [TestCase(11, false)]
    public void ValidateDetailsStep_OccupantBoundaries(int? occupants, bool expectedValid)
    {
        var form = CreateValidForm();
        form.MaxOccupants = occupants;

        Assert.That(ListingFormValidator.ValidateDetailsStep(form).IsValid, Is.EqualTo(expectedValid));
    }

    [TestCase(2000, true)]
    [TestCase(2001, false)]
    public void ValidateDetailsStep_DescriptionBoundaries(int length, bool expectedValid)
    {
        var form = CreateValidForm();
        form.DescriptionText = new string('a', length);

        Assert.That(ListingFormValidator.ValidateDetailsStep(form).IsValid, Is.EqualTo(expectedValid));
    }

    [Test]
    public void ValidateLocationStep_ValidForm_IsValid()
    {
        Assert.That(ListingFormValidator.ValidateLocationStep(CreateValidForm()).IsValid, Is.True);
    }

    [TestCase("")]
    [TestCase("   ")]
    public void ValidateLocationStep_EmptyAddress_IsInvalid(string address)
    {
        var form = CreateValidForm();
        form.AddressLine = address;

        Assert.That(ListingFormValidator.ValidateLocationStep(form).GetError(ListingFormFields.AddressLine), Is.EqualTo("ListingEditor_Err_Address"));
    }

    [Test]
    public void ValidateLocationStep_AddressAtMaxLength_IsValid()
    {
        var form = CreateValidForm();
        form.AddressLine = new string('a', 200);

        Assert.That(ListingFormValidator.ValidateLocationStep(form).IsValid, Is.True);
    }

    [Test]
    public void ValidateLocationStep_AddressTooLong_IsInvalid()
    {
        var form = CreateValidForm();
        form.AddressLine = new string('a', 201);

        Assert.That(ListingFormValidator.ValidateLocationStep(form).GetError(ListingFormFields.AddressLine), Is.EqualTo("ListingEditor_Err_Address"));
    }

    [Test]
    public void ValidateLocationStep_MissingProvinceId_IsProvinceError()
    {
        var form = CreateValidForm();
        form.ProvinceId = null;

        Assert.That(ListingFormValidator.ValidateLocationStep(form).GetError(ListingFormFields.ProvinceId), Is.EqualTo("ListingEditor_Err_Province"));
    }

    [Test]
    public void ValidateLocationStep_MissingWardId_IsWardSelectionError()
    {
        var form = CreateValidForm();
        form.WardId = "  ";

        Assert.That(ListingFormValidator.ValidateLocationStep(form).GetError(ListingFormFields.WardId), Is.EqualTo("ListingEditor_Err_WardSelection"));
    }

    [Test]
    public void ValidateLocationStep_EmptyHamletId_IsValid()
    {
        var form = CreateValidForm();
        form.HamletId = null;

        Assert.That(ListingFormValidator.ValidateLocationStep(form).IsValid, Is.True);
    }

    [Test]
    public void ValidateLocationStep_CatalogIdsWithEmptyLegacyWardAndDistrict_IsValid()
    {
        var form = CreateValidForm();
        form.Ward = string.Empty;
        form.District = string.Empty;

        Assert.That(ListingFormValidator.ValidateLocationStep(form).IsValid, Is.True);
    }

    [Test]
    public void ValidateLocationStep_UnconfirmedPin_IsPinMissing()
    {
        var form = CreateValidForm();
        form.HasConfirmedPin = false;

        Assert.That(ListingFormValidator.ValidateLocationStep(form).GetError(ListingFormFields.Location), Is.EqualTo("ListingEditor_Err_PinMissing"));
    }

    [Test]
    public void ValidateLocationStep_ConfirmedPinWithoutCoordinates_IsPinMissing()
    {
        var form = CreateValidForm();
        form.Latitude = null;
        form.Longitude = null;

        Assert.That(ListingFormValidator.ValidateLocationStep(form).GetError(ListingFormFields.Location), Is.EqualTo("ListingEditor_Err_PinMissing"));
    }

    [TestCase(21.29, 105.8066)]
    [TestCase(22.06, 105.8066)]
    [TestCase(21.5851, 105.44)]
    [TestCase(21.5851, 106.26)]
    public void ValidateLocationStep_PinOutsideProvince_IsPinOutside(double latitude, double longitude)
    {
        var form = CreateValidForm();
        form.Latitude = latitude;
        form.Longitude = longitude;

        Assert.That(ListingFormValidator.ValidateLocationStep(form).GetError(ListingFormFields.Location), Is.EqualTo("ListingEditor_Err_PinOutside"));
    }

    [TestCase(21.30, 105.45)]
    [TestCase(22.05, 106.25)]
    public void ValidateLocationStep_PinOnProvinceBoundary_IsValid(double latitude, double longitude)
    {
        var form = CreateValidForm();
        form.Latitude = latitude;
        form.Longitude = longitude;

        Assert.That(ListingFormValidator.ValidateLocationStep(form).IsValid, Is.True);
    }

    [Test]
    public void ValidateLocationStep_NaNCoordinates_IsPinOutside()
    {
        var form = CreateValidForm();
        form.Latitude = double.NaN;

        Assert.That(ListingFormValidator.ValidateLocationStep(form).GetError(ListingFormFields.Location), Is.EqualTo("ListingEditor_Err_PinOutside"));
    }

    [Test]
    public void ValidateAmenitiesStep_ValidForm_IsValid()
    {
        Assert.That(ListingFormValidator.ValidateAmenitiesStep(CreateValidForm()).IsValid, Is.True);
    }

    [TestCase(null, true)]
    [TestCase(0L, true)]
    [TestCase(10_000L, true)]
    [TestCase(10_001L, false)]
    [TestCase(-1L, false)]
    public void ValidateAmenitiesStep_ElectricityBoundaries(long? electricity, bool expectedValid)
    {
        var form = CreateValidForm();
        form.ElectricityPriceVndPerKwh = electricity;

        var result = ListingFormValidator.ValidateAmenitiesStep(form);

        Assert.That(result.IsValid, Is.EqualTo(expectedValid));
        if (!expectedValid)
        {
            Assert.That(result.GetError(ListingFormFields.ElectricityPriceVndPerKwh), Is.EqualTo("ListingEditor_Err_Electricity"));
        }
    }

    [Test]
    public void ValidateAmenitiesStep_NegativeWater_IsInvalid()
    {
        var form = CreateValidForm();
        form.WaterPriceVnd = -1;

        Assert.That(ListingFormValidator.ValidateAmenitiesStep(form).GetError(ListingFormFields.WaterPriceVnd), Is.EqualTo("ListingEditor_Err_Water"));
    }

    [Test]
    public void ValidateAmenitiesStep_NegativeInternetOrParking_IsInvalid()
    {
        var internetForm = CreateValidForm();
        internetForm.InternetFeeVnd = -1;
        var parkingForm = CreateValidForm();
        parkingForm.ParkingFeeVnd = -1;

        Assert.That(ListingFormValidator.ValidateAmenitiesStep(internetForm).GetError(ListingFormFields.InternetFeeVnd), Is.EqualTo("ListingEditor_Err_InternetFee"));
        Assert.That(ListingFormValidator.ValidateAmenitiesStep(parkingForm).GetError(ListingFormFields.ParkingFeeVnd), Is.EqualTo("ListingEditor_Err_ParkingFee"));
    }

    [TestCase(200, true)]
    [TestCase(201, false)]
    public void ValidateAmenitiesStep_OtherFeesNoteBoundaries(int length, bool expectedValid)
    {
        var form = CreateValidForm();
        form.OtherFeesNote = new string('a', length);

        Assert.That(ListingFormValidator.ValidateAmenitiesStep(form).IsValid, Is.EqualTo(expectedValid));
    }

    [Test]
    public void ValidateAmenitiesStep_WaterPriceWithIncludedUnit_IsInvalidWaterUnit()
    {
        var form = CreateValidForm();
        form.WaterPriceVnd = 30_000;
        form.WaterPriceUnit = WaterPriceUnit.Included;

        Assert.That(ListingFormValidator.ValidateAmenitiesStep(form).GetError(ListingFormFields.WaterPriceUnit), Is.EqualTo("ListingEditor_Err_WaterUnit"));
    }

    [Test]
    public void ValidateAmenitiesStep_UndefinedWaterUnit_IsInvalidWaterUnit()
    {
        var form = CreateValidForm();
        form.WaterPriceUnit = (WaterPriceUnit)0;

        Assert.That(ListingFormValidator.ValidateAmenitiesStep(form).GetError(ListingFormFields.WaterPriceUnit), Is.EqualTo("ListingEditor_Err_WaterUnit"));
    }

    [Test]
    public void ValidateAmenitiesStep_WaterPriceWithoutUnitChoice_IsInvalidWaterUnit()
    {
        var form = CreateValidForm();
        form.WaterPriceUnit = WaterPriceUnit.Included;
        form.WaterPriceVnd = 1;

        Assert.That(ListingFormValidator.ValidateAmenitiesStep(form).GetError(ListingFormFields.WaterPriceUnit), Is.EqualTo("ListingEditor_Err_WaterUnit"));
    }

    [Test]
    public void ValidateAmenitiesStep_WaterPerPerson_IsValid()
    {
        var form = CreateValidForm();
        form.WaterPriceVnd = 30_000;
        form.WaterPriceUnit = WaterPriceUnit.PerPerson;

        Assert.That(ListingFormValidator.ValidateAmenitiesStep(form).IsValid, Is.True);
    }

    [TestCase(2, 0, "ListingEditor_Err_PhotosMin")]
    [TestCase(3, 0, null)]
    [TestCase(20, 0, null)]
    [TestCase(21, 0, "ListingEditor_Err_PhotosMax")]
    [TestCase(0, 3, "ListingEditor_Err_PhotosMin")]
    [TestCase(3, 3, null)]
    [TestCase(3, 4, "ListingEditor_Err_PhotosMax")]
    [TestCase(20, 3, null)]
    [TestCase(20, 4, "ListingEditor_Err_PhotosMax")]
    [TestCase(21, 3, "ListingEditor_Err_PhotosMax")]
    [TestCase(2, 1, "ListingEditor_Err_PhotosMin")]
    public void ValidatePhotosStep_CountRules(int standard, int panorama, string? expectedError)
    {
        var photos = CreateUploadedPhotos(standard, panorama);

        var result = ListingFormValidator.ValidatePhotosStep(photos);

        Assert.That(result.GetError(ListingFormFields.PhotoIds), Is.EqualTo(expectedError));
    }

    [Test]
    public void ValidatePhotosStep_PanoramaAsCover_IsInvalid()
    {
        var photos = CreateUploadedPhotos(3, 1);
        photos[0].IsCover = false;
        photos[3].IsCover = true;

        Assert.That(ListingFormValidator.ValidatePhotosStep(photos).GetError(ListingFormFields.PhotoIds), Is.EqualTo("ListingEditor_Err_Cover"));
    }

    [Test]
    public void ValidatePhotosStep_DuplicateLocalId_IsInvalid()
    {
        var photos = CreateUploadedPhotos(3);
        photos[1].LocalId = photos[0].LocalId;

        Assert.That(ListingFormValidator.ValidatePhotosStep(photos).GetError(ListingFormFields.PhotoIds), Is.EqualTo("ListingEditor_Err_PhotoDuplicate"));
    }

    [Test]
    public void ValidatePhotosStep_DuplicateUploadedPhotoId_IsInvalid()
    {
        var photos = CreateUploadedPhotos(3);
        photos[1].UploadedPhotoId = photos[0].UploadedPhotoId;

        Assert.That(ListingFormValidator.ValidatePhotosStep(photos).GetError(ListingFormFields.PhotoIds), Is.EqualTo("ListingEditor_Err_PhotoDuplicate"));
    }

    [Test]
    public void ValidatePhotosStep_InvalidPickedFile_SurfacesTileError()
    {
        var photos = CreateUploadedPhotos(3);
        photos[1].ErrorKey = "ListingEditor_Err_PhotoType";

        Assert.That(ListingFormValidator.ValidatePhotosStep(photos).GetError(ListingFormFields.PhotoIds), Is.EqualTo("ListingEditor_Err_PhotoType"));
    }

    [Test]
    public void ValidateForSubmit_AllValidAndUploaded_IsValid()
    {
        var result = ListingFormValidator.ValidateForSubmit(
            CreateValidForm(), CreateUploadedPhotos(3, 1, UtcNow.AddHours(-1)), UtcNow);

        Assert.That(result.IsValid, Is.True);
    }

    [Test]
    public void ValidateForSubmit_QueuedOrUploadingPhotos_BlockSubmit()
    {
        var queued = CreateUploadedPhotos(3);
        queued[0].UploadStatus = PhotoUploadStatus.Queued;
        var uploading = CreateUploadedPhotos(3);
        uploading[1].UploadStatus = PhotoUploadStatus.Uploading;

        Assert.That(
            ListingFormValidator.ValidateForSubmit(CreateValidForm(), queued, UtcNow).GetError(ListingFormFields.PhotoIds),
            Is.EqualTo("ListingEditor_Err_UploadsPending"));
        Assert.That(
            ListingFormValidator.ValidateForSubmit(CreateValidForm(), uploading, UtcNow).GetError(ListingFormFields.PhotoIds),
            Is.EqualTo("ListingEditor_Err_UploadsPending"));
    }

    [Test]
    public void ValidateForSubmit_FailedUpload_BlocksSubmit()
    {
        var photos = CreateUploadedPhotos(3);
        photos[2].UploadStatus = PhotoUploadStatus.Failed;

        Assert.That(
            ListingFormValidator.ValidateForSubmit(CreateValidForm(), photos, UtcNow).GetError(ListingFormFields.PhotoIds),
            Is.EqualTo("ListingEditor_Err_UploadFailed"));
    }

    [Test]
    public void ValidateForSubmit_UploadedWithoutPhotoId_BlocksSubmit()
    {
        var photos = CreateUploadedPhotos(3);
        photos[0].UploadedPhotoId = null;

        Assert.That(
            ListingFormValidator.ValidateForSubmit(CreateValidForm(), photos, UtcNow).GetError(ListingFormFields.PhotoIds),
            Is.EqualTo("ListingEditor_Err_UploadFailed"));
    }

    [Test]
    public void ValidateForSubmit_ExpiredStatus_BlocksSubmit()
    {
        var photos = CreateUploadedPhotos(3);
        photos[1].UploadStatus = PhotoUploadStatus.Expired;

        Assert.That(
            ListingFormValidator.ValidateForSubmit(CreateValidForm(), photos, UtcNow).GetError(ListingFormFields.PhotoIds),
            Is.EqualTo("ListingEditor_Err_UploadExpired"));
    }

    [TestCase(23.0, true)]
    [TestCase(23.4, true)]
    [TestCase(23.5, false)]
    [TestCase(24.0, false)]
    public void ValidateForSubmit_OldUploads_BlockSubmitAfterThreshold(double hoursOld, bool expectedValid)
    {
        var photos = CreateUploadedPhotos(3, 0, UtcNow.AddHours(-hoursOld));

        var result = ListingFormValidator.ValidateForSubmit(CreateValidForm(), photos, UtcNow);

        Assert.That(result.IsValid, Is.EqualTo(expectedValid));
        if (!expectedValid)
        {
            Assert.That(result.GetError(ListingFormFields.PhotoIds), Is.EqualTo("ListingEditor_Err_UploadExpired"));
        }
    }

    [Test]
    public void ValidateForSubmit_CollectsErrorsFromEveryStep()
    {
        var form = CreateValidForm();
        form.TitleText = "short";
        form.AddressLine = "";
        form.ElectricityPriceVndPerKwh = 20_000;

        var result = ListingFormValidator.ValidateForSubmit(form, CreateUploadedPhotos(2), UtcNow);

        Assert.That(result.GetError(ListingFormFields.Title), Is.EqualTo("ListingEditor_Err_Title"));
        Assert.That(result.GetError(ListingFormFields.AddressLine), Is.EqualTo("ListingEditor_Err_Address"));
        Assert.That(result.GetError(ListingFormFields.ElectricityPriceVndPerKwh), Is.EqualTo("ListingEditor_Err_Electricity"));
        Assert.That(result.GetError(ListingFormFields.PhotoIds), Is.EqualTo("ListingEditor_Err_PhotosMin"));
        Assert.That(result.IsValid, Is.False);
    }

    private static ListingEditorFormState CreateValidForm() => new()
    {
        TitleText = "Phòng sạch gần ICTU",
        DescriptionText = "Có ban công và chỗ để xe.",
        RoomType = RoomType.BoardingRoom,
        Furnishing = Furnishing.Basic,
        RentText = "2.500.000",
        DepositText = "2.500.000",
        AreaText = "25",
        MonthlyRentVnd = 2_500_000,
        DepositVnd = 2_500_000,
        AreaM2 = 25,
        MaxOccupants = 2,
        AddressLine = "12 Chu Văn An",
        ProvinceId = "19",
        ProvinceName = "Thái Nguyên",
        WardId = "W1",
        WardName = "Tân Thịnh",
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

    private static List<ListingPhotoItem> CreateUploadedPhotos(int standard, int panorama = 0, DateTime? uploadedAtUtc = null)
    {
        var uploadedAt = uploadedAtUtc ?? UtcNow.AddHours(-1);
        var photos = new List<ListingPhotoItem>();

        for (var index = 0; index < standard; index++)
        {
            photos.Add(CreateUploadedPhoto($"standard-{index}", PhotoKind.Standard, uploadedAt));
        }

        for (var index = 0; index < panorama; index++)
        {
            photos.Add(CreateUploadedPhoto($"panorama-{index}", PhotoKind.Panorama, uploadedAt));
        }

        if (photos.Count > 0)
        {
            photos[0].IsCover = true;
        }

        return photos;
    }

    private static ListingPhotoItem CreateUploadedPhoto(string localId, PhotoKind kind, DateTime uploadedAtUtc) => new()
    {
        LocalId = localId,
        LocalFilePath = $"/drafts/{localId}.jpg",
        FileName = $"{localId}.jpg",
        ContentType = "image/jpeg",
        SizeBytes = 1024,
        Width = 1200,
        Height = 800,
        Kind = kind,
        UploadStatus = PhotoUploadStatus.Uploaded,
        UploadedPhotoId = $"server-{localId}",
        UploadedAtUtc = uploadedAtUtc
    };
}
