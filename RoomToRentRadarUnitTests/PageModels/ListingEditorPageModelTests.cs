using System.Globalization;
using System.Net;
using System.Text;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Listings.Core;
using RoomToRentRadar.Services.Maps.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// T08.1 / US08 — unit tests for <see cref="ListingEditorPageModel"/> (SCR-LL-02, UC-30,
/// BR-LST-01..03, BR-MED-01..05, BR-AUTH-03, BR-I18N-03, US15).
/// </summary>
[TestFixture]
public sealed class ListingEditorPageModelTests
{
    private static readonly DateTime FixedUtcNow = new(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);

    private IMyListingGateway _gateway = null!;
    private ISessionStore _sessionStore = null!;
    private IListingPhotoPickerService _photoPicker = null!;
    private ICampusSelectionService _campusSelection = null!;
    private INavigationService _navigation = null!;
    private IAddressCatalogGateway _addressCatalog = null!;
    private FileListingDraftStore _draftStore = null!;
    private FixedTimeProvider _time = null!;
    private ListingEditorPageModel _sut = null!;
    private string _root = null!;
    private string _pickRoot = null!;
    private List<PickedPhotoFile> _pickedFiles = null!;
    private int _uploadCounter;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

        _root = Path.Combine(Path.GetTempPath(), "rtrr-listing-editor", Guid.NewGuid().ToString("N"));
        _pickRoot = Path.Combine(_root, "picks");
        Directory.CreateDirectory(_pickRoot);
        _draftStore = new FileListingDraftStore(_root);
        _time = new FixedTimeProvider { UtcNowValue = FixedUtcNow };
        _pickedFiles = [];
        _uploadCounter = 0;

        _gateway = Substitute.For<IMyListingGateway>();
        _sessionStore = Substitute.For<ISessionStore>();
        _photoPicker = Substitute.For<IListingPhotoPickerService>();
        _campusSelection = Substitute.For<ICampusSelectionService>();
        _navigation = Substitute.For<INavigationService>();
        _addressCatalog = Substitute.For<IAddressCatalogGateway>();

        UseAddressCatalog();

        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);
        _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>()).Returns(CreateProfile());
        _campusSelection.SelectedCampusId.Returns("ICTU");
        _campusSelection.GetCampusesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(
        [
            new CampusDto("ICTU", "Trường Đại học Công nghệ Thông tin và Truyền thông", "ICTU", 21.5851, 105.8066, true)
        ]);
        _photoPicker.PickPhotosAsync(Arg.Any<CancellationToken>()).Returns(_ => _pickedFiles.ToList());
        _gateway.UploadPhotoAsync(
                Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<PhotoKind>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _uploadCounter++;
                return new PhotoUploadDto(
                    $"photo-{_uploadCounter}", call.ArgAt<PhotoKind>(3), "thumb", "medium", 1200, 800, 1024);
            });

        _sut = CreateSut();
    }

    [TearDown]
    public void TearDown()
    {
        _sut.Dispose();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (IOException)
        {
            // A locked temp file must not fail the suite.
        }
    }

    // ----- Access guard (UC-30 pre, BR-AUTH-03) -----------------------------------------------------

    [Test]
    public async Task Initialize_WhenGuest_ShowsSignInPrompt()
    {
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false);

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AccessState, Is.EqualTo(ListingEditorAccessState.Guest));
            Assert.That(_sut.IsGuest, Is.True);
            Assert.That(_sut.IsWizardVisible, Is.False);
            Assert.That(_sut.SignInRequiredText, Is.EqualTo("Sign in to post a listing."));
        });
    }

    [Test]
    public async Task Initialize_WhenStudentRole_IsForbidden()
    {
        _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>())
            .Returns(CreateProfile(role: "Student"));

        await _sut.InitializeAsync();

        Assert.That(_sut.AccessState, Is.EqualTo(ListingEditorAccessState.ForbiddenRole));
        Assert.That(_sut.RoleForbiddenText, Is.EqualTo("Only landlord accounts can post listings."));
    }

    [Test]
    public async Task Initialize_WhenLandlordUnverified_KeepsFormButBlocksUploads()
    {
        _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>())
            .Returns(CreateProfile(isVerified: false));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AccessState, Is.EqualTo(ListingEditorAccessState.UnverifiedLandlord));
            Assert.That(_sut.IsWizardVisible, Is.True);
            Assert.That(_sut.CanUpload, Is.False);
            Assert.That(_sut.UnverifiedTitleText, Is.EqualTo("Your account is awaiting verification"));
        });

        await _sut.PickPhotosCommand.ExecuteAsync(null);
        await _photoPicker.DidNotReceive().PickPhotosAsync(Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Initialize_WhenVerifiedLandlord_IsReady()
    {
        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AccessState, Is.EqualTo(ListingEditorAccessState.Ready));
            Assert.That(_sut.IsReady, Is.True);
            Assert.That(_sut.CanUpload, Is.True);
        });
    }

    [Test]
    public async Task Initialize_WithValidTokenButMissingProfile_TreatedAsGuest()
    {
        _sessionStore.GetCachedUserProfileAsync(Arg.Any<CancellationToken>()).Returns((UserProfileDto?)null);

        await _sut.InitializeAsync();

        Assert.That(_sut.AccessState, Is.EqualTo(ListingEditorAccessState.Guest));
    }

    // ----- Wizard navigation and per-step validation ------------------------------------------------

    [Test]
    public async Task InitialState_StartsOnPhotosStep()
    {
        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Photos));
            Assert.That(_sut.IsPhotosStep, Is.True);
            Assert.That(_sut.IsContinueVisible, Is.True);
            Assert.That(_sut.IsSubmitVisible, Is.False);
            Assert.That(_sut.StepLabelText, Is.EqualTo("Step 1 of 4 · Photos"));
            Assert.That(_sut.HeaderTitleText, Is.EqualTo("Post listing – photos"));
            Assert.That(_sut.TitleCounterText, Is.EqualTo("0/100"));
        });
    }

    [Test]
    public async Task Continue_FromPhotos_WithThreeUploadedPhotos_MovesToDetails()
    {
        await _sut.InitializeAsync();
        await PickPhotosAsync(3);

        await _sut.ContinueCommand.ExecuteAsync(null);

        Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Details));
        Assert.That(_sut.StepLabelText, Is.EqualTo("Step 2 of 4 · Details"));
    }

    [Test]
    public async Task Continue_FromPhotos_WithTwoStandardPhotos_ShowsMinErrorAndStays()
    {
        await _sut.InitializeAsync();
        await PickPhotosAsync(2);

        await _sut.ContinueCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Photos));
            Assert.That(_sut.PhotosErrorMessage, Is.EqualTo("Add at least 3 standard photos."));
            Assert.That(_sut.HasPhotosError, Is.True);
            Assert.That(_sut.HasErrors, Is.True);
        });
    }

    [Test]
    public async Task Continue_FromPhotos_WithTwoStandardAndOnePanorama_ShowsMinBannerAndStays()
    {
        await _sut.InitializeAsync();
        await PickPhotosAsync(2);
        _pickedFiles.Clear();
        _pickedFiles.Add(CreatePickedPhoto("wide.jpg", width: 2000, height: 1000));
        await _sut.PickPhotosCommand.ExecuteAsync(null);
        await _sut.WaitForUploadsAsync();
        await _sut.TogglePanoramaCommand.ExecuteAsync(_sut.Photos[2]);
        await _sut.WaitForUploadsAsync();

        await _sut.ContinueCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Photos));
            Assert.That(_sut.StandardPhotoCount, Is.EqualTo(2));
            Assert.That(_sut.PanoramaPhotoCount, Is.EqualTo(1));
            Assert.That(_sut.PhotosErrorMessage, Is.EqualTo("Add at least 3 standard photos."));
        });
    }

    [Test]
    public async Task Upload_FileTooLarge_ShowsTileErrorTextAndFails()
    {
        await _sut.InitializeAsync();
        _gateway.UploadPhotoAsync(
                Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<PhotoKind>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PhotoUploadDto>(
                new ApiException("too large", (HttpStatusCode)413, ProblemCodes.FileTooLarge)));

        await PickPhotosAsync(1);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Photos[0].UploadStatus, Is.EqualTo(PhotoUploadStatus.Failed));
            Assert.That(_sut.Photos[0].ErrorKey, Is.EqualTo("Error_FILE_TOO_LARGE"));
            Assert.That(_sut.Photos[0].ErrorText, Is.EqualTo("The file is larger than 10 MB."));
        });
    }

    [Test]
    public async Task Upload_UnsupportedMediaType_ShowsTileErrorTextAndFails()
    {
        await _sut.InitializeAsync();
        _gateway.UploadPhotoAsync(
                Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<PhotoKind>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PhotoUploadDto>(
                new ApiException("unsupported", (HttpStatusCode)415, ProblemCodes.UnsupportedMediaType)));

        await PickPhotosAsync(1);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Photos[0].UploadStatus, Is.EqualTo(PhotoUploadStatus.Failed));
            Assert.That(_sut.Photos[0].ErrorKey, Is.EqualTo("Error_UNSUPPORTED_MEDIA_TYPE"));
            Assert.That(_sut.Photos[0].ErrorText, Is.EqualTo("Only JPEG or PNG photos are accepted."));
        });
    }

    [Test]
    public async Task Continue_Details_WithShortTitle_ShowsTitleErrorAndStays()
    {
        await _sut.InitializeAsync();
        await ReachDetailsAsync();
        FillValidDetails();
        _sut.TitleText = "short";

        await _sut.ContinueCommand.ExecuteAsync(null);

        Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Details));
        Assert.That(_sut.TitleError, Is.EqualTo("Title must be 10 to 100 characters."));
    }

    [Test]
    public async Task Continue_Details_WithValidValues_MovesToLocation()
    {
        await _sut.InitializeAsync();
        await ReachDetailsAsync();
        FillValidDetails();

        await _sut.ContinueCommand.ExecuteAsync(null);

        Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Location));
        Assert.That(_sut.PinStateText, Is.EqualTo("Tap the map or drag the pin to your house."));
    }

    [Test]
    public async Task Continue_Location_WithoutPin_ShowsPinMissing()
    {
        await _sut.InitializeAsync();
        await ReachLocationAsync();

        await _sut.ContinueCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Location));
            Assert.That(_sut.PinError, Is.EqualTo("Place and confirm the pin on the map."));
        });
    }

    [Test]
    public async Task Continue_Location_WithPinOutsideProvince_ShowsOutsideError()
    {
        await _sut.InitializeAsync();
        await ReachLocationAsync();
        _sut.MoveDroppedPinCommand.Execute(new GeoPoint(21.0, 105.8066));
        _sut.ConfirmPinCommand.Execute(null);

        await _sut.ContinueCommand.ExecuteAsync(null);

        Assert.That(_sut.PinError, Is.EqualTo("The pin must be inside Thái Nguyên province."));
    }

    [Test]
    public async Task Continue_Location_WithConfirmedPin_MovesToAmenities()
    {
        await _sut.InitializeAsync();
        await ReachLocationAsync();
        ConfirmDefaultPin();

        await _sut.ContinueCommand.ExecuteAsync(null);

        Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Amenities));
    }

    [Test]
    public async Task Continue_Amenities_WithElectricityAboveLimit_ShowsError()
    {
        await _sut.InitializeAsync();
        await ReachAmenitiesAsync();
        _sut.ElectricityText = "10001";

        await _sut.ContinueCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Amenities));
            Assert.That(_sut.ElectricityError, Is.EqualTo("Electricity price must be from 0 to 10,000 ₫/kWh."));
        });
    }

    [Test]
    public async Task EditStep_FromReview_ReturnsToReviewAfterContinue()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();

        await _sut.EditStepCommand.ExecuteAsync(ListingEditorStep.Details);
        Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Details));

        await _sut.ContinueCommand.ExecuteAsync(null);
        Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Review));
    }

    [Test]
    public async Task Back_KeepsEnteredValues()
    {
        await _sut.InitializeAsync();
        await ReachDetailsAsync();
        FillValidDetails();

        await _sut.BackCommand.ExecuteAsync(null);
        Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Photos));

        await _sut.ContinueCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Details));
            Assert.That(_sut.TitleText, Is.EqualTo("Phòng sạch gần ICTU"));
            Assert.That(_sut.Form.MonthlyRentVnd, Is.EqualTo(2_500_000));
        });
    }

    // ----- Details parsing and formatting (BR-I18N-03, ui-ux-spec §6) -------------------------------

    [Test]
    public async Task RentText_VietnameseCulture_ParsesGroupedDong()
    {
        await _sut.InitializeAsync();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        _sut.RentText = "2.500.000";

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Form.MonthlyRentVnd, Is.EqualTo(2_500_000));
            Assert.That(_sut.ReviewRentValue, Is.EqualTo("2.500.000 ₫"));
        });
    }

    [Test]
    public async Task RentText_EnglishCulture_ParsesGroupedDong()
    {
        await _sut.InitializeAsync();

        _sut.RentText = "2,500,000";

        Assert.That(_sut.Form.MonthlyRentVnd, Is.EqualTo(2_500_000));
        Assert.That(_sut.ReviewRentValue, Is.EqualTo("2,500,000 ₫"));
    }

    [Test]
    public async Task RentText_DecimalFraction_IsRejected()
    {
        await _sut.InitializeAsync();

        _sut.RentText = "2.5";

        Assert.That(_sut.Form.MonthlyRentVnd, Is.Null);
    }

    [Test]
    public async Task AreaText_UsesCurrentCultureDecimal()
    {
        await _sut.InitializeAsync();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        _sut.AreaText = "25,5";

        Assert.That(_sut.Form.AreaM2, Is.EqualTo(25.5));
    }

    [Test]
    public async Task Costs_UpdateEstimatedMonthlyTotal()
    {
        await _sut.InitializeAsync();
        _sut.RentText = "2000000";
        _sut.ElectricityText = "3500";
        _sut.WaterText = "25000";
        _sut.InternetText = "100000";
        _sut.ParkingText = "50000";

        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedWaterUnit, Is.EqualTo(WaterPriceUnit.PerCubicMeter));
            Assert.That(_sut.EstimatedMonthlyTotalText, Is.EqualTo("~2,600,000 ₫/mo"));
        });
    }

    [Test]
    public async Task Furnishing_DefaultsToUnfurnished_AndTracksSelection()
    {
        await _sut.InitializeAsync();

        Assert.That(_sut.SelectedFurnishing, Is.EqualTo(Furnishing.Unfurnished));

        _sut.SelectedFurnishing = Furnishing.Full;
        Assert.That(_sut.Form.Furnishing, Is.EqualTo(Furnishing.Full));
    }

    [Test]
    public async Task SelectRoomTypeCommand_SetsSelectionAndSyncsIsSelected()
    {
        await _sut.InitializeAsync();
        var option = _sut.RoomTypes.First(item => item.Value == RoomType.WholeHouse);

        _sut.SelectRoomTypeCommand.Execute(option);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedRoomType, Is.EqualTo(RoomType.WholeHouse));
            Assert.That(_sut.Form.RoomType, Is.EqualTo(RoomType.WholeHouse));
            Assert.That(_sut.RoomTypes.Count(item => item.IsSelected), Is.EqualTo(1));
            Assert.That(option.IsSelected, Is.True);
        });
    }

    [Test]
    public async Task SelectFurnishingCommand_SetsSelectionAndSyncsIsSelected()
    {
        await _sut.InitializeAsync();
        var option = _sut.Furnishings.First(item => item.Value == Furnishing.Full);

        _sut.SelectFurnishingCommand.Execute(option);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedFurnishing, Is.EqualTo(Furnishing.Full));
            Assert.That(_sut.Form.Furnishing, Is.EqualTo(Furnishing.Full));
            Assert.That(_sut.Furnishings.Count(item => item.IsSelected), Is.EqualTo(1));
            Assert.That(option.IsSelected, Is.True);
        });
    }

    [Test]
    public async Task SelectWaterUnitCommand_SetsSelectionAndSyncsIsSelected()
    {
        await _sut.InitializeAsync();
        var included = _sut.WaterUnits.First(item => item.Value == WaterPriceUnit.Included);
        var perPerson = _sut.WaterUnits.First(item => item.Value == WaterPriceUnit.PerPerson);
        Assert.That(included.IsSelected, Is.True);

        _sut.SelectWaterUnitCommand.Execute(perPerson);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.SelectedWaterUnit, Is.EqualTo(WaterPriceUnit.PerPerson));
            Assert.That(_sut.Form.WaterPriceUnit, Is.EqualTo(WaterPriceUnit.PerPerson));
            Assert.That(_sut.WaterUnits.Count(item => item.IsSelected), Is.EqualTo(1));
            Assert.That(perPerson.IsSelected, Is.True);
            Assert.That(included.IsSelected, Is.False);
        });
    }

    [Test]
    public async Task Occupants_AreClampedBetweenZeroAndTen()
    {
        await _sut.InitializeAsync();

        for (var i = 0; i < 12; i++)
        {
            _sut.IncreaseOccupantsCommand.Execute(null);
        }

        Assert.That(_sut.MaxOccupants, Is.EqualTo(10));

        for (var i = 0; i < 12; i++)
        {
            _sut.DecreaseOccupantsCommand.Execute(null);
        }

        Assert.Multiple(() =>
        {
            Assert.That(_sut.MaxOccupants, Is.EqualTo(0));
            Assert.That(_sut.Form.MaxOccupants, Is.Null);
            Assert.That(_sut.MaxOccupantsText, Is.EqualTo("Unlimited"));
        });
    }

    [Test]
    public async Task AvailableFrom_SetAndCleared()
    {
        await _sut.InitializeAsync();

        _sut.AvailableFromDate = new DateTime(2026, 12, 20);
        Assert.That(_sut.Form.AvailableFrom, Is.EqualTo(new DateOnly(2026, 12, 20)));

        _sut.ClearAvailableFromCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.Form.AvailableFrom, Is.Null);
            Assert.That(_sut.AvailableFromText, Is.EqualTo("Not set"));
        });
    }

    // ----- Photos (BR-MED-01..03) -------------------------------------------------------------------

    [Test]
    public async Task PickPhotos_ValidFiles_ImportsAndUploadsThem()
    {
        await _sut.InitializeAsync();

        await PickPhotosAsync(3);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Photos, Has.Count.EqualTo(3));
            Assert.That(_sut.StandardPhotoCount, Is.EqualTo(3));
            Assert.That(_sut.Photos.All(photo => photo.UploadStatus == PhotoUploadStatus.Uploaded), Is.True);
            Assert.That(_sut.Photos[0].IsCover, Is.True);
            Assert.That(_sut.PhotoCounterText, Is.EqualTo("3/3 required photos"));
        });
    }

    [Test]
    public async Task PickPhotos_InvalidFile_ShowsInspectorErrorAndSkipsIt()
    {
        await _sut.InitializeAsync();
        _pickedFiles.Add(CreatePickedPhoto("broken.jpg", width: 0, height: 0));

        await _sut.PickPhotosCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Photos, Is.Empty);
            Assert.That(_sut.PhotosErrorMessage, Is.EqualTo("The photo resolution is too large."));
        });
    }

    [Test]
    public async Task PickPhotos_AboveStandardLimit_StopsAtTwenty()
    {
        await _sut.InitializeAsync();
        await PickPhotosAsync(20);
        _pickedFiles.Add(CreatePickedPhoto("extra.jpg"));

        await _sut.PickPhotosCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.StandardPhotoCount, Is.EqualTo(20));
            Assert.That(_sut.PhotosErrorMessage, Is.EqualTo("You can add up to 20 standard photos and 3 photos 360°."));
        });
    }

    [Test]
    public async Task RetryPhoto_AfterFailure_UploadsAgain()
    {
        await _sut.InitializeAsync();
        _gateway.UploadPhotoAsync(
                Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<PhotoKind>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PhotoUploadDto>(new IOException("upload broke")));
        await PickPhotosAsync(1);
        Assert.That(_sut.Photos[0].UploadStatus, Is.EqualTo(PhotoUploadStatus.Failed));

        _gateway.UploadPhotoAsync(
                Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<PhotoKind>(), Arg.Any<CancellationToken>())
            .Returns(new PhotoUploadDto("photo-retry", PhotoKind.Standard, "t", "m", 1200, 800, 1024));
        _sut.RetryPhotoCommand.Execute(_sut.Photos[0]);
        await _sut.WaitForUploadsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Photos[0].UploadStatus, Is.EqualTo(PhotoUploadStatus.Uploaded));
            Assert.That(_sut.Photos[0].UploadedPhotoId, Is.EqualTo("photo-retry"));
        });
    }

    [Test]
    public async Task DeletePhoto_RemovesTileAndDeletesRemoteCopy()
    {
        await _sut.InitializeAsync();
        await PickPhotosAsync(3);
        var removedId = _sut.Photos[1].UploadedPhotoId!;

        await _sut.DeletePhotoCommand.ExecuteAsync(_sut.Photos[1]);

        Assert.That(_sut.Photos, Has.Count.EqualTo(2));
        await _gateway.Received(1).DeletePhotoAsync(removedId, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task DeletePhoto_RemovesStoredDraftPhotoFile()
    {
        await _sut.InitializeAsync();
        await PickPhotosAsync(3);
        var storedPath = _sut.Photos[1].LocalFilePath;
        Assert.That(File.Exists(storedPath), Is.True);

        await _sut.DeletePhotoCommand.ExecuteAsync(_sut.Photos[1]);

        Assert.That(File.Exists(storedPath), Is.False);
    }

    [Test]
    public async Task SetCover_MovesPhotoToFrontAndKeepsSingleCover()
    {
        await _sut.InitializeAsync();
        await PickPhotosAsync(3);
        var last = _sut.Photos[2];

        _sut.SetCoverCommand.Execute(last);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Photos[0], Is.SameAs(last));
            Assert.That(_sut.Photos.Count(photo => photo.IsCover), Is.EqualTo(1));
            Assert.That(last.IsCover, Is.True);
        });
    }

    [Test]
    public async Task MovePhotoRight_SwapsOrder()
    {
        await _sut.InitializeAsync();
        await PickPhotosAsync(3);
        var first = _sut.Photos[0];

        _sut.MovePhotoRightCommand.Execute(first);

        Assert.That(_sut.Photos[1], Is.SameAs(first));
    }

    [Test]
    public async Task TogglePanorama_WithInvalidRatio_ShowsErrorAndKeepsKind()
    {
        await _sut.InitializeAsync();
        await PickPhotosAsync(1);
        _pickedFiles.Clear();
        _pickedFiles.Add(CreatePickedPhoto("wide.jpg", width: 1600, height: 1000));
        await _sut.PickPhotosCommand.ExecuteAsync(null);
        await _sut.WaitForUploadsAsync();
        var photo = _sut.Photos[1];

        await _sut.TogglePanoramaCommand.ExecuteAsync(photo);

        Assert.Multiple(() =>
        {
            Assert.That(photo.Kind, Is.EqualTo(PhotoKind.Standard));
            Assert.That(_sut.PhotosErrorMessage, Is.EqualTo("A 360° photo must have a 2:1 aspect ratio."));
        });
    }

    [Test]
    public async Task TogglePanorama_WithValidRatio_ReuploadsWithNewKind()
    {
        await _sut.InitializeAsync();
        _pickedFiles.Add(CreatePickedPhoto("panorama.jpg", width: 2000, height: 1000));
        await _sut.PickPhotosCommand.ExecuteAsync(null);
        await _sut.WaitForUploadsAsync();
        var photo = _sut.Photos[0];
        var previousId = photo.UploadedPhotoId!;

        await _sut.TogglePanoramaCommand.ExecuteAsync(photo);
        await _sut.WaitForUploadsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(photo.Kind, Is.EqualTo(PhotoKind.Panorama));
            Assert.That(photo.UploadStatus, Is.EqualTo(PhotoUploadStatus.Uploaded));
            Assert.That(photo.UploadedPhotoId, Is.Not.EqualTo(previousId));
        });
        await _gateway.Received(1).DeletePhotoAsync(previousId, Arg.Any<CancellationToken>());
    }

    // ----- Location pin (UC-30 step 3, ADR-006) -----------------------------------------------------

    [Test]
    public async Task TapMap_SetsPendingPinAndCampusDistance()
    {
        await _sut.InitializeAsync();
        await ReachLocationAsync();

        _sut.TapMapCommand.Execute(new MapTap(new GeoPoint(21.5851, 105.8066), 50));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasPendingPin, Is.True);
            Assert.That(_sut.HasConfirmedPin, Is.False);
            Assert.That(_sut.Scene.DroppedPin, Is.Not.Null);
            Assert.That(_sut.DistanceToCampusText, Does.EndWith("to ICTU"));
        });
    }

    [Test]
    public async Task ConfirmPin_SetsConfirmedState()
    {
        await _sut.InitializeAsync();
        await ReachLocationAsync();
        _sut.TapMapCommand.Execute(new MapTap(new GeoPoint(21.5851, 105.8066), 50));

        _sut.ConfirmPinCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasConfirmedPin, Is.True);
            Assert.That(_sut.Form.HasConfirmedPin, Is.True);
            Assert.That(_sut.PinStateText, Is.EqualTo("Pin confirmed"));
        });
    }

    [Test]
    public async Task DraggingPin_UpdatesCoordinatesAndRequiresReconfirmation()
    {
        await _sut.InitializeAsync();
        await ReachLocationAsync();
        ConfirmDefaultPin();

        _sut.MoveDroppedPinCommand.Execute(new GeoPoint(21.59, 105.81));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Form.Latitude, Is.EqualTo(21.59));
            Assert.That(_sut.Form.Longitude, Is.EqualTo(105.81));
            Assert.That(_sut.HasConfirmedPin, Is.False);
        });
    }

    [Test]
    public async Task PlacePinAtCenter_UsesLastViewportCenter()
    {
        await _sut.InitializeAsync();
        await ReachLocationAsync();
        var southWest = new GeoPoint(21.58, 105.80);
        var northEast = new GeoPoint(21.60, 105.82);

        _sut.ViewportChangedCommand.Execute(new MapViewport(southWest, northEast));
        _sut.PlacePinAtCenterCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.PinLatitude, Is.EqualTo(21.59).Within(1e-9));
            Assert.That(_sut.PinLongitude, Is.EqualTo(105.81).Within(1e-9));
        });
    }

    // ----- Map camera and draft restore (MAP-09, ADR-006) -------------------------------------------

    [Test]
    public async Task SaveDraft_WithReportedViewport_StoresViewportAsCamera()
    {
        await _sut.InitializeAsync();
        await ReachLocationAsync();
        var viewport = new MapViewport(new GeoPoint(21.58, 105.80), new GeoPoint(21.60, 105.82));

        _sut.ViewportChangedCommand.Execute(viewport);
        await _sut.SaveDraftAsync();

        var saved = await _draftStore.LoadAsync("user-1");
        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved!.Camera, Is.Not.Null);
            Assert.That(saved.Camera!.Center.Latitude, Is.EqualTo(viewport.Center.Latitude).Within(1e-9));
            Assert.That(saved.Camera.Center.Longitude, Is.EqualTo(viewport.Center.Longitude).Within(1e-9));
            Assert.That(saved.Camera.WidthMeters, Is.EqualTo(MapGeometry.WidthMeters(viewport)).Within(1e-9));
        });
    }

    [Test]
    public async Task RestoreDraft_WithCamera_RestoresViewportAndDoesNotRecenterOnLocationReentry()
    {
        var restoredCenter = new GeoPoint(21.59, 105.81);
        const double restoredWidth = 1234.5;
        await _draftStore.SaveAsync("user-1", new ListingDraftModel
        {
            Step = ListingEditorStep.Location,
            Form = new ListingEditorFormState
            {
                TitleText = "Phòng sạch gần ICTU",
                RoomType = RoomType.BoardingRoom,
                MonthlyRentVnd = 2_500_000,
                DepositVnd = 2_500_000,
                AreaM2 = 25,
                MaxOccupants = 2,
                Latitude = 21.5851,
                Longitude = 105.8066,
                HasConfirmedPin = true
            },
            Camera = new MapCamera(restoredCenter, restoredWidth, 7)
        });
        await _sut.InitializeAsync();

        await _sut.RestoreDraftCommand.ExecuteAsync(null);
        var restoredVersion = _sut.Camera!.Version;

        await _sut.BackCommand.ExecuteAsync(null);
        await _sut.ContinueCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Location));
            Assert.That(_sut.Camera, Is.Not.Null);
            Assert.That(_sut.Camera!.Center.Latitude, Is.EqualTo(restoredCenter.Latitude).Within(1e-9));
            Assert.That(_sut.Camera.Center.Longitude, Is.EqualTo(restoredCenter.Longitude).Within(1e-9));
            Assert.That(_sut.Camera.WidthMeters, Is.EqualTo(restoredWidth).Within(1e-9));
            Assert.That(_sut.Camera.Version, Is.EqualTo(restoredVersion));
        });
    }

    [Test]
    public async Task LegacyDraftWithoutCamera_RestoresPinAndCentersCameraOnPin()
    {
        await _draftStore.SaveAsync("user-1", new ListingDraftModel
        {
            Step = ListingEditorStep.Location,
            Form = new ListingEditorFormState
            {
                AddressLine = "12 Chu Văn An",
                Latitude = 21.587,
                Longitude = 105.809,
                HasConfirmedPin = true
            }
        });
        await _sut.InitializeAsync();

        await _sut.RestoreDraftCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Form.Latitude, Is.EqualTo(21.587));
            Assert.That(_sut.Form.HasConfirmedPin, Is.True);
            Assert.That(_sut.HasPendingPin, Is.True);
            Assert.That(_sut.PinLatitude, Is.EqualTo(21.587));
            Assert.That(_sut.Camera, Is.Not.Null);
            Assert.That(_sut.Camera!.Center.Latitude, Is.EqualTo(21.587).Within(1e-9));
            Assert.That(_sut.Camera.Center.Longitude, Is.EqualTo(105.809).Within(1e-9));
        });
    }

    [Test]
    public async Task LegacyDraftWithoutCameraAndPin_CentersCameraOnCampus()
    {
        await _draftStore.SaveAsync("user-1", new ListingDraftModel
        {
            Step = ListingEditorStep.Location,
            Form = new ListingEditorFormState { AddressLine = "12 Chu Văn An" }
        });
        await _sut.InitializeAsync();

        await _sut.RestoreDraftCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasPendingPin, Is.False);
            Assert.That(_sut.Camera, Is.Not.Null);
            Assert.That(
                _sut.Camera!.Center.Latitude,
                Is.EqualTo(ListingEditorPageModel.DefaultCampusPosition.Latitude).Within(1e-9));
            Assert.That(
                _sut.Camera.Center.Longitude,
                Is.EqualTo(ListingEditorPageModel.DefaultCampusPosition.Longitude).Within(1e-9));
        });
    }

    // ----- Address catalog pickers (BR-ADDR-01..04, ADD-01..12) -------------------------------------

    [Test]
    public async Task LocationStep_WithSingleSupportedProvince_AutoSelectsAndDisplaysItsName()
    {
        await _sut.InitializeAsync();
        await ReachLocationAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressSelection.IsInitialized, Is.True);
            Assert.That(_sut.AddressSelection.SelectedProvince?.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.Form.ProvinceName, Is.EqualTo("Thái Nguyên"));
            Assert.That(_sut.Form.District, Is.EqualTo("Thái Nguyên"));
            Assert.That(_sut.ProvinceValueText, Is.EqualTo("Thái Nguyên"));
            Assert.That(_sut.CanOpenWardPicker, Is.True);
            Assert.That(_sut.CanOpenHamletPicker, Is.False);
        });
    }

    [Test]
    public async Task SelectingWardAndHamlet_UpdatesFormIdsAndLegacyLabels()
    {
        await _sut.InitializeAsync();
        await ReachLocationAsync();

        await OpenAndSelectAsync(_sut.OpenWardPickerCommand, "W1");
        Assert.Multiple(() =>
        {
            Assert.That(_sut.Form.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.Form.WardName, Is.EqualTo("Tân Thịnh"));
            Assert.That(_sut.Form.Ward, Is.EqualTo("Tân Thịnh"));
            Assert.That(_sut.WardValueText, Is.EqualTo("Tân Thịnh"));
            Assert.That(_sut.Form.District, Is.EqualTo("Thái Nguyên"));
            Assert.That(_sut.CanOpenHamletPicker, Is.True);
        });

        await OpenAndSelectAsync(_sut.OpenHamletPickerCommand, "H1");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Form.HamletId, Is.EqualTo("H1"));
            Assert.That(_sut.Form.HamletName, Is.EqualTo("Ngõ 5"));
            Assert.That(_sut.Form.HamletKind, Is.EqualTo(AddressSubdivisionKind.Hamlet));
            Assert.That(_sut.HamletValueText, Is.EqualTo("Ngõ 5"));
        });
    }

    [Test]
    public async Task ChangingProvince_ClearsWardAndHamlet()
    {
        _addressCatalog.ListProvincesAsync(true, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressProvinceDto>>(
            [
                ThaiNguyenProvince,
                new AddressProvinceDto("20", "Lào Cai", "Lào Cai", "Province", true, true, 1)
            ]));
        _addressCatalog.ListWardsAsync("20", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressWardDto>>(
                [new AddressWardDto("W20", "20", "Phường Lào Cai", "Ward", true, 0)]));
        await _sut.InitializeAsync();
        await ReachLocationAsync();

        await OpenAndSelectAsync(_sut.OpenProvincePickerCommand, "19");
        await OpenAndSelectAsync(_sut.OpenWardPickerCommand, "W1");
        await OpenAndSelectAsync(_sut.OpenHamletPickerCommand, "H1");

        await OpenAndSelectAsync(_sut.OpenProvincePickerCommand, "20");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("20"));
            Assert.That(_sut.Form.District, Is.EqualTo("Lào Cai"));
            Assert.That(_sut.Form.WardId, Is.Null);
            Assert.That(_sut.Form.WardName, Is.Null);
            Assert.That(_sut.Form.Ward, Is.Empty);
            Assert.That(_sut.Form.HamletId, Is.Null);
            Assert.That(_sut.AddressSelection.SelectedWard, Is.Null);
        });
    }

    [Test]
    public async Task ClearAddressPickerSelection_RemovesOnlyTheOptionalHamlet()
    {
        await _sut.InitializeAsync();
        await ReachLocationAsync();
        await OpenAndSelectAsync(_sut.OpenWardPickerCommand, "W1");
        await OpenAndSelectAsync(_sut.OpenHamletPickerCommand, "H1");

        _sut.ClearAddressPickerSelectionCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Form.HamletId, Is.Null);
            Assert.That(_sut.Form.HamletName, Is.Null);
            Assert.That(_sut.Form.HamletKind, Is.Null);
            Assert.That(_sut.Form.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.AddressSelection.SelectedHamlet, Is.Null);
        });
    }

    [Test]
    public async Task OpenProvincePicker_WhileLoading_ShowsLoadingThenContent()
    {
        var gate = new TaskCompletionSource<IReadOnlyList<AddressProvinceDto>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _addressCatalog.ListProvincesAsync(true, Arg.Any<CancellationToken>()).Returns(gate.Task);
        await _sut.InitializeAsync();

        var opening = _sut.OpenProvincePickerCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsAddressPickerOpen, Is.True);
            Assert.That(_sut.AddressPickerState, Is.EqualTo(ViewState.Loading));
        });

        gate.SetResult([ThaiNguyenProvince]);
        await opening;

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressPickerState, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.AddressPickerOptions.Select(option => option.Id), Does.Contain("19"));
        });

        _sut.AddressPickerSearchText = "thai";
        Assert.That(_sut.AddressPickerOptions.Select(option => option.Id), Is.EqualTo(new[] { "19" }));

        _sut.AddressPickerSearchText = "khong-co";
        Assert.That(_sut.AddressPickerOptions, Is.Empty);
    }

    [Test]
    public async Task OpenProvincePicker_SearchWithNoMatches_ShowsEmptyStateThenRestoresContent()
    {
        await _sut.InitializeAsync();
        await ReachLocationAsync();

        await _sut.OpenProvincePickerCommand.ExecuteAsync(null);

        _sut.AddressPickerSearchText = "khong-co";
        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressPickerState, Is.EqualTo(ViewState.Empty));
            Assert.That(_sut.AddressPickerOptions, Is.Empty);
        });

        _sut.AddressPickerSearchText = string.Empty;
        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressPickerState, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.AddressPickerOptions, Is.Not.Empty);
        });
    }

    [Test]
    public async Task OpenWardPicker_WhenCatalogEmpty_ShowsEmptyState()
    {
        _addressCatalog.ListWardsAsync("19", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressWardDto>>([]));
        await _sut.InitializeAsync();
        await ReachLocationAsync();

        await _sut.OpenWardPickerCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressPickerState, Is.EqualTo(ViewState.Empty));
            Assert.That(_sut.AddressPickerOptions, Is.Empty);
            Assert.That(_sut.AddressPickerErrorMessage, Is.Empty);
        });
    }

    [Test]
    public async Task WardPicker_LoadError_ShowsErrorAndRetryReloads()
    {
        var calls = 0;
        _addressCatalog.ListWardsAsync("19", Arg.Any<CancellationToken>()).Returns(_ =>
        {
            calls++;
            return calls == 1
                ? Task.FromException<IReadOnlyList<AddressWardDto>>(
                    new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError))
                : Task.FromResult<IReadOnlyList<AddressWardDto>>([TanThinhWard]);
        });
        await _sut.InitializeAsync();
        await ReachLocationAsync();

        await _sut.OpenWardPickerCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressPickerState, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.AddressPickerErrorMessage, Is.EqualTo("Could not load the address list. Please try again."));
        });

        await _sut.RetryAddressPickerCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressPickerState, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.AddressPickerOptions.Select(option => option.Id), Is.EqualTo(new[] { "W1" }));
        });
    }

    [Test]
    public async Task LegacyDraft_RestoreKeepsAddressPinPhotosAndShowsReselectBanner()
    {
        var storedPhoto = CreatePickedPhoto("legacy-draft.jpg");
        await _draftStore.SaveAsync("user-1", new ListingDraftModel
        {
            Step = ListingEditorStep.Location,
            Form = new ListingEditorFormState
            {
                TitleText = "Phòng cũ",
                AddressLine = "12 Chu Văn An",
                Ward = "Tân Thịnh",
                District = "TP. Thái Nguyên",
                Latitude = 21.5851,
                Longitude = 105.8066,
                HasConfirmedPin = true
            },
            Photos =
            [
                new ListingDraftPhotoEntry
                {
                    LocalId = "local-1",
                    StoredFilePath = storedPhoto.LocalFilePath,
                    FileName = storedPhoto.FileName,
                    ContentType = storedPhoto.ContentType,
                    SizeBytes = storedPhoto.SizeBytes,
                    Width = storedPhoto.Width,
                    Height = storedPhoto.Height,
                    Kind = PhotoKind.Standard,
                    UploadedPhotoId = "photo-old",
                    UploadedAtUtc = FixedUtcNow.AddHours(-1),
                    IsCover = true,
                    DisplayOrder = 0
                }
            ]
        });
        await _sut.InitializeAsync();

        await _sut.RestoreDraftCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Form.AddressLine, Is.EqualTo("12 Chu Văn An"));
            Assert.That(_sut.Form.Latitude, Is.EqualTo(21.5851));
            Assert.That(_sut.Form.HasConfirmedPin, Is.True);
            Assert.That(_sut.Photos, Has.Count.EqualTo(1));
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.Form.ProvinceName, Is.EqualTo("Thái Nguyên"));
            Assert.That(_sut.Form.WardId, Is.Null);
            Assert.That(_sut.WardValueText, Is.EqualTo("Tân Thịnh"));
            Assert.That(_sut.ShowAreaReselectHint, Is.True);
        });

        await OpenAndSelectAsync(_sut.OpenWardPickerCommand, "W1");

        Assert.That(_sut.ShowAreaReselectHint, Is.False);
    }

    [Test]
    public async Task DraftWithCatalogIds_RestoresControllerSelections()
    {
        await _draftStore.SaveAsync("user-1", new ListingDraftModel
        {
            Step = ListingEditorStep.Location,
            Form = new ListingEditorFormState
            {
                TitleText = "Phòng mới",
                AddressLine = "12 Chu Văn An",
                ProvinceId = "19",
                ProvinceName = "Thái Nguyên",
                WardId = "W1",
                WardName = "Tân Thịnh",
                HamletId = "H1",
                HamletName = "Ngõ 5",
                HamletKind = AddressSubdivisionKind.Hamlet
            }
        });
        await _sut.InitializeAsync();

        await _sut.RestoreDraftCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressSelection.SelectedProvince?.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.AddressSelection.SelectedWard?.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.AddressSelection.SelectedHamlet?.HamletId, Is.EqualTo("H1"));
            Assert.That(_sut.ProvinceValueText, Is.EqualTo("Thái Nguyên"));
            Assert.That(_sut.WardValueText, Is.EqualTo("Tân Thịnh"));
            Assert.That(_sut.HamletValueText, Is.EqualTo("Ngõ 5"));
            Assert.That(_sut.ShowAreaReselectHint, Is.False);
        });
    }

    [Test]
    public async Task RestoreDraft_WhenWardLoadFails_KeepsCatalogIdsAndShowsPickerError()
    {
        _addressCatalog.ListWardsAsync("19", Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<AddressWardDto>>(
                new ApiException("x", (HttpStatusCode)0, ApiErrorCodes.NetworkError)));
        await _draftStore.SaveAsync("user-1", new ListingDraftModel
        {
            Step = ListingEditorStep.Location,
            Form = new ListingEditorFormState
            {
                TitleText = "Phòng mới",
                AddressLine = "12 Chu Văn An",
                ProvinceId = "19",
                ProvinceName = "Thái Nguyên",
                WardId = "W1",
                WardName = "Tân Thịnh",
                HamletId = "H1",
                HamletName = "Ngõ 5",
                HamletKind = AddressSubdivisionKind.Hamlet
            }
        });
        await _sut.InitializeAsync();

        await _sut.RestoreDraftCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.Form.ProvinceName, Is.EqualTo("Thái Nguyên"));
            Assert.That(_sut.Form.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.Form.WardName, Is.EqualTo("Tân Thịnh"));
            Assert.That(_sut.Form.HamletId, Is.EqualTo("H1"));
            Assert.That(_sut.Form.HamletName, Is.EqualTo("Ngõ 5"));
            Assert.That(_sut.AddressSelection.WardState, Is.EqualTo(AddressLoadState.Error));
        });

        await _sut.OpenWardPickerCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressPickerState, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.AddressPickerErrorMessage, Is.EqualTo("Could not load the address list. Please try again."));
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.Form.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.Form.HamletId, Is.EqualTo("H1"));
        });

        await _sut.SaveDraftAsync();
        var saved = await _draftStore.LoadAsync("user-1");

        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved!.Form.WardId, Is.EqualTo("W1"));
            Assert.That(saved.Form.HamletId, Is.EqualTo("H1"));
            Assert.That(saved.Form.HamletName, Is.EqualTo("Ngõ 5"));
        });
    }

    [Test]
    public async Task RestoreDraft_WhenProvinceLoadFails_PreservesCatalogIdsAndSavesThem()
    {
        _addressCatalog.ListProvincesAsync(true, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<AddressProvinceDto>>(
                new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError)));
        await _draftStore.SaveAsync("user-1", new ListingDraftModel
        {
            Step = ListingEditorStep.Location,
            Form = new ListingEditorFormState
            {
                TitleText = "Phòng mới",
                AddressLine = "12 Chu Văn An",
                ProvinceId = "19",
                ProvinceName = "Thái Nguyên",
                WardId = "W1",
                WardName = "Tân Thịnh",
                HamletId = "H1",
                HamletName = "Ngõ 5",
                HamletKind = AddressSubdivisionKind.Hamlet
            }
        });
        await _sut.InitializeAsync();

        await _sut.RestoreDraftCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressSelection.ProvinceState, Is.EqualTo(AddressLoadState.Error));
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.Form.ProvinceName, Is.EqualTo("Thái Nguyên"));
            Assert.That(_sut.Form.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.Form.WardName, Is.EqualTo("Tân Thịnh"));
            Assert.That(_sut.Form.HamletId, Is.EqualTo("H1"));
            Assert.That(_sut.Form.HamletName, Is.EqualTo("Ngõ 5"));
        });

        await _sut.SaveDraftAsync();
        var saved = await _draftStore.LoadAsync("user-1");

        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved!.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(saved.Form.WardId, Is.EqualTo("W1"));
            Assert.That(saved.Form.HamletId, Is.EqualTo("H1"));
        });
    }

    [Test]
    public async Task RestoreDraft_WhenProvinceLoadFails_RetryInPickerReconcilesSelectionFromDraft()
    {
        var provinceCalls = 0;
        _addressCatalog.ListProvincesAsync(true, Arg.Any<CancellationToken>())
            .Returns(_ => ++provinceCalls <= 2
                ? Task.FromException<IReadOnlyList<AddressProvinceDto>>(
                    new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError))
                : Task.FromResult<IReadOnlyList<AddressProvinceDto>>([ThaiNguyenProvince]));
        await SaveCatalogDraftAsync();
        await _sut.InitializeAsync();

        await _sut.RestoreDraftCommand.ExecuteAsync(null);
        await _sut.OpenProvincePickerCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressPickerState, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.AddressSelection.ProvinceState, Is.EqualTo(AddressLoadState.Error));
            Assert.That(_sut.AddressSelection.IsInitialized, Is.False);
            Assert.That(_sut.AddressSelection.SelectedProvince, Is.Null);
        });

        await _sut.RetryAddressPickerCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(provinceCalls, Is.EqualTo(3));
            Assert.That(_sut.AddressSelection.IsInitialized, Is.True);
            Assert.That(_sut.AddressPickerState, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.AddressPickerErrorMessage, Is.Empty);
            Assert.That(_sut.AddressSelection.SelectedProvince?.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.AddressSelection.SelectedWard?.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.AddressSelection.SelectedHamlet?.HamletId, Is.EqualTo("H1"));
            Assert.That(_sut.AddressPickerOptions.Single(option => option.Id == "19").IsSelected, Is.True);
            Assert.That(_sut.CanOpenWardPicker, Is.True);
            Assert.That(_sut.CanOpenHamletPicker, Is.True);
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.Form.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.Form.HamletId, Is.EqualTo("H1"));
        });
    }

    [Test]
    public async Task RestoreDraft_WhenWardLoadFails_RetryInPickerReconcilesSelectionFromDraft()
    {
        var wardCalls = 0;
        _addressCatalog.ListWardsAsync("19", Arg.Any<CancellationToken>())
            .Returns(_ => ++wardCalls == 1
                ? Task.FromException<IReadOnlyList<AddressWardDto>>(
                    new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError))
                : Task.FromResult<IReadOnlyList<AddressWardDto>>([TanThinhWard]));
        await SaveCatalogDraftAsync();
        await _sut.InitializeAsync();

        await _sut.RestoreDraftCommand.ExecuteAsync(null);
        await _sut.OpenWardPickerCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressPickerState, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.AddressSelection.WardState, Is.EqualTo(AddressLoadState.Error));
            Assert.That(_sut.AddressSelection.SelectedWard, Is.Null);
            Assert.That(_sut.CanOpenHamletPicker, Is.False);
        });

        await _sut.RetryAddressPickerCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(wardCalls, Is.EqualTo(2));
            Assert.That(_sut.AddressPickerState, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.AddressPickerErrorMessage, Is.Empty);
            Assert.That(_sut.AddressSelection.SelectedWard?.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.AddressSelection.SelectedHamlet?.HamletId, Is.EqualTo("H1"));
            Assert.That(_sut.AddressPickerOptions.Single(option => option.Id == "W1").IsSelected, Is.True);
            Assert.That(_sut.CanOpenHamletPicker, Is.True);
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.Form.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.Form.HamletId, Is.EqualTo("H1"));
        });

        await _sut.OpenHamletPickerCommand.ExecuteAsync(null);

        Assert.That(_sut.AddressPickerOptions.Single(option => option.Id == "H1").IsSelected, Is.True);
    }

    [Test]
    public async Task OpenProvincePicker_WhenProvinceLoadStillFails_KeepsRestoredCatalogIds()
    {
        _addressCatalog.ListProvincesAsync(true, Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<AddressProvinceDto>>(
                new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError)));
        await _draftStore.SaveAsync("user-1", new ListingDraftModel
        {
            Step = ListingEditorStep.Location,
            Form = new ListingEditorFormState
            {
                TitleText = "Phòng mới",
                AddressLine = "12 Chu Văn An",
                ProvinceId = "19",
                ProvinceName = "Thái Nguyên",
                WardId = "W1",
                WardName = "Tân Thịnh",
                HamletId = "H1",
                HamletName = "Ngõ 5",
                HamletKind = AddressSubdivisionKind.Hamlet
            }
        });
        await _sut.InitializeAsync();
        await _sut.RestoreDraftCommand.ExecuteAsync(null);

        await _sut.OpenProvincePickerCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressSelection.IsInitialized, Is.False);
            Assert.That(_sut.AddressPickerState, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.Form.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.Form.HamletId, Is.EqualTo("H1"));
            Assert.That(_sut.Form.HamletName, Is.EqualTo("Ngõ 5"));
        });
    }

    [Test]
    public async Task OpenProvincePicker_WhileDraftRestoreInFlight_PreservesRestoredIdsAndSavesThem()
    {
        // Two overlapping province requests: the draft restore starts the first one, opening the picker
        // starts the second and cancels the first. The first restore must not clear ids while the second
        // request is still Loading (H1/BR-ADDR-03), even if that second request then fails.
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstGate = new TaskCompletionSource<IReadOnlyList<AddressProvinceDto>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var secondGate = new TaskCompletionSource<IReadOnlyList<AddressProvinceDto>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var provinceCalls = 0;
        _addressCatalog.ListProvincesAsync(true, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            switch (Interlocked.Increment(ref provinceCalls))
            {
                case 1:
                    firstStarted.TrySetResult();
                    return firstGate.Task;
                case 2:
                    secondStarted.TrySetResult();
                    return secondGate.Task;
                default:
                    return Task.FromResult<IReadOnlyList<AddressProvinceDto>>([ThaiNguyenProvince]);
            }
        });
        await SaveCatalogDraftAsync();
        await _sut.InitializeAsync();

        var restoring = _sut.RestoreDraftCommand.ExecuteAsync(null);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var opening = _sut.OpenProvincePickerCommand.ExecuteAsync(null);
        await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Let the first (now cancelled) restore return while the picker request is still in flight.
        firstGate.SetResult([ThaiNguyenProvince]);
        await restoring.WaitAsync(TimeSpan.FromSeconds(5));

        // The picker request then fails: the already-restored ids must still be in the form and the draft.
        secondGate.SetException(new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError));
        await opening.WaitAsync(TimeSpan.FromSeconds(5));

        await _sut.SaveDraftAsync();
        var saved = await _draftStore.LoadAsync("user-1");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressSelection.ProvinceState, Is.EqualTo(AddressLoadState.Error));
            Assert.That(_sut.AddressPickerState, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.Form.ProvinceName, Is.EqualTo("Thái Nguyên"));
            Assert.That(_sut.Form.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.Form.WardName, Is.EqualTo("Tân Thịnh"));
            Assert.That(_sut.Form.HamletId, Is.EqualTo("H1"));
            Assert.That(_sut.Form.HamletName, Is.EqualTo("Ngõ 5"));
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved!.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(saved.Form.WardId, Is.EqualTo("W1"));
            Assert.That(saved.Form.HamletId, Is.EqualTo("H1"));
            Assert.That(saved.Form.HamletName, Is.EqualTo("Ngõ 5"));
        });
    }

    [Test]
    public async Task SelectingProvince_WhenWardLoadFails_ClearsStaleWardAndHamlet()
    {
        _addressCatalog.ListProvincesAsync(true, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressProvinceDto>>(
            [
                ThaiNguyenProvince,
                new AddressProvinceDto("20", "Lào Cai", "Lào Cai", "Province", true, true, 1)
            ]));
        _addressCatalog.ListWardsAsync("19", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressWardDto>>([TanThinhWard]));
        _addressCatalog.ListWardsAsync("20", Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<AddressWardDto>>(
                new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError)));
        await _sut.InitializeAsync();
        await ReachLocationAsync();
        await OpenAndSelectAsync(_sut.OpenProvincePickerCommand, "19");
        await OpenAndSelectAsync(_sut.OpenWardPickerCommand, "W1");
        await OpenAndSelectAsync(_sut.OpenHamletPickerCommand, "H1");

        await OpenAndSelectAsync(_sut.OpenProvincePickerCommand, "20");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("20"));
            Assert.That(_sut.AddressSelection.ProvinceState, Is.EqualTo(AddressLoadState.Loaded));
            Assert.That(_sut.AddressSelection.WardState, Is.EqualTo(AddressLoadState.Error));
            Assert.That(_sut.Form.WardId, Is.Null);
            Assert.That(_sut.Form.WardName, Is.Null);
            Assert.That(_sut.Form.Ward, Is.Empty);
            Assert.That(_sut.Form.HamletId, Is.Null);
            Assert.That(_sut.Form.HamletName, Is.Null);
            Assert.That(_sut.Form.HamletKind, Is.Null);
        });
    }

    [Test]
    public async Task SelectingWard_WhenHamletLoadFails_ClearsStaleHamlet()
    {
        _addressCatalog.ListWardsAsync("19", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressWardDto>>(
            [
                TanThinhWard,
                new AddressWardDto("W2", "19", "Phường Tích Lương", "Ward", true, 1)
            ]));
        _addressCatalog.ListHamletsAsync("W1", Arg.Any<AddressSubdivisionKind?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressHamletDto>>([HamletH1]));
        _addressCatalog.ListHamletsAsync("W2", Arg.Any<AddressSubdivisionKind?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<AddressHamletDto>>(
                new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError)));
        await _sut.InitializeAsync();
        await ReachLocationAsync();
        await OpenAndSelectAsync(_sut.OpenWardPickerCommand, "W1");
        await OpenAndSelectAsync(_sut.OpenHamletPickerCommand, "H1");

        await OpenAndSelectAsync(_sut.OpenWardPickerCommand, "W2");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Form.WardId, Is.EqualTo("W2"));
            Assert.That(_sut.Form.WardName, Is.EqualTo("Phường Tích Lương"));
            Assert.That(_sut.AddressSelection.HamletState, Is.EqualTo(AddressLoadState.Error));
            Assert.That(_sut.Form.HamletId, Is.Null);
            Assert.That(_sut.Form.HamletName, Is.Null);
            Assert.That(_sut.Form.HamletKind, Is.Null);
        });
    }

    [Test]
    public async Task OpenProvincePicker_AfterFailedRestoreAndSuccessfulReload_RestoresPreservedWardAndHamlet()
    {
        var provinceCalls = 0;
        _addressCatalog.ListProvincesAsync(true, Arg.Any<CancellationToken>())
            .Returns(_ => ++provinceCalls == 1
                ? Task.FromException<IReadOnlyList<AddressProvinceDto>>(
                    new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError))
                : Task.FromResult<IReadOnlyList<AddressProvinceDto>>([ThaiNguyenProvince]));
        await SaveCatalogDraftAsync();
        await _sut.InitializeAsync();

        await _sut.RestoreDraftCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressSelection.ProvinceState, Is.EqualTo(AddressLoadState.Error));
            Assert.That(_sut.Form.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.Form.HamletId, Is.EqualTo("H1"));
        });

        await _sut.OpenProvincePickerCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AddressPickerState, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.Form.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.Form.HamletId, Is.EqualTo("H1"));
            Assert.That(_sut.AddressSelection.SelectedWard?.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.AddressSelection.SelectedHamlet?.HamletId, Is.EqualTo("H1"));
        });
    }

    [Test]
    public async Task SelectingSameProvince_AfterWardLoadFailure_RestoresPreservedWardAndHamlet()
    {
        var wardCalls = 0;
        _addressCatalog.ListWardsAsync("19", Arg.Any<CancellationToken>())
            .Returns(_ => ++wardCalls <= 2
                ? Task.FromException<IReadOnlyList<AddressWardDto>>(
                    new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError))
                : Task.FromResult<IReadOnlyList<AddressWardDto>>([TanThinhWard]));
        await SaveCatalogDraftAsync();
        await _sut.InitializeAsync();
        await _sut.RestoreDraftCommand.ExecuteAsync(null);

        await _sut.OpenProvincePickerCommand.ExecuteAsync(null);
        var provinceOption = _sut.AddressPickerOptions.First(item => item.Id == "19");
        await _sut.SelectAddressPickerOptionCommand.ExecuteAsync(provinceOption);

        Assert.Multiple(() =>
        {
            Assert.That(wardCalls, Is.EqualTo(3));
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.Form.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.Form.WardName, Is.EqualTo("Tân Thịnh"));
            Assert.That(_sut.Form.HamletId, Is.EqualTo("H1"));
            Assert.That(_sut.Form.HamletName, Is.EqualTo("Ngõ 5"));
            Assert.That(_sut.AddressSelection.SelectedWard?.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.AddressSelection.SelectedHamlet?.HamletId, Is.EqualTo("H1"));
        });
    }

    [Test]
    public async Task SelectingSameWard_AfterHamletLoadFailure_RestoresPreservedHamlet()
    {
        var hamletCalls = 0;
        _addressCatalog.ListHamletsAsync("W1", Arg.Any<AddressSubdivisionKind?>(), Arg.Any<CancellationToken>())
            .Returns(_ => ++hamletCalls == 1
                ? Task.FromException<IReadOnlyList<AddressHamletDto>>(
                    new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError))
                : Task.FromResult<IReadOnlyList<AddressHamletDto>>([HamletH1, StreetS1]));
        await SaveCatalogDraftAsync();
        await _sut.InitializeAsync();
        await _sut.RestoreDraftCommand.ExecuteAsync(null);

        await OpenAndSelectAsync(_sut.OpenWardPickerCommand, "W1");

        Assert.Multiple(() =>
        {
            Assert.That(hamletCalls, Is.EqualTo(2));
            Assert.That(_sut.Form.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.Form.HamletId, Is.EqualTo("H1"));
            Assert.That(_sut.Form.HamletName, Is.EqualTo("Ngõ 5"));
            Assert.That(_sut.AddressSelection.SelectedHamlet?.HamletId, Is.EqualTo("H1"));
        });
    }

    [Test]
    public async Task RestoreDraft_WithUnknownProvince_ClearsFormProvince()
    {
        await SaveCatalogDraftAsync("99", "Tỉnh không tồn tại");
        await _sut.InitializeAsync();

        await _sut.RestoreDraftCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Form.ProvinceId, Is.Null);
            Assert.That(_sut.Form.ProvinceName, Is.Null);
            Assert.That(_sut.Form.WardId, Is.Null);
            Assert.That(_sut.Form.HamletId, Is.Null);
            Assert.That(_sut.Form.District, Is.EqualTo(ListingEditorFormState.DefaultDistrict));
        });
    }

    [Test]
    public async Task CultureChange_KeepsAddressIdsAndUpdatesLabels()
    {
        await _sut.InitializeAsync();
        await ReachLocationAsync();
        await OpenAndSelectAsync(_sut.OpenWardPickerCommand, "W1");
        var englishLabel = _sut.ProvinceLabelText;

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.Form.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.ProvinceValueText, Is.EqualTo("Thái Nguyên"));
            Assert.That(_sut.ProvinceLabelText, Is.Not.EqualTo(englishLabel));
            Assert.That(_sut.ProvinceLabelText, Is.EqualTo(AppResources.GetString("ListingEditor_Location_Province")));
            Assert.That(_sut.AddressPickerTitle, Is.EqualTo(AppResources.GetString("ListingEditor_AddressPicker_TitleWard")));
        });
    }

    [Test]
    public async Task ReviewAddressValue_OrdersAddressLineHamletWardProvince()
    {
        await _draftStore.SaveAsync("user-1", new ListingDraftModel
        {
            Step = ListingEditorStep.Location,
            Form = new ListingEditorFormState
            {
                AddressLine = "12 Chu Văn An",
                ProvinceId = "19",
                ProvinceName = "Thái Nguyên",
                WardId = "W1",
                WardName = "Tân Thịnh",
                HamletId = "H1",
                HamletName = "Ngõ 5",
                HamletKind = AddressSubdivisionKind.Hamlet
            }
        });
        await _sut.InitializeAsync();
        await _sut.RestoreDraftCommand.ExecuteAsync(null);

        Assert.That(_sut.ReviewAddressValue, Is.EqualTo("12 Chu Văn An, Ngõ 5, Tân Thịnh, Thái Nguyên"));
    }

    [Test]
    public async Task BackToLocation_AfterDraftRestoredAtAmenities_LoadsCatalogAndEnablesWardPicker()
    {
        await _draftStore.SaveAsync("user-1", new ListingDraftModel
        {
            Step = ListingEditorStep.Amenities,
            Form = new ListingEditorFormState
            {
                AddressLine = "12 Chu Văn An",
                ProvinceId = "19",
                ProvinceName = "Thái Nguyên",
                WardId = "W1",
                WardName = "Tân Thịnh",
                Latitude = 21.5851,
                Longitude = 105.8066,
                HasConfirmedPin = true
            }
        });
        await _sut.InitializeAsync();
        await _sut.RestoreDraftCommand.ExecuteAsync(null);

        Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Amenities));
        await _addressCatalog.DidNotReceive().ListProvincesAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>());

        await _sut.BackCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Location));
            Assert.That(_sut.AddressSelection.IsInitialized, Is.True);
            Assert.That(_sut.CanOpenWardPicker, Is.True);
            Assert.That(_sut.Form.WardId, Is.EqualTo("W1"));
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.WardValueText, Is.EqualTo("Tân Thịnh"));
        });
        await _addressCatalog.Received(1).ListProvincesAsync(true, Arg.Any<CancellationToken>());
        await _addressCatalog.Received(1).ListWardsAsync("19", Arg.Any<CancellationToken>());
    }

    private async Task OpenAndSelectAsync(IAsyncRelayCommand openPicker, string optionId)
    {
        await openPicker.ExecuteAsync(null);
        var option = _sut.AddressPickerOptions.First(item => item.Id == optionId);
        await _sut.SelectAddressPickerOptionCommand.ExecuteAsync(option);
    }

    private Task SaveCatalogDraftAsync(string provinceId = "19", string provinceName = "Thái Nguyên") =>
        _draftStore.SaveAsync("user-1", new ListingDraftModel
        {
            Step = ListingEditorStep.Location,
            Form = new ListingEditorFormState
            {
                TitleText = "Phòng mới",
                AddressLine = "12 Chu Văn An",
                ProvinceId = provinceId,
                ProvinceName = provinceName,
                WardId = "W1",
                WardName = "Tân Thịnh",
                HamletId = "H1",
                HamletName = "Ngõ 5",
                HamletKind = AddressSubdivisionKind.Hamlet
            }
        });

    // ----- Draft (UC-30 A1, BR-MED-03) --------------------------------------------------------------

    [Test]
    public async Task Initialize_WithStoredDraft_OffersRestore()
    {
        var draft = new ListingDraftModel
        {
            Step = ListingEditorStep.Details,
            Form = new ListingEditorFormState { TitleText = "Phòng đã lưu" }
        };
        await _draftStore.SaveAsync("user-1", draft);

        await _sut.InitializeAsync();

        Assert.That(_sut.HasDraftToRestore, Is.True);
        Assert.That(_sut.DraftRestoreTitle, Is.EqualTo("Resume your draft?"));
    }

    [Test]
    public async Task RestoreDraft_AppliesFormAndPhotos()
    {
        var storedPhoto = CreatePickedPhoto("draft-photo.jpg");
        var draft = new ListingDraftModel
        {
            Step = ListingEditorStep.Location,
            Form = new ListingEditorFormState
            {
                TitleText = "Phòng đã lưu",
                RoomType = RoomType.BoardingRoom,
                MonthlyRentVnd = 2_500_000,
                AddressLine = "12 Chu Văn An",
                Ward = "Tân Thịnh",
                District = "TP. Thái Nguyên"
            },
            Photos =
            [
                new ListingDraftPhotoEntry
                {
                    LocalId = "local-1",
                    StoredFilePath = storedPhoto.LocalFilePath,
                    FileName = storedPhoto.FileName,
                    ContentType = storedPhoto.ContentType,
                    SizeBytes = storedPhoto.SizeBytes,
                    Width = storedPhoto.Width,
                    Height = storedPhoto.Height,
                    Kind = PhotoKind.Standard,
                    UploadedPhotoId = "photo-old",
                    UploadedAtUtc = FixedUtcNow.AddHours(-1),
                    IsCover = true,
                    DisplayOrder = 0
                }
            ]
        };
        await _draftStore.SaveAsync("user-1", draft);
        await _sut.InitializeAsync();

        await _sut.RestoreDraftCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.HasDraftToRestore, Is.False);
            Assert.That(_sut.TitleText, Is.EqualTo("Phòng đã lưu"));
            Assert.That(_sut.SelectedRoomType, Is.EqualTo(RoomType.BoardingRoom));
            Assert.That(_sut.Form.MonthlyRentVnd, Is.EqualTo(2_500_000));
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Location));
            Assert.That(_sut.Photos, Has.Count.EqualTo(1));
            Assert.That(_sut.Photos[0].UploadedPhotoId, Is.EqualTo("photo-old"));
            Assert.That(_sut.Photos[0].UploadStatus, Is.EqualTo(PhotoUploadStatus.Uploaded));
        });
    }

    [Test]
    public async Task RestoreDraft_WithExpiredUpload_ReuploadsFromLocalCopy()
    {
        var storedPhoto = CreatePickedPhoto("expired.jpg");
        var draft = new ListingDraftModel
        {
            Step = ListingEditorStep.Photos,
            Form = new ListingEditorFormState(),
            Photos =
            [
                new ListingDraftPhotoEntry
                {
                    LocalId = "local-1",
                    StoredFilePath = storedPhoto.LocalFilePath,
                    FileName = storedPhoto.FileName,
                    ContentType = storedPhoto.ContentType,
                    SizeBytes = storedPhoto.SizeBytes,
                    Width = storedPhoto.Width,
                    Height = storedPhoto.Height,
                    Kind = PhotoKind.Standard,
                    UploadedPhotoId = "photo-expired",
                    UploadedAtUtc = FixedUtcNow.AddHours(-24),
                    IsCover = true,
                    DisplayOrder = 0
                }
            ]
        };
        await _draftStore.SaveAsync("user-1", draft);
        await _sut.InitializeAsync();

        await _sut.RestoreDraftCommand.ExecuteAsync(null);
        await _sut.WaitForUploadsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Photos[0].UploadStatus, Is.EqualTo(PhotoUploadStatus.Uploaded));
            Assert.That(_sut.Photos[0].UploadedPhotoId, Is.Not.EqualTo("photo-expired"));
        });
    }

    [Test]
    public async Task DiscardDraft_DeletesStoredDraft()
    {
        await _draftStore.SaveAsync("user-1", new ListingDraftModel { Form = new ListingEditorFormState() });
        await _sut.InitializeAsync();

        await _sut.DiscardDraftCommand.ExecuteAsync(null);

        Assert.That(_sut.HasDraftToRestore, Is.False);
        Assert.That(await _draftStore.LoadAsync("user-1"), Is.Null);
    }

    [Test]
    public async Task SaveDraftAsync_WritesCurrentStepAndValues()
    {
        await _sut.InitializeAsync();
        FillValidDetails();
        _sut.CurrentStep = ListingEditorStep.Details;

        await _sut.SaveDraftAsync();

        var saved = await _draftStore.LoadAsync("user-1");
        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.Not.Null);
            Assert.That(saved!.Step, Is.EqualTo(ListingEditorStep.Details));
            Assert.That(saved.Form.TitleText, Is.EqualTo("Phòng sạch gần ICTU"));
            Assert.That(saved.Form.MonthlyRentVnd, Is.EqualTo(2_500_000));
            Assert.That(_sut.LastDraftSavedAtUtc, Is.Not.Null);
        });
    }

    // ----- Submit (UC-30, plan §1.5) ----------------------------------------------------------------

    [Test]
    public async Task Submit_WithInvalidForm_DoesNotCallCreate()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        _sut.TitleText = "x";

        await _sut.SubmitCommand.ExecuteAsync(null);

        await _gateway.DidNotReceive().CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitted, Is.False);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("Please check the values you entered."));
            Assert.That(_sut.TitleError, Is.EqualTo("Title must be 10 to 100 characters."));
        });
    }

    [Test]
    public async Task Submit_ValidForm_CreatesAvailableListingAndShowsSuccess()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        UpsertListingRequest? captured = null;
        _gateway.CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                captured = call.Arg<UpsertListingRequest>();
                return new MyListingDetailDto(
                    "room-1", ListingStatus.Available, null, false, true, false, 1,
                    captured, [], null, FixedUtcNow, FixedUtcNow, FixedUtcNow);
            });

        Assert.That(_sut.CanSubmit, Is.True);
        await _sut.SubmitCommand.ExecuteAsync(null);
        var draftAfterSubmit = await _draftStore.LoadAsync("user-1");

        Assert.Multiple(() =>
        {
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.Title, Is.EqualTo("Phòng sạch gần ICTU"));
            Assert.That(captured.PhotoIds, Has.Count.EqualTo(3));
            Assert.That(captured.PhotoIds[0], Is.EqualTo(_sut.Photos[0].UploadedPhotoId));
            Assert.That(captured.HouseRules, Is.Null);
            Assert.That(captured.Utilities!.WaterPriceUnit, Is.EqualTo(WaterPriceUnit.PerCubicMeter));
            Assert.That(_sut.IsSubmitted, Is.True);
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Submitted));
            Assert.That(_sut.SubmittedListingId, Is.EqualTo("room-1"));
            Assert.That(draftAfterSubmit, Is.Null);
        });
    }

    [Test]
    public async Task Submit_NetworkError_KeepsDraftAndRechecksBeforeCreatingAgain()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        _gateway.CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError)));

        await _sut.SubmitCommand.ExecuteAsync(null);
        var draftAfterFailure = await _draftStore.LoadAsync("user-1");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitted, Is.False);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("No internet connection. Your draft is safe; please try again."));
            Assert.That(draftAfterFailure, Is.Not.Null);
        });

        _gateway.ListMyListingsAsync(ListingStatus.Available, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedMyListings(
                [
                    new MyListingSummaryDto(
                        "room-existing", "Phòng sạch gần ICTU", ListingStatus.Available, null, false, true,
                        null, 2_500_000, FixedUtcNow.AddMinutes(1), FixedUtcNow.AddMinutes(1))
                ],
                1, 1, 20, new Dictionary<ListingStatus, int>()));

        await _sut.SubmitCommand.ExecuteAsync(null);

        await _gateway.Received(1).CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitted, Is.True);
            Assert.That(_sut.SubmittedListingId, Is.EqualTo("room-existing"));
        });
    }

    [Test]
    public async Task Submit_ServerValidationError_ShowsLocalizedMessage()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        _gateway.CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("bad request", HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed)));

        await _sut.SubmitCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitted, Is.False);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("Please check the values you entered."));
            Assert.That(_sut.IsReviewStep, Is.True);
        });
    }

    [Test]
    public async Task Submit_ServerValidationErrors_MapToFieldsAndJumpToFirstAffectedStep()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        _gateway.CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("bad request", HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed,
                    new Dictionary<string, string[]>
                    {
                        ["Title"] = ["raw server text must never be shown"],
                        ["MonthlyRentVnd"] = ["raw server text"],
                        ["Address.AddressLine"] = ["raw server text"]
                    })));

        await _sut.SubmitCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitted, Is.False);
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Details));
            Assert.That(_sut.TitleError, Is.EqualTo("Please check the values you entered."));
            Assert.That(_sut.TitleError, Does.Not.Contain("raw server text"));
            Assert.That(_sut.RentError, Is.EqualTo("Please check the values you entered."));
            Assert.That(_sut.AddressError, Is.EqualTo("Please check the values you entered."));
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("Please check the values you entered."));
        });
        await _gateway.Received(1).CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Submit_InvalidAddressSelection_ClearsWardAndShowsLocalizedErrorOnLocationStep()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        _gateway.CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("invalid address", HttpStatusCode.BadRequest, ProblemCodes.InvalidAddressSelection)));

        await _sut.SubmitCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitted, Is.False);
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Location));
            Assert.That(_sut.Form.WardId, Is.Null);
            Assert.That(_sut.Form.WardName, Is.Null);
            Assert.That(_sut.Form.Ward, Is.Empty);
            Assert.That(_sut.Form.HamletId, Is.Null);
            Assert.That(_sut.Form.ProvinceId, Is.EqualTo("19"));
            Assert.That(_sut.Form.AddressLine, Is.EqualTo("12 Chu Văn An"));
            Assert.That(_sut.Form.HasConfirmedPin, Is.True);
            Assert.That(_sut.WardError, Is.EqualTo("That address selection is not valid. Please choose again."));
            Assert.That(_sut.WardError, Does.Not.Contain("invalid address"));
            Assert.That(_sut.SubmitErrorMessage, Is.Empty);
        });
    }

    [Test]
    public async Task Submit_UnsupportedListingProvince_ClearsAddressAndShowsLocalizedErrorOnLocationStep()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        _gateway.CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("unsupported", HttpStatusCode.BadRequest, ProblemCodes.UnsupportedListingProvince)));

        await _sut.SubmitCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitted, Is.False);
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Location));
            Assert.That(_sut.Form.ProvinceId, Is.Null);
            Assert.That(_sut.Form.ProvinceName, Is.Null);
            Assert.That(_sut.Form.WardId, Is.Null);
            Assert.That(_sut.Form.WardName, Is.Null);
            Assert.That(_sut.Form.District, Is.EqualTo(ListingEditorFormState.DefaultDistrict));
            Assert.That(_sut.Form.AddressLine, Is.EqualTo("12 Chu Văn An"));
            Assert.That(_sut.Form.HasConfirmedPin, Is.True);
            Assert.That(_sut.ProvinceError, Is.EqualTo("Listings can only be posted in Thái Nguyên."));
            Assert.That(_sut.ProvinceError, Does.Not.Contain("unsupported"));
            Assert.That(_sut.SubmitErrorMessage, Is.Empty);
        });
    }

    [Test]
    public async Task Submit_UnsupportedListingProvince_ReloadsProvincesAndDropsTheRejectedOption()
    {
        var stale = new AddressProvinceDto("99", "Tỉnh cũ", "Tỉnh cũ", "Province", true, true, 0);
        var provinceCalls = 0;
        _addressCatalog.ListProvincesAsync(true, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            provinceCalls++;
            return Task.FromResult<IReadOnlyList<AddressProvinceDto>>(
                provinceCalls == 1 ? [ThaiNguyenProvince, stale] : [ThaiNguyenProvince]);
        });
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        _gateway.CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("unsupported", HttpStatusCode.BadRequest, ProblemCodes.UnsupportedListingProvince)));

        await _sut.SubmitCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.CurrentStep, Is.EqualTo(ListingEditorStep.Location));
            Assert.That(_sut.ProvinceError, Is.EqualTo("Listings can only be posted in Thái Nguyên."));
            Assert.That(_sut.Form.ProvinceId, Is.Null);
            Assert.That(
                _sut.AddressSelection.Provinces.Select(province => province.ProvinceId),
                Is.EqualTo(new[] { "19" }));
        });
        await _addressCatalog.Received(2).ListProvincesAsync(true, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Submit_Unauthorized_SavesDraftKeepsFormAndAsksSignInOnce()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        _sut.TitleText = "Phòng sạch gần ICTU mới";
        _gateway.CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("unauthorized", HttpStatusCode.Unauthorized, ProblemCodes.InvalidToken)));

        await _sut.SubmitCommand.ExecuteAsync(null);

        var draft = await _draftStore.LoadAsync("user-1");
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitted, Is.False);
            Assert.That(_sut.TitleText, Is.EqualTo("Phòng sạch gần ICTU mới"));
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("Your session expired. Your draft is safe – sign in again to publish."));
            Assert.That(draft, Is.Not.Null);
            Assert.That(draft!.Form.TitleText, Is.EqualTo("Phòng sạch gần ICTU mới"));
        });
        await _navigation.Received(1).RequireSignInAsync(AppRoutes.ListingEditor);
    }

    [Test]
    public async Task Submit_DuplicateRoom_ShowsLocalizedConflictMessage()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        _gateway.CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("conflict", HttpStatusCode.Conflict, ProblemCodes.DuplicateRoom)));

        await _sut.SubmitCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitted, Is.False);
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("You already have a listing with the same details."));
        });
    }

    [Test]
    public async Task Submit_LandlordNotApproved_SwitchesToUnverifiedAndKeepsDraft()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        _gateway.CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("forbidden", HttpStatusCode.Forbidden, ProblemCodes.LandlordNotApproved)));

        await _sut.SubmitCommand.ExecuteAsync(null);

        var draft = await _draftStore.LoadAsync("user-1");
        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitted, Is.False);
            Assert.That(_sut.AccessState, Is.EqualTo(ListingEditorAccessState.UnverifiedLandlord));
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("Landlord account is pending approval."));
            Assert.That(draft, Is.Not.Null);
        });
    }

    [Test]
    public async Task Upload_LandlordNotApproved_SwitchesToUnverifiedAndFailsTile()
    {
        await _sut.InitializeAsync();
        _gateway.UploadPhotoAsync(
                Arg.Any<Stream>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<PhotoKind>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PhotoUploadDto>(
                new ApiException("forbidden", HttpStatusCode.Forbidden, ProblemCodes.LandlordNotApproved)));

        await PickPhotosAsync(1);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AccessState, Is.EqualTo(ListingEditorAccessState.UnverifiedLandlord));
            Assert.That(_sut.Photos[0].UploadStatus, Is.EqualTo(PhotoUploadStatus.Failed));
            Assert.That(_sut.PhotosErrorMessage, Is.EqualTo("Landlord account is pending approval."));
        });
    }

    [Test]
    public async Task Submit_TappedTwice_OnlyOneCreateRequest()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        var gate = new TaskCompletionSource<MyListingDetailDto>();
        _gateway.CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => gate.Task);

        var first = _sut.SubmitCommand.ExecuteAsync(null);
        var second = _sut.SubmitCommand.ExecuteAsync(null);
        gate.SetResult(new MyListingDetailDto(
            "room-1", ListingStatus.Available, null, false, true, false, 1,
            null!, [], null, FixedUtcNow, FixedUtcNow, FixedUtcNow));
        await Task.WhenAll(first, second);

        await _gateway.Received(1).CreateListingAsync(Arg.Any<UpsertListingRequest>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task CanSubmit_IsFalseWhileAnUploadIsPending()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();

        _sut.Photos[0].UploadStatus = PhotoUploadStatus.Queued;

        Assert.That(_sut.CanSubmit, Is.False);
    }

    // ----- Localization and navigation --------------------------------------------------------------

    [Test]
    public async Task CultureChange_RefreshesLocalizedText()
    {
        await _sut.InitializeAsync();

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.StepLabelText, Is.EqualTo("Bước 1/4 · Ảnh"));
            Assert.That(_sut.ContinueText, Is.EqualTo("Tiếp tục"));
            Assert.That(_sut.HeaderTitleText, Is.EqualTo("Đăng tin – ảnh"));
        });
    }

    [Test]
    public async Task CultureChange_RefreshesChipLabelsAndPhotoStatusText()
    {
        await _sut.InitializeAsync();
        await PickPhotosAsync(3);
        var roomType = _sut.RoomTypes.First(option => option.Value == RoomType.BoardingRoom);
        var furnishing = _sut.Furnishings.First(option => option.Value == Furnishing.Full);
        var waterUnit = _sut.WaterUnits.First(option => option.Value == WaterPriceUnit.PerPerson);
        var amenity = _sut.Amenities.First(item => item.Value == Amenity.AirConditioner);
        var safety = _sut.SafetyFeatures.First(item => item.Value == SafetyFeature.Cctv);
        var photo = _sut.Photos[0];
        var photoChanges = new List<string?>();
        photo.PropertyChanged += (_, e) => photoChanges.Add(e.PropertyName);

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(roomType.Label, Is.EqualTo("Phòng trọ"));
            Assert.That(furnishing.Label, Is.EqualTo("Đầy đủ"));
            Assert.That(waterUnit.Label, Is.EqualTo("Theo người"));
            Assert.That(amenity.Label, Is.EqualTo("Điều hòa"));
            Assert.That(safety.Label, Is.EqualTo("Camera giám sát tại lối vào"));
            Assert.That(AppResources.GetString(photo.UploadStatusKey), Is.EqualTo("Đã tải lên"));
            Assert.That(photoChanges, Does.Contain(nameof(ListingPhotoItem.UploadStatusKey)));
            Assert.That(photoChanges, Does.Contain(nameof(ListingPhotoItem.ErrorText)));
        });
    }

    [Test]
    public async Task SubmitErrorMessage_LocalValidation_RefreshesOnCultureChange()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();
        _sut.TitleText = "x";
        await _sut.SubmitCommand.ExecuteAsync(null);
        Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("Please check the values you entered."));

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.That(_sut.SubmitErrorMessage, Is.EqualTo("Vui lòng kiểm tra lại các giá trị đã nhập."));
    }

    [Test]
    public async Task Review_ShowsDescriptionOccupantsAvailableFromAndCover()
    {
        await _sut.InitializeAsync();
        await ReachReviewAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.ReviewDescriptionValue, Is.EqualTo("Có ban công và chỗ để xe."));
            Assert.That(_sut.ReviewOccupantsValue, Is.EqualTo("2"));
            Assert.That(_sut.ReviewAvailableFromValue, Is.EqualTo("Not set"));
            Assert.That(_sut.HasReviewCoverPhoto, Is.True);
            Assert.That(_sut.ReviewCoverPhotoPath, Is.EqualTo(_sut.Photos[0].LocalFilePath));
            Assert.That(_sut.ReviewPhotoSummaryValue, Is.EqualTo("3 standard photos, 0 photos 360°"));
        });
    }

    [Test]
    public async Task SelectRoomType_RaisesReviewRoomTypeValueChange()
    {
        await _sut.InitializeAsync();
        var raised = new List<string?>();
        _sut.PropertyChanged += (_, args) => raised.Add(args.PropertyName);
        var option = _sut.RoomTypes.First(item => item.Value == RoomType.WholeHouse);

        _sut.SelectRoomTypeCommand.Execute(option);

        Assert.Multiple(() =>
        {
            Assert.That(raised, Does.Contain(nameof(ListingEditorPageModel.ReviewRoomTypeValue)));
            Assert.That(_sut.ReviewRoomTypeValue, Is.EqualTo("Whole house"));
        });
    }

    [Test]
    public async Task SelectFurnishing_RaisesReviewFurnishingValueChange()
    {
        await _sut.InitializeAsync();
        var raised = new List<string?>();
        _sut.PropertyChanged += (_, args) => raised.Add(args.PropertyName);
        var option = _sut.Furnishings.First(item => item.Value == Furnishing.Full);

        _sut.SelectFurnishingCommand.Execute(option);

        Assert.Multiple(() =>
        {
            Assert.That(raised, Does.Contain(nameof(ListingEditorPageModel.ReviewFurnishingValue)));
            Assert.That(_sut.ReviewFurnishingValue, Is.EqualTo("Full"));
        });
    }

    [Test]
    public async Task DepositText_RaisesReviewDepositValueChange()
    {
        await _sut.InitializeAsync();
        var raised = new List<string?>();
        _sut.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        _sut.DepositText = "2500000";

        Assert.Multiple(() =>
        {
            Assert.That(raised, Does.Contain(nameof(ListingEditorPageModel.ReviewDepositValue)));
            Assert.That(_sut.ReviewDepositValue, Is.EqualTo("2,500,000 ₫"));
        });
    }

    [Test]
    public async Task AreaText_RaisesReviewAreaValueChange()
    {
        await _sut.InitializeAsync();
        var raised = new List<string?>();
        _sut.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        _sut.AreaText = "25";

        Assert.Multiple(() =>
        {
            Assert.That(raised, Does.Contain(nameof(ListingEditorPageModel.ReviewAreaValue)));
            Assert.That(_sut.ReviewAreaValue, Is.EqualTo("25 m²"));
        });
    }

    [Test]
    public async Task MoneyTexts_ShowLiveFormattedDisplayAndSwitchCulture()
    {
        await _sut.InitializeAsync();
        _sut.RentText = "2500000";
        _sut.DepositText = "2500000";
        _sut.ElectricityText = "3500";
        _sut.WaterText = "25000";
        _sut.InternetText = "100000";
        _sut.ParkingText = "50000";

        Assert.Multiple(() =>
        {
            Assert.That(_sut.RentDisplay, Is.EqualTo("2,500,000 ₫"));
            Assert.That(_sut.DepositDisplay, Is.EqualTo("2,500,000 ₫"));
            Assert.That(_sut.ElectricityDisplay, Is.EqualTo("3,500 ₫"));
            Assert.That(_sut.ParkingDisplay, Is.EqualTo("50,000 ₫"));
        });

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.RentDisplay, Is.EqualTo("2.500.000 ₫"));
            Assert.That(_sut.WaterDisplay, Is.EqualTo("25.000 ₫"));
            Assert.That(_sut.InternetDisplay, Is.EqualTo("100.000 ₫"));
        });
    }

    [Test]
    public async Task EditingBeforeRestore_DismissesDraftPrompt()
    {
        await _draftStore.SaveAsync("user-1", new ListingDraftModel
        {
            Step = ListingEditorStep.Details,
            Form = new ListingEditorFormState { TitleText = "Bản nháp cũ" }
        });
        await _sut.InitializeAsync();
        Assert.That(_sut.HasDraftToRestore, Is.True);

        _sut.TitleText = "Phòng mới đang gõ";

        Assert.That(_sut.HasDraftToRestore, Is.False);

        await _sut.RestoreDraftCommand.ExecuteAsync(null);

        Assert.That(_sut.TitleText, Is.EqualTo("Phòng mới đang gõ"));
    }

    [Test]
    public async Task Close_SavesDraftAndNavigatesBack()
    {
        await _sut.InitializeAsync();
        FillValidDetails();

        await _sut.CloseCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoBackAsync();
        Assert.That(await _draftStore.LoadAsync("user-1"), Is.Not.Null);
    }

    [Test]
    public async Task Done_AfterSubmit_GoesToMyListingsTab()
    {
        await _sut.DoneCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoToTabAsync(AppRoutes.MyListings);
    }

    [Test]
    public async Task SignIn_WhenSignInSucceeds_InitializesEditor()
    {
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(false);
        await _sut.InitializeAsync();
        Assert.That(_sut.IsGuest, Is.True);

        _navigation.RequireSignInAsync(AppRoutes.ListingEditor).Returns(true);
        _sessionStore.HasValidTokenAsync(Arg.Any<CancellationToken>()).Returns(true);

        await _sut.SignInCommand.ExecuteAsync(null);

        Assert.That(_sut.AccessState, Is.EqualTo(ListingEditorAccessState.Ready));
    }

    // ----- Helpers ----------------------------------------------------------------------------------

    private ListingEditorPageModel CreateSut() =>
        new(_gateway, _sessionStore, _draftStore, _photoPicker, _campusSelection, _navigation, _addressCatalog, _time);

    private void UseAddressCatalog()
    {
        _addressCatalog.ListProvincesAsync(true, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressProvinceDto>>([ThaiNguyenProvince]));
        _addressCatalog.ListWardsAsync("19", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressWardDto>>([TanThinhWard]));
        _addressCatalog.ListHamletsAsync("W1", Arg.Any<AddressSubdivisionKind?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressHamletDto>>([HamletH1, StreetS1]));
    }

    private static AddressProvinceDto ThaiNguyenProvince =>
        new("19", "Thái Nguyên", "Thái Nguyên", "Province", true, true, 0);

    private static AddressWardDto TanThinhWard =>
        new("W1", "19", "Tân Thịnh", "Ward", true, 0);

    private static AddressHamletDto HamletH1 =>
        new("H1", "W1", "Ngõ 5", AddressSubdivisionKind.Hamlet, true, 0);

    private static AddressHamletDto StreetS1 =>
        new("S1", "W1", "Đường Lương Ngọc Quyến", AddressSubdivisionKind.Street, true, 1);

    private static UserProfileDto CreateProfile(string role = "Landlord", bool isVerified = true) => new(
        "user-1", "landlord@ictu.edu.vn", "Nguyễn Văn Chủ Trọ", role, "Password", null, null, isVerified,
        new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

    private PickedPhotoFile CreatePickedPhoto(
        string fileName, int width = 1200, int height = 800, string contentType = "image/jpeg")
    {
        var path = Path.Combine(_pickRoot, $"{Guid.NewGuid():N}-{fileName}");
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes("fake-image-bytes"));
        return new PickedPhotoFile(path, fileName, contentType, 1024, width, height);
    }

    private async Task PickPhotosAsync(int count)
    {
        _pickedFiles.AddRange(Enumerable.Range(0, count).Select(index => CreatePickedPhoto($"photo-{index}.jpg")));
        await _sut.PickPhotosCommand.ExecuteAsync(null);
        await _sut.WaitForUploadsAsync();
    }

    private async Task ReachDetailsAsync()
    {
        await PickPhotosAsync(3);
        await _sut.ContinueCommand.ExecuteAsync(null);
    }

    private async Task ReachLocationAsync()
    {
        await ReachDetailsAsync();
        FillValidDetails();
        await _sut.ContinueCommand.ExecuteAsync(null);
    }

    private async Task ReachAmenitiesAsync()
    {
        await ReachLocationAsync();
        ConfirmDefaultPin();
        await _sut.ContinueCommand.ExecuteAsync(null);
    }

    private async Task ReachReviewAsync()
    {
        await ReachAmenitiesAsync();
        FillValidCosts();
        await _sut.ContinueCommand.ExecuteAsync(null);
    }

    private void FillValidDetails()
    {
        _sut.TitleText = "Phòng sạch gần ICTU";
        _sut.DescriptionText = "Có ban công và chỗ để xe.";
        _sut.SelectedRoomType = RoomType.BoardingRoom;
        _sut.SelectedFurnishing = Furnishing.Basic;
        _sut.RentText = "2500000";
        _sut.DepositText = "2500000";
        _sut.AreaText = "25";
        _sut.MaxOccupants = 2;
    }

    private void FillValidCosts()
    {
        _sut.AddressLine = "12 Chu Văn An";
        _sut.Ward = "Tân Thịnh";
        _sut.District = "TP. Thái Nguyên";
        _sut.Form.ProvinceId = "19";
        _sut.Form.ProvinceName = "Thái Nguyên";
        _sut.Form.WardId = "W1";
        _sut.Form.WardName = "Tân Thịnh";
        _sut.ElectricityText = "3500";
        _sut.WaterText = "25000";
        _sut.InternetText = "100000";
        _sut.ParkingText = "50000";
    }

    private void ConfirmDefaultPin()
    {
        _sut.AddressLine = "12 Chu Văn An";
        _sut.Ward = "Tân Thịnh";
        _sut.District = "TP. Thái Nguyên";
        _sut.Form.ProvinceId = "19";
        _sut.Form.ProvinceName = "Thái Nguyên";
        _sut.Form.WardId = "W1";
        _sut.Form.WardName = "Tân Thịnh";
        _sut.TapMapCommand.Execute(new MapTap(new GeoPoint(21.5851, 105.8066), 50));
        _sut.ConfirmPinCommand.Execute(null);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public DateTime UtcNowValue { get; set; }

        public override DateTimeOffset GetUtcNow() => new(UtcNowValue, TimeSpan.Zero);
    }
}
