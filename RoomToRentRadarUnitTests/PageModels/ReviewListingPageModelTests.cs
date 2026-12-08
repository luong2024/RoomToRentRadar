using System.Globalization;
using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Moderation.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// T08.5 / US08 — Unit tests for <see cref="ReviewListingPageModel"/> (SCR-ADM-02, UC-41,
/// BR-LST-04..08, BR-REV-02, US15).
/// </summary>
[TestFixture]
public class ReviewListingPageModelTests
{
    private static readonly DateTime FixedNowUtc = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);

    private IAdminGateway _adminGateway = null!;
    private ICampusSelectionService _campusSelection = null!;
    private INavigationService _navigation = null!;
    private IModerationRefreshSignal _refreshSignal = null!;
    private IDeviceActions _deviceActions = null!;
    private List<string> _toasts = null!;
    private ReviewListingPageModel _sut = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

        _adminGateway = Substitute.For<IAdminGateway>();
        _campusSelection = Substitute.For<ICampusSelectionService>();
        _navigation = Substitute.For<INavigationService>();
        _refreshSignal = new ModerationRefreshSignal();
        _deviceActions = Substitute.For<IDeviceActions>();
        _toasts = [];

        _campusSelection.SelectedCampus.Returns((CampusDto?)null);
        _deviceActions.DisplayAlertAsync(
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<string>(),
                Arg.Any<string>())
            .Returns(true);
        _deviceActions.DisplayToastAsync(Arg.Any<string>())
            .Returns(call =>
            {
                _toasts.Add(call.Arg<string>());
                return Task.CompletedTask;
            });
        _deviceActions.DialPhoneAsync(Arg.Any<string>()).Returns(Task.CompletedTask);
        _deviceActions.OpenUriAsync(Arg.Any<string>()).Returns(Task.CompletedTask);

        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(CreateRoom());

        _sut = CreateSut();
    }

    [TearDown]
    public void TearDown()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
    }

    private ReviewListingPageModel CreateSut(IDeviceActions? deviceActions = null) =>
        new(
            _adminGateway,
            _campusSelection,
            _navigation,
            _refreshSignal,
            () => FixedNowUtc,
            deviceActions ?? _deviceActions)
        {
            RoomId = "room-1"
        };

    #region Loading & header

    [Test]
    public async Task InitializeAsync_PendingListing_MapsHeaderPriceMetaAddressDistanceAndVersion()
    {
        await _sut.InitializeAsync();

        var culture = CultureInfo.CurrentCulture;
        var expectedPrice = string.Format(
            culture,
            AppResources.GetString("AdminReview_PriceDepositFormat"),
            CultureFormatting.FormatCurrency(2_200_000, culture),
            CultureFormatting.FormatCurrency(2_200_000, culture));
        var expectedMeta = string.Join(
            " · ",
            CultureFormatting.FormatArea(20, culture),
            AppResources.GetString("RoomType_BoardingRoom"),
            string.Format(culture, AppResources.GetString("AdminReview_PeopleFormat"), 2),
            AppResources.GetString("Furnishing_Partial"),
            string.Format(
                culture,
                AppResources.GetString("AdminReview_AvailableFrom"),
                CultureFormatting.FormatDate(new DateOnly(2026, 11, 15), culture)));
        var expectedDistance = string.Format(
            culture,
            AppResources.GetString("AdminReview_DistanceFormat"),
            string.Format(culture, AppResources.GetString("AdminReview_DistanceUnder"), 0.1.ToString("0.0", culture)),
            "ICTU");
        var expectedSubtitle = string.Format(
            culture,
            AppResources.GetString("AdminReview_Status_PendingFormat"),
            string.Format(culture, AppResources.GetString("AdminReview_Time_Hours"), 12));
        var expectedAddress = string.Format(
            culture,
            AppResources.GetString("AdminReview_AddressFormat"),
            "Ngõ 20, đường Z115",
            "Quyết Thắng",
            "TP. Thái Nguyên");
        var expectedAmenities = string.Format(
            culture,
            AppResources.GetString("AdminReview_AmenitiesFormat"),
            AppResources.GetString("Amenity_Wifi"));
        var expectedCoordinates = string.Format(
            culture,
            AppResources.GetString("AdminReview_CoordinatesFormat"),
            "21.5851",
            "105.8066");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.HasContent, Is.True);
            Assert.That(_sut.TitleText, Is.EqualTo("Corner room, Z115 alley"));
            Assert.That(_sut.SubtitleText, Is.EqualTo(expectedSubtitle));
            Assert.That(_sut.StatusText, Is.EqualTo(AppResources.GetString("AdminReport_ListingStatus_PendingReview")));
            Assert.That(_sut.PriceDepositText, Is.EqualTo(expectedPrice));
            Assert.That(_sut.PriceDepositText, Is.EqualTo("2,200,000 ₫ / month · deposit 2,200,000 ₫"));
            Assert.That(_sut.MetaText, Is.EqualTo(expectedMeta));
            Assert.That(_sut.AddressText, Is.EqualTo(expectedAddress));
            Assert.That(_sut.AddressText, Is.EqualTo("Ngõ 20, đường Z115, Quyết Thắng, TP. Thái Nguyên"));
            Assert.That(_sut.DistanceText, Is.EqualTo(expectedDistance));
            Assert.That(_sut.CoordinatesText, Is.EqualTo(expectedCoordinates));
            Assert.That(_sut.CoordinatesText, Is.EqualTo("Coordinates 21.5851, 105.8066"));
            Assert.That(_sut.AmenitiesText, Is.EqualTo(expectedAmenities));
            Assert.That(_sut.HasAmenities, Is.True);
            Assert.That(_sut.Version, Is.EqualTo(7));
            Assert.That(_sut.Mode, Is.EqualTo(ReviewModerationMode.PendingApproval));
            Assert.That(_sut.IsPendingApproval, Is.True);
            Assert.That(_sut.IsReReviewChanges, Is.False);
            Assert.That(_sut.IsReadOnlyMode, Is.False);
            Assert.That(_sut.HasStatusReason, Is.False);
        });
    }

    [TestCase(ListingStatus.Available, false)]
    [TestCase(ListingStatus.Rejected, false)]
    [TestCase(ListingStatus.Suspended, false)]
    [TestCase(ListingStatus.Unpublished, false)]
    public async Task InitializeAsync_StatusWithoutReReview_IsReadOnlyMode(ListingStatus status, bool needsReReview)
    {
        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(CreateRoom(status: status, needsReReview: needsReReview));

        await _sut.InitializeAsync();

        var culture = CultureInfo.CurrentCulture;
        var expectedSubtitle = string.Format(
            culture,
            AppResources.GetString("AdminReview_StatusFormat"),
            _sut.StatusText);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Mode, Is.EqualTo(ReviewModerationMode.ReadOnly));
            Assert.That(_sut.IsReadOnlyMode, Is.True);
            Assert.That(_sut.IsPendingApproval, Is.False);
            Assert.That(_sut.IsReReviewChanges, Is.False);
            Assert.That(_sut.SubtitleText, Is.EqualTo(expectedSubtitle));
            Assert.That(_sut.SafetyChecklist.All(item => item.IsReadOnly), Is.True);
            Assert.That(_sut.SafetyTitleText, Is.EqualTo(AppResources.GetString("AdminReview_Safety_TitleReadOnly")));
            Assert.That(_sut.SafetyHelpText, Is.EqualTo(AppResources.GetString("AdminReview_Safety_HelpReadOnly")));
        });
    }

    [Test]
    public async Task InitializeAsync_WithoutOccupantsOrAvailableFrom_OmitsThemFromMetaText()
    {
        var baseRoom = CreateRoom();
        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(baseRoom with
            {
                Listing = baseRoom.Listing with { MaxOccupants = 0, AvailableFrom = null }
            });

        await _sut.InitializeAsync();

        var culture = CultureInfo.CurrentCulture;
        var expectedMeta = string.Join(
            " · ",
            CultureFormatting.FormatArea(20, culture),
            AppResources.GetString("RoomType_BoardingRoom"),
            AppResources.GetString("Furnishing_Partial"));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.MetaText, Is.EqualTo(expectedMeta));
            Assert.That(_sut.MetaText, Does.Not.Contain("—"));
            Assert.That(_sut.MetaText, Does.Not.Contain("from"));
            Assert.That(_sut.MetaText, Does.Not.Contain("people"));
        });
    }

    [Test]
    public async Task InitializeAsync_CreatedMoreThanSevenDaysAgo_UsesAbsoluteDate()
    {
        var createdAt = FixedNowUtc.AddDays(-30);
        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(CreateRoom(createdAtUtc: createdAt));

        await _sut.InitializeAsync();

        var culture = CultureInfo.CurrentCulture;
        // ui-ux-spec §6: absolute date in the documented pattern ("d MMM yyyy" for en-US, "dd/MM/yyyy" for vi-VN),
        // never the last-7-days relative wording. SetUp pins the app culture to en-US.
        var expectedDate = createdAt.ToLocalTime().ToString("d MMM yyyy", new CultureInfo("en-US"));
        var expectedSubtitle = string.Format(
            culture,
            AppResources.GetString("AdminReview_Status_PendingFormat"),
            expectedDate);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.SubtitleText, Is.EqualTo(expectedSubtitle));
            Assert.That(_sut.SubtitleText, Does.Not.Contain("days"));
            Assert.That(_sut.SubtitleText, Does.Not.Contain("yesterday"));
        });
    }

    [Test]
    public async Task InitializeAsync_CreatedJustOverSevenDaysAgo_UsesAbsoluteDateNotRelativeText()
    {
        // 7 days 2 hours: outside the §6 relative window, so it must not render "7 days".
        var createdAt = FixedNowUtc.AddHours(-170);
        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(CreateRoom(createdAtUtc: createdAt));

        await _sut.InitializeAsync();

        var culture = CultureInfo.CurrentCulture;
        var expectedSubtitle = string.Format(
            culture,
            AppResources.GetString("AdminReview_Status_PendingFormat"),
            createdAt.ToLocalTime().ToString("d MMM yyyy", new CultureInfo("en-US")));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.SubtitleText, Is.EqualTo(expectedSubtitle));
            Assert.That(_sut.SubtitleText, Does.Not.Contain("7 days"));
        });
    }

    [Test]
    public async Task InitializeAsync_WithUtilitiesAndHouseRules_MapsThemAndTrimsDescription()
    {
        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(CreateRoom());

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.UtilitiesText, Does.Contain("Electricity"));
            Assert.That(_sut.UtilitiesText, Does.Contain("3,500"));
            Assert.That(_sut.UtilitiesText, Does.Contain("Water"));
            Assert.That(_sut.UtilitiesText, Does.Contain("Internet"));
            Assert.That(_sut.UtilitiesText, Does.Contain("Parking"));
            Assert.That(_sut.UtilitiesText, Does.Contain("Other: Rác 20.000 đ/tháng"));
            Assert.That(_sut.HasUtilities, Is.True);
            Assert.That(_sut.HouseRulesText, Does.Contain("House rules:"));
            Assert.That(_sut.HouseRulesText, Does.Contain("Quiet hours 22:00–06:00"));
            Assert.That(_sut.HouseRulesText, Does.Contain("Guests: daytime only"));
            Assert.That(_sut.HouseRulesText, Does.Contain("Cooking: shared kitchen only"));
            Assert.That(_sut.HouseRulesText, Does.Contain("Parking: Yes"));
            Assert.That(_sut.HouseRulesText, Does.Contain("Pets: No"));
            Assert.That(_sut.HouseRulesText, Does.Contain("Smoking: No"));
            Assert.That(_sut.HasHouseRules, Is.True);
            Assert.That(_sut.DescriptionText, Is.EqualTo("Bright corner room near campus."));
            Assert.That(_sut.HasDescription, Is.True);
            Assert.That(_sut.LandlordName, Is.EqualTo("Nguyễn Thị Hoa"));
            Assert.That(_sut.LandlordInitials, Is.EqualTo("NH"));
            Assert.That(_sut.IsLandlordVerified, Is.True);
            Assert.That(_sut.LandlordVerifiedText, Is.EqualTo(AppResources.GetString("AdminReview_Landlord_Verified")));
            Assert.That(_sut.HasLandlordPhone, Is.True);
        });
    }

    [Test]
    public async Task InitializeAsync_WithoutAmenitiesLocationOrDistrict_LeavesThemEmptyWithoutTrailingSeparator()
    {
        var baseRoom = CreateRoom();
        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(
                baseRoom with
                {
                    Listing = baseRoom.Listing with
                    {
                        Amenities = null,
                        Location = null!,
                        Address = new AddressDto("Ngõ 20, đường Z115", "Quyết Thắng", string.Empty)
                    }
                },
                baseRoom with { Listing = baseRoom.Listing with { Amenities = Array.Empty<Amenity>() } });

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AmenitiesText, Is.Empty);
            Assert.That(_sut.HasAmenities, Is.False);
            Assert.That(_sut.CoordinatesText, Is.Empty);
            Assert.That(_sut.AddressText, Is.EqualTo("Ngõ 20, đường Z115, Quyết Thắng"));
            Assert.That(_sut.AddressText, Does.Not.EndWith(","));
        });

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.AmenitiesText, Is.Empty);
            Assert.That(_sut.HasAmenities, Is.False);
        });
    }

    [Test]
    public async Task InitializeAsync_WithoutRoomId_SetsInvalidParamsErrorAndSkipsGateway()
    {
        _sut.RoomId = string.Empty;

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.ErrorMessage, Is.EqualTo(AppResources.GetString("AdminReview_InvalidParams")));
        });
        await _adminGateway.DidNotReceiveWithAnyArgs().GetModerationRoomAsync(default!, default);
    }

    [Test]
    public async Task InitializeAsync_WhenNetworkFails_SetsOfflineFlagAndErrorState()
    {
        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ModerationRoomDto>(
                new ApiException("offline", 0, ApiErrorCodes.NetworkError)));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsOffline, Is.True);
            Assert.That(_sut.State, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.HasContent, Is.False);
            Assert.That(_sut.ErrorMessage, Is.Not.Empty);
        });

        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(CreateRoom());

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsOffline, Is.False);
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
        });
    }

    [Test]
    public void RetryCommand_IsTheRefreshCommand()
    {
        Assert.That(_sut.RetryCommand, Is.SameAs(_sut.RefreshCommand));
    }

    #endregion

    #region Safety checklist

    [Test]
    public async Task InitializeAsync_CreatesFiveUncheckedRowsWithDeclaredTagsAndScoreZero()
    {
        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.SafetyChecklist, Has.Count.EqualTo(5));
            Assert.That(_sut.SafetyChecklist.Select(item => item.Feature), Is.EqualTo(new[]
            {
                SafetyFeature.Cctv,
                SafetyFeature.SecureEntrance,
                SafetyFeature.FireSafety,
                SafetyFeature.OwnerOrGuardOnSite,
                SafetyFeature.WellLitAccess
            }));
            Assert.That(_sut.SafetyChecklist[0].IsDeclared, Is.True);
            Assert.That(_sut.SafetyChecklist[0].TagText, Is.EqualTo(AppResources.GetString("AdminReview_Safety_Declared")));
            Assert.That(_sut.SafetyChecklist[3].IsDeclared, Is.False);
            Assert.That(_sut.SafetyChecklist[3].TagText, Is.EqualTo(AppResources.GetString("AdminReview_Safety_NotDeclared")));
            Assert.That(_sut.SafetyChecklist.All(item => !item.IsConfirmed), Is.True);
            Assert.That(_sut.SafetyChecklist[0].Label, Is.EqualTo(AppResources.GetString("Safety_Cctv")));
            Assert.That(_sut.ConfirmedSafetyScoreText, Is.EqualTo(string.Format(CultureInfo.CurrentCulture, AppResources.GetString("AdminReview_SafetyScoreFormat"), 0)));
            // Plan D5: the confirmation step (title, help and X/5 score row) belongs to PendingReview only.
            Assert.That(_sut.SafetyTitleText, Is.EqualTo(AppResources.GetString("AdminReview_Safety_Title")));
            Assert.That(_sut.SafetyHelpText, Is.EqualTo(AppResources.GetString("AdminReview_Safety_Help")));
            Assert.That(_sut.SafetyTitleText, Is.Not.EqualTo(AppResources.GetString("AdminReview_Safety_TitleReadOnly")));
        });
    }

    [Test]
    public async Task ToggleSafetyFeature_DeclaredRowCounts_AndUndeclaredRowIsNoOp()
    {
        await _sut.InitializeAsync();
        var culture = CultureInfo.CurrentCulture;

        _sut.ToggleSafetyFeatureCommand.Execute(_sut.SafetyChecklist[0]);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.SafetyChecklist[0].IsConfirmed, Is.True);
            Assert.That(_sut.ConfirmedSafetyScoreText, Is.EqualTo(string.Format(culture, AppResources.GetString("AdminReview_SafetyScoreFormat"), 1)));
        });

        _sut.ToggleSafetyFeatureCommand.Execute(_sut.SafetyChecklist[4]);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.SafetyChecklist[4].IsConfirmed, Is.False);
            Assert.That(_sut.SafetyChecklist[4].CanToggle, Is.False);
            Assert.That(_sut.ConfirmedSafetyScoreText, Is.EqualTo(string.Format(culture, AppResources.GetString("AdminReview_SafetyScoreFormat"), 1)));
        });
    }

    [Test]
    public async Task InitializeAsync_ReReviewChanges_MakesSafetyReadOnlyAndAllowsAcknowledge()
    {
        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(CreateRoom(status: ListingStatus.Available, needsReReview: true, version: 9));
        _adminGateway.AcknowledgeListingChangesAsync("room-1", 9, Arg.Any<CancellationToken>())
            .Returns(CreateRoom(status: ListingStatus.Available, needsReReview: false, version: 10));

        await _sut.InitializeAsync();
        _sut.ToggleSafetyFeatureCommand.Execute(_sut.SafetyChecklist[0]);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Mode, Is.EqualTo(ReviewModerationMode.ReReviewChanges));
            Assert.That(_sut.IsReReviewChanges, Is.True);
            Assert.That(_sut.SubtitleText, Is.EqualTo(AppResources.GetString("AdminReview_Status_Changes")));
            Assert.That(_sut.SafetyChecklist.All(item => item.IsReadOnly && !item.CanToggle), Is.True);
            Assert.That(_sut.SafetyChecklist[0].IsConfirmed, Is.False);
            Assert.That(_sut.SafetyTitleText, Is.EqualTo(AppResources.GetString("AdminReview_Safety_TitleReadOnly")));
            Assert.That(_sut.SafetyHelpText, Is.EqualTo(AppResources.GetString("AdminReview_Safety_HelpReadOnly")));
        });

        await _sut.AcknowledgeChangesCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.IsSubmitting, Is.False);
            Assert.That(_refreshSignal.ConsumeDirty(), Is.True);
            Assert.That(_toasts, Does.Contain(AppResources.GetString("AdminReview_Toast_Acknowledged")));
        });
        await _adminGateway.Received(1).AcknowledgeListingChangesAsync("room-1", 9, Arg.Any<CancellationToken>());
        await _navigation.Received(1).GoBackAsync();
    }

    #endregion

    #region Reason validation

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("abcd")]
    public async Task RejectAsync_ReasonShorterThanFive_ShowsRequiredErrorAndSkipsGateway(string reason)
    {
        await _sut.InitializeAsync();
        _sut.ReasonText = reason;

        await _sut.RejectCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.ReasonErrorMessage, Is.EqualTo(AppResources.GetString("AdminReview_Reason_RequiredError")));
            Assert.That(_sut.HasReasonError, Is.True);
            Assert.That(_sut.IsSubmitting, Is.False);
        });
        await _adminGateway.DidNotReceiveWithAnyArgs().RejectListingAsync(default!, default!, default, default);
    }

    [Test]
    public async Task RejectAsync_ReasonLongerThanFiveHundred_ShowsLengthErrorAndSkipsGateway()
    {
        await _sut.InitializeAsync();
        _sut.ReasonText = new string('x', 501);

        await _sut.RejectCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.ReasonErrorMessage, Is.EqualTo(AppResources.GetString("AdminReview_Reason_LengthError")));
            Assert.That(_sut.HasReasonError, Is.True);
        });
        await _adminGateway.DidNotReceiveWithAnyArgs().RejectListingAsync(default!, default!, default, default);
    }

    [TestCase(" abcde ", "abcde")]
    [TestCase("five5", "five5")]
    public async Task RejectAsync_ValidReason_SendsTrimmedPayload(string reason, string expected)
    {
        await _sut.InitializeAsync();
        _sut.ReasonText = reason;

        await _sut.RejectCommand.ExecuteAsync(null);

        await _adminGateway.Received(1).RejectListingAsync(
            "room-1",
            Arg.Is<ReasonRequest>(request => request.Reason == expected),
            7,
            Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(_refreshSignal.ConsumeDirty(), Is.True);
            Assert.That(_toasts, Does.Contain(AppResources.GetString("AdminReview_Toast_Rejected")));
        });
        await _navigation.Received(1).GoBackAsync();
    }

    [Test]
    public async Task RejectAsync_ReasonAtFiveHundred_IsAccepted()
    {
        await _sut.InitializeAsync();
        _sut.ReasonText = new string('x', 500);

        await _sut.RejectCommand.ExecuteAsync(null);

        await _adminGateway.Received(1).RejectListingAsync(
            "room-1",
            Arg.Is<ReasonRequest>(request => request.Reason.Length == 500),
            7,
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SuspendAsync_WithoutValidReason_ShowsRequiredErrorAndSkipsGateway()
    {
        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(CreateRoom(status: ListingStatus.Available, needsReReview: true, version: 9));

        await _sut.InitializeAsync();
        _sut.ReasonText = "abcd";

        await _sut.SuspendCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.ReasonErrorMessage, Is.EqualTo(AppResources.GetString("AdminReview_Reason_RequiredError")));
            Assert.That(_sut.HasReasonError, Is.True);
            Assert.That(_sut.IsSubmitting, Is.False);
        });
        await _adminGateway.DidNotReceiveWithAnyArgs().SuspendListingAsync(default!, default!, default, default);
    }

    [Test]
    public async Task SuspendAsync_ValidReason_SendsTrimmedPayload()
    {
        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(CreateRoom(status: ListingStatus.Available, needsReReview: true, version: 9));

        await _sut.InitializeAsync();
        _sut.ReasonText = "  duplicate listing  ";

        await _sut.SuspendCommand.ExecuteAsync(null);

        await _adminGateway.Received(1).SuspendListingAsync(
            "room-1",
            Arg.Is<ReasonRequest>(request => request.Reason == "duplicate listing"),
            9,
            Arg.Any<CancellationToken>());
        Assert.That(_toasts, Does.Contain(AppResources.GetString("AdminReview_Toast_Suspended")));
    }

    #endregion

    #region Mutations

    [Test]
    public async Task ApproveAsync_SendsConfirmedDeclaredFeaturesVersionAndFinishes()
    {
        ApproveListingRequest? captured = null;
        long capturedVersion = 0;
        _adminGateway.ApproveListingAsync(
                "room-1",
                Arg.Any<ApproveListingRequest>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                captured = call.Arg<ApproveListingRequest>();
                capturedVersion = call.ArgAt<long>(2);
                return CreateRoom(status: ListingStatus.Available, version: 8);
            });

        await _sut.InitializeAsync();
        _sut.ToggleSafetyFeatureCommand.Execute(_sut.SafetyChecklist[0]);
        _sut.ToggleSafetyFeatureCommand.Execute(_sut.SafetyChecklist[1]);
        _sut.ToggleSafetyFeatureCommand.Execute(_sut.SafetyChecklist[4]);

        await _sut.ApproveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.ConfirmedSafetyFeatures, Is.EqualTo(new[] { SafetyFeature.Cctv, SafetyFeature.SecureEntrance }));
            Assert.That(capturedVersion, Is.EqualTo(7));
            Assert.That(_refreshSignal.ConsumeDirty(), Is.True);
            Assert.That(_toasts, Does.Contain(AppResources.GetString("AdminReview_Toast_Approved")));
            Assert.That(_sut.IsSubmitting, Is.False);
        });
        await _navigation.Received(1).GoBackAsync();
    }

    [Test]
    public async Task ApproveAsync_WhileSubmitting_DoesNothing()
    {
        var pending = new TaskCompletionSource<MyListingDetailDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        _adminGateway.ApproveListingAsync(
                Arg.Any<string>(),
                Arg.Any<ApproveListingRequest>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                Interlocked.Increment(ref calls);
                return pending.Task;
            });

        await _sut.InitializeAsync();

        var first = _sut.ApproveCommand.ExecuteAsync(null);
        await _sut.ApproveCommand.ExecuteAsync(null);
        Assert.That(_sut.IsSubmitting, Is.True);

        pending.SetResult(CreateRoom(status: ListingStatus.Available, version: 8));
        await first;

        Assert.Multiple(() =>
        {
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(_sut.IsSubmitting, Is.False);
        });
        await _adminGateway.Received(1).ApproveListingAsync(
            Arg.Any<string>(),
            Arg.Any<ApproveListingRequest>(),
            Arg.Any<long>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ToggleSafetyFeature_WhileApproveInFlight_DoesNotChangeScore()
    {
        var pending = new TaskCompletionSource<MyListingDetailDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        _adminGateway.ApproveListingAsync(
                Arg.Any<string>(),
                Arg.Any<ApproveListingRequest>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => pending.Task);

        await _sut.InitializeAsync();

        var approve = _sut.ApproveCommand.ExecuteAsync(null);
        Assert.That(_sut.IsSubmitting, Is.True);

        _sut.ToggleSafetyFeatureCommand.Execute(_sut.SafetyChecklist[0]);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.SafetyChecklist[0].IsConfirmed, Is.False);
            Assert.That(_sut.ConfirmedSafetyScoreText, Is.EqualTo(string.Format(
                CultureInfo.CurrentCulture,
                AppResources.GetString("AdminReview_SafetyScoreFormat"),
                0)));
        });

        pending.SetResult(CreateRoom(status: ListingStatus.Available, version: 8));
        await approve;

        Assert.That(_sut.IsSubmitting, Is.False);
    }

    [Test]
    public async Task ApproveAsync_WhenVersionMismatch_ReloadsDetailKeepsPageAndShowsConflict()
    {
        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(
                CreateRoom(version: 7, title: "Old title"),
                CreateRoom(version: 8, title: "New title"));
        _adminGateway.ApproveListingAsync(
                Arg.Any<string>(),
                Arg.Any<ApproveListingRequest>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("etag", HttpStatusCode.PreconditionFailed, "ETAG_MISMATCH")));

        await _sut.InitializeAsync();
        _sut.ToggleSafetyFeatureCommand.Execute(_sut.SafetyChecklist[0]);

        await _sut.ApproveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Version, Is.EqualTo(8));
            Assert.That(_sut.TitleText, Is.EqualTo("New title"));
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.IsVersionConflict, Is.True);
            Assert.That(_sut.VersionConflictMessage, Is.EqualTo(AppResources.GetString("AdminReview_Error_EtagMismatch")));
            Assert.That(_sut.SafetyChecklist.All(item => !item.IsConfirmed), Is.True);
            Assert.That(_sut.IsSubmitting, Is.False);
        });
        await _adminGateway.Received(2).GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>());
        await _navigation.DidNotReceive().GoBackAsync();
    }

    [Test]
    public async Task ApproveAsync_WhenStateChanged_ShowsStateErrorAndReloads()
    {
        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(CreateRoom(version: 7), CreateRoom(version: 8));
        _adminGateway.ApproveListingAsync(
                Arg.Any<string>(),
                Arg.Any<ApproveListingRequest>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("conflict", HttpStatusCode.Conflict, "INVALID_STATE_TRANSITION")));

        await _sut.InitializeAsync();

        await _sut.ApproveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Version, Is.EqualTo(8));
            Assert.That(_sut.SubmitErrorMessage, Is.EqualTo(AppResources.GetString("AdminReview_Error_StateChanged")));
            Assert.That(_sut.HasSubmitError, Is.True);
            Assert.That(_sut.IsVersionConflict, Is.False);
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
        });
        await _adminGateway.Received(2).GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ApproveAsync_WhenGone_ToastsMarksDirtyAndNavigatesBack()
    {
        _adminGateway.ApproveListingAsync(
                Arg.Any<string>(),
                Arg.Any<ApproveListingRequest>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("not found", HttpStatusCode.NotFound, "ROOM_NOT_FOUND")));

        await _sut.InitializeAsync();

        await _sut.ApproveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_toasts, Does.Contain(AppResources.GetString("AdminReview_Toast_Gone")));
            Assert.That(_refreshSignal.ConsumeDirty(), Is.True);
            Assert.That(_sut.SubmitErrorMessage, Is.Empty);
            Assert.That(_sut.IsSubmitting, Is.False);
        });
        await _navigation.Received(1).GoBackAsync();
        await _adminGateway.Received(1).GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ApproveAsync_WhenUnauthorized_ShowsErrorAndClearsLandlordContact()
    {
        _adminGateway.ApproveListingAsync(
                Arg.Any<string>(),
                Arg.Any<ApproveListingRequest>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("unauthorized", HttpStatusCode.Unauthorized, "UNAUTHORIZED")));

        await _sut.InitializeAsync();

        await _sut.ApproveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_sut.LandlordName, Is.Empty);
            Assert.That(_sut.LandlordPhone, Is.Empty);
            Assert.That(_sut.LandlordInitials, Is.Empty);
            Assert.That(_sut.IsLandlordVerified, Is.False);
            Assert.That(_sut.HasLandlordPhone, Is.False);
            Assert.That(_sut.TitleText, Is.EqualTo("Corner room, Z115 alley"));
            Assert.That(_sut.HasSubmitError, Is.True);
            Assert.That(_sut.Version, Is.EqualTo(7));
        });
        await _adminGateway.Received(1).GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>());
        await _navigation.DidNotReceive().GoBackAsync();
    }

    #endregion

    #region Photos, navigation & contact

    [Test]
    public async Task InitializeAsync_Photos_OrdersCapsAtFourAndPutsOverflowOnTheFourth()
    {
        var photos = Enumerable.Range(0, 6)
            .Reverse()
            .Select(order => new PhotoDto(
                $"photo-{order}",
                order == 0 ? PhotoKind.Panorama : PhotoKind.Standard,
                $"thumb-{order}",
                $"medium-{order}",
                $"original-{order}",
                800,
                600,
                order))
            .ToList();
        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(CreateRoom(photos: photos));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Photos, Has.Count.EqualTo(4));
            Assert.That(_sut.Photos.Select(item => item.PhotoId), Is.EqualTo(new[] { "photo-0", "photo-1", "photo-2", "photo-3" }));
            Assert.That(_sut.Photos[0].IsPanorama, Is.True);
            Assert.That(_sut.Photos[1].IsPanorama, Is.False);
            Assert.That(_sut.Photos[3].HasOverflowOverlay, Is.True);
            Assert.That(_sut.Photos[3].OverflowText, Is.EqualTo("+2"));
            Assert.That(_sut.Photos.Take(3).All(item => !item.HasOverflowOverlay), Is.True);
            Assert.That(_sut.HasPhotos, Is.True);
        });
    }

    [Test]
    public async Task OpenGalleryCommand_NavigatesWithRoomIdAndOneBasedIndex()
    {
        IDictionary<string, object>? query = null;
        _navigation
            .When(navigation => navigation.GoToAsync(AppRoutes.RoomGallery, Arg.Any<IDictionary<string, object>?>()))
            .Do(call => query = call.Arg<IDictionary<string, object>?>());

        await _sut.InitializeAsync();

        await _sut.OpenGalleryCommand.ExecuteAsync(_sut.Photos[2]);

        Assert.Multiple(() =>
        {
            Assert.That(query, Is.Not.Null);
            Assert.That(query!["roomId"], Is.EqualTo("room-1"));
            Assert.That(query["index"], Is.EqualTo(3));
        });
    }

    [Test]
    public async Task OpenExternalMapCommand_UsesInvariantCoordinates()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        string? opened = null;
        _deviceActions.OpenUriAsync(Arg.Any<string>())
            .Returns(call =>
            {
                opened = call.Arg<string>();
                return Task.CompletedTask;
            });

        await _sut.InitializeAsync();

        await _sut.OpenExternalMapCommand.ExecuteAsync(null);

        Assert.That(opened, Is.EqualTo("geo:21.5851,105.8066?q=21.5851,105.8066"));
    }

    [Test]
    public async Task CallLandlordCommand_DialsOnlyWhenPhoneExists()
    {
        string? dialed = null;
        _deviceActions.DialPhoneAsync(Arg.Any<string>())
            .Returns(call =>
            {
                dialed = call.Arg<string>();
                return Task.CompletedTask;
            });

        await _sut.InitializeAsync();
        await _sut.CallLandlordCommand.ExecuteAsync(null);

        Assert.That(dialed, Is.EqualTo("0912345678"));

        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(CreateRoom(phone: "   "));
        await _sut.InitializeAsync();
        dialed = null;

        await _sut.CallLandlordCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(dialed, Is.Null);
            Assert.That(_sut.HasLandlordPhone, Is.False);
        });
    }

    [Test]
    public async Task BackCommand_NavigatesBack()
    {
        await _sut.InitializeAsync();

        await _sut.BackCommand.ExecuteAsync(null);

        await _navigation.Received(1).GoBackAsync();
    }

    #endregion

    #region Language & edge cases

    [Test]
    public async Task OnLanguageChanged_UpdatesLabelsWithoutReloading()
    {
        await _sut.InitializeAsync();
        _sut.ToggleSafetyFeatureCommand.Execute(_sut.SafetyChecklist[0]);

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        var culture = CultureInfo.CurrentCulture;
        Assert.Multiple(() =>
        {
            Assert.That(_sut.TitleText, Is.EqualTo("Corner room, Z115 alley"));
            Assert.That(_sut.SubtitleText, Does.StartWith("Chờ duyệt"));
            Assert.That(_sut.StatusText, Is.EqualTo(AppResources.GetString("AdminReport_ListingStatus_PendingReview")));
            Assert.That(_sut.StatusText, Is.EqualTo("Chờ duyệt"));
            Assert.That(_sut.SafetyChecklist[0].TagText, Is.EqualTo(AppResources.GetString("AdminReview_Safety_Declared")));
            Assert.That(_sut.SafetyChecklist[0].IsConfirmed, Is.True);
            Assert.That(_sut.SafetyTitleText, Is.EqualTo(AppResources.GetString("AdminReview_Safety_Title")));
            Assert.That(_sut.SafetyTitleText, Is.EqualTo("Xác nhận các tiêu chí an toàn"));
            Assert.That(_sut.SafetyHelpText, Is.EqualTo(AppResources.GetString("AdminReview_Safety_Help")));
            Assert.That(_sut.SafetyHelpText, Does.StartWith("Chỉ đánh dấu"));
            Assert.That(_sut.ConfirmedSafetyScoreText, Is.EqualTo(string.Format(culture, AppResources.GetString("AdminReview_SafetyScoreFormat"), 1)));
            Assert.That(_sut.ConfirmedSafetyScoreText, Is.EqualTo("1/5"));
            Assert.That(_sut.AmenitiesText, Does.StartWith("Tiện nghi:"));
            Assert.That(_sut.CoordinatesText, Does.StartWith("Tọa độ"));
        });
        await _adminGateway.Received(1).GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task OnLanguageChanged_ReReview_SwitchesSafetyCardToReadOnlyVietnameseText()
    {
        _adminGateway.GetModerationRoomAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(CreateRoom(status: ListingStatus.Available, needsReReview: true, version: 9));

        await _sut.InitializeAsync();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.Mode, Is.EqualTo(ReviewModerationMode.ReReviewChanges));
            Assert.That(_sut.SafetyTitleText, Is.EqualTo(AppResources.GetString("AdminReview_Safety_TitleReadOnly")));
            Assert.That(_sut.SafetyTitleText, Is.EqualTo("Tính năng an toàn"));
            Assert.That(_sut.SafetyHelpText, Is.EqualTo(AppResources.GetString("AdminReview_Safety_HelpReadOnly")));
            Assert.That(_sut.SafetyHelpText, Does.StartWith("Chỉ đọc khi duyệt lại"));
            Assert.That(_sut.SafetyTitleText, Is.Not.EqualTo(AppResources.GetString("AdminReview_Safety_Title")));
        });
    }

    [Test]
    public async Task OnLanguageChanged_AfterUnauthorized_KeepsLandlordContactHidden()
    {
        _adminGateway.ApproveListingAsync(
                Arg.Any<string>(),
                Arg.Any<ApproveListingRequest>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MyListingDetailDto>(
                new ApiException("unauthorized", HttpStatusCode.Unauthorized, "UNAUTHORIZED")));

        await _sut.InitializeAsync();
        await _sut.ApproveCommand.ExecuteAsync(null);

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(_sut.LandlordName, Is.Empty);
            Assert.That(_sut.LandlordPhone, Is.Empty);
            Assert.That(_sut.LandlordVerifiedText, Is.Empty);
            Assert.That(_sut.HasLandlordPhone, Is.False);
        });
    }

    [Test]
    public async Task InitializeAsync_WithoutSelectedCampus_FallsBackToIctu()
    {
        await _sut.InitializeAsync();

        Assert.That(_sut.DistanceText, Does.EndWith("km to ICTU"));
    }

    [Test]
    public async Task InitializeAsync_WithoutDeviceActions_StillOperates()
    {
        _adminGateway.ApproveListingAsync(
                Arg.Any<string>(),
                Arg.Any<ApproveListingRequest>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(CreateRoom(status: ListingStatus.Available, version: 8));
        var sut = CreateSut(deviceActions: null);

        await sut.InitializeAsync();
        sut.ToggleSafetyFeatureCommand.Execute(sut.SafetyChecklist[0]);
        await sut.ApproveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_refreshSignal.ConsumeDirty(), Is.True);
        });
        await _navigation.Received(1).GoBackAsync();
    }

    #endregion

    #region Fixtures

    private static ModerationRoomDto CreateRoom(
        ListingStatus status = ListingStatus.PendingReview,
        bool needsReReview = false,
        long version = 7,
        string title = "Corner room, Z115 alley",
        IReadOnlyList<SafetyFeature>? safetyFeatures = null,
        IReadOnlyList<PhotoDto>? photos = null,
        UtilitiesDto? utilities = null,
        HouseRulesDto? houseRules = null,
        string phone = "0912345678",
        bool landlordVerified = true,
        DateTime? createdAtUtc = null,
        GeoPointDto? location = null)
    {
        var listing = new UpsertListingRequest(
            title,
            "  Bright corner room near campus.  ",
            RoomType.BoardingRoom,
            2_200_000,
            2_200_000,
            20,
            2,
            Furnishing.Basic,
            new DateOnly(2026, 11, 15),
            new AddressDto("Ngõ 20, đường Z115", "Quyết Thắng"),
            location ?? new GeoPointDto(21.5851, 105.8066),
            utilities ?? new UtilitiesDto(3_500, 80_000, WaterPriceUnit.PerPerson, 100_000, 50_000, "Rác 20.000 đ/tháng"),
            new[] { Amenity.Wifi },
            safetyFeatures ?? new[] { SafetyFeature.Cctv, SafetyFeature.SecureEntrance, SafetyFeature.FireSafety },
            Array.Empty<string>(),
            null);

        return new ModerationRoomDto(
            "room-1",
            status,
            null,
            needsReReview,
            IsVerified: true,
            IsSafetyVerified: false,
            version,
            listing,
            photos ?? CreatePhotos(),
            houseRules ?? CreateHouseRules(),
            status == ListingStatus.PendingReview ? null : FixedNowUtc.AddDays(-3),
            FixedNowUtc.AddDays(-2),
            createdAtUtc ?? FixedNowUtc.AddHours(-12),
            new ModerationLandlordDto("landlord-1", "Nguyễn Thị Hoa", "hoa@example.com", phone, landlordVerified));
    }

    private static List<PhotoDto> CreatePhotos() =>
    [
        new PhotoDto("photo-0", PhotoKind.Panorama, "thumb-0", "medium-0", "original-0", 800, 600, 0),
        new PhotoDto("photo-1", PhotoKind.Standard, "thumb-1", "medium-1", "original-1", 800, 600, 1),
        new PhotoDto("photo-2", PhotoKind.Standard, "thumb-2", "medium-2", "original-2", 800, 600, 2),
        new PhotoDto("photo-3", PhotoKind.Standard, "thumb-3", "medium-3", "original-3", 800, 600, 3)
    ];

    private static HouseRulesDto CreateHouseRules() =>
        new(
            "22:00",
            "06:00",
            "23:00",
            GuestPolicy.DaytimeOnly,
            null,
            CookingPolicy.SharedKitchenOnly,
            ParkingAvailable: true,
            ParkingRules: null,
            PetsAllowed: false,
            SmokingAllowed: false,
            OtherRules: null,
            VersionNumber: 1,
            UpdatedAtUtc: FixedNowUtc.AddDays(-1));

    #endregion
}
