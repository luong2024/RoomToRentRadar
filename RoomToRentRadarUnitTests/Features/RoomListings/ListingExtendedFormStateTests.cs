using Moq;
using NUnit.Framework;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.ViewModels.RoomListings;
using RoomToRentRadar.Views.RoomListings;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public sealed class ListingExtendedFormStateTests
{
    private static readonly AdministrativeProvinceModel Hanoi = new("01", "Thành phố Hà Nội");
    private static readonly AdministrativeProvinceModel ThaiNguyen = new("19", "Tỉnh Thái Nguyên");
    private static readonly AdministrativeWardModel BaDinhWard = new("00001", "Phường Ba Đình", "01");
    private static readonly AdministrativeWardModel QuyetThangWard = new("05437", "Xã Quyết Thắng", "19");
    private static readonly AdministrativeWardModel TanThinhWard = new("05440", "Phường Tân Thịnh", "19");

    private Mock<IAdministrativeDivisionService> _mockDivisionService = null!;
    private Mock<IAddressGeocodingService> _mockGeocodingService = null!;
    private ListingExtendedFormState _state = null!;

    [SetUp]
    public void SetUp()
    {
        _mockDivisionService = new Mock<IAdministrativeDivisionService>();
        _mockDivisionService.Setup(s => s.GetProvincesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([Hanoi, ThaiNguyen]);
        _mockDivisionService.Setup(s => s.GetWardsByProvinceAsync("01", It.IsAny<CancellationToken>()))
            .ReturnsAsync([BaDinhWard]);
        _mockDivisionService.Setup(s => s.GetWardsByProvinceAsync("19", It.IsAny<CancellationToken>()))
            .ReturnsAsync([QuyetThangWard, TanThinhWard]);

        _mockGeocodingService = new Mock<IAddressGeocodingService>();
        _mockGeocodingService.Setup(g => g.GeocodeAddressAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AddressGeocodeResult.Success(new GeoCoordinate(21.5855, 105.8075)));

        _state = new ListingExtendedFormState(_mockDivisionService.Object, _mockGeocodingService.Object)
        {
            GeocodeDebounceDelay = TimeSpan.Zero
        };
    }

    [TearDown]
    public void TearDown()
    {
        _state.Dispose();
    }

    [Test]
    public void Defaults_DoNotFabricateBusinessValuesForUnknownFields()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_state.AvailableRoomCountText, Is.Empty);
            Assert.That(_state.MaxOccupantsText, Is.Empty);
            Assert.That(_state.HasAvailableFrom, Is.False);
            Assert.That(_state.LandlordType, Is.Null);
            Assert.That(_state.WashingMachineType, Is.Null);
            Assert.That(_state.BathroomType, Is.Null);
            Assert.That(_state.KitchenType, Is.Null);
            Assert.That(_state.ParkingType, Is.Null);
            Assert.That(_state.AccessHoursType, Is.Null);
            Assert.That(_state.LivesWithLandlord, Is.Null);
            Assert.That(_state.AllowsPets, Is.Null);
            Assert.That(_state.AllowsCooking, Is.Null);
            Assert.That(_state.HasRentalContract, Is.Null);
            Assert.That(_state.VisitorPolicy, Is.Null);
            Assert.That(_state.TenantGenderPreference, Is.Null);
            Assert.That(_state.MinimumLeaseMonths, Is.Null);
            Assert.That(_state.PaymentCycleMonths, Is.Null);
            Assert.That(_state.AllAmenities, Has.Count.EqualTo(20));
            Assert.That(_state.SelectedAmenitiesCount, Is.EqualTo(0));
            Assert.That(_state.LocationResolutionState, Is.EqualTo(ListingLocationResolutionState.Unknown));
        });
    }

    [Test]
    public void NumericAndPhoneValidation_HandlesZeroCultureGroupingOverflowAndLeadingZeros()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ListingExtendedFormValidator.TryParseNonNegativeInt("0", out var zero), Is.True);
            Assert.That(zero, Is.EqualTo(0));
            Assert.That(ListingExtendedFormValidator.TryParsePositiveInt("0", out _), Is.False);
            Assert.That(ListingExtendedFormValidator.TryParsePositiveInt("-2", out _), Is.False);

            Assert.That(ListingExtendedFormValidator.TryParseFeeAmount("2.500.000", out var vndDots), Is.True);
            Assert.That(vndDots, Is.EqualTo(2_500_000m));
            Assert.That(ListingExtendedFormValidator.TryParseFeeAmount("3.500", out var kwhFee), Is.True);
            Assert.That(kwhFee, Is.EqualTo(3500m));
            Assert.That(ListingExtendedFormValidator.TryParseFeeAmount("-100", out _), Is.False);
            Assert.That(ListingExtendedFormValidator.TryParseFeeAmount("999999999999999", out _), Is.False);

            Assert.That(ListingExtendedFormValidator.IsValidVietnamPhone("0901234567"), Is.True);
            Assert.That(ListingExtendedFormValidator.NormalizeVietnamPhone("+84 901-234-567"), Is.EqualTo("0901234567"));
            Assert.That(ListingExtendedFormValidator.IsValidVietnamPhone("12345"), Is.False);
        });
    }

    [Test]
    public void UtilityFee_HasDefaultUnits_BlankAmountIsOptional_AndSwitchingToFreeClearsAmount()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_state.ElectricityFee.BillingTypeCode, Is.EqualTo(ListingFeeBillingOptions.PerKwh));
            Assert.That(_state.WaterFee.BillingTypeCode, Is.EqualTo(ListingFeeBillingOptions.PerCubicMeter));
            Assert.That(_state.GarbageFee.BillingTypeCode, Is.EqualTo(ListingFeeBillingOptions.PerPersonPerMonth));
            Assert.That(_state.InternetFee.BillingTypeCode, Is.EqualTo(ListingFeeBillingOptions.PerPersonPerMonth));
            Assert.That(_state.ParkingFee.BillingTypeCode, Is.EqualTo(ListingFeeBillingOptions.PerVehiclePerMonth));
            Assert.That(_state.ElectricityFee.IsSpecified, Is.False);
            Assert.That(ListingExtendedFormValidator.ValidateUtilityFee(_state.ElectricityFee, out _), Is.Null);
        });

        _state.ElectricityFee.AmountText = "3500";
        Assert.That(_state.ElectricityFee.IsSpecified, Is.True);

        _state.ElectricityFee.SelectedOption = ListingFeeBillingOptions.FreeOption;
        Assert.Multiple(() =>
        {
            Assert.That(_state.ElectricityFee.IsAmountInputEnabled, Is.False);
            Assert.That(_state.ElectricityFee.AmountText, Is.Empty);
            Assert.That(_state.ElectricityFee.IsSpecified, Is.True);
            Assert.That(ListingExtendedFormValidator.ValidateUtilityFee(_state.ElectricityFee, out var amount), Is.Null);
            Assert.That(amount, Is.Null);
        });

        _state.WaterFee.AmountText = "-50";
        Assert.That(ListingExtendedFormValidator.ValidateUtilityFee(_state.WaterFee, out _), Is.Not.Null);
    }

    [Test]
    public void OtherFees_AddRemoveUsesStableIdentityAndEnforcesMax15()
    {
        _state.AddOtherFee();
        _state.AddOtherFee();
        _state.OtherFees[0].Name = "Elevator";
        _state.OtherFees[1].Name = "Cleaning";
        var secondKey = _state.OtherFees[1].ClientKey;

        _state.RemoveOtherFee(_state.OtherFees[0]);

        Assert.Multiple(() =>
        {
            Assert.That(_state.OtherFees, Has.Count.EqualTo(1));
            Assert.That(_state.OtherFees[0].Name, Is.EqualTo("Cleaning"));
            Assert.That(_state.OtherFees[0].ClientKey, Is.EqualTo(secondKey));
        });

        for (var i = 0; i < 20; i++)
        {
            _state.AddOtherFee();
        }

        Assert.That(_state.OtherFees, Has.Count.EqualTo(ListingExtendedFormValidator.MaxOtherFeesCount));
        Assert.That(_state.OtherFeesError, Is.Not.Null);
    }

    [Test]
    public void AmenityChips_ToggleMultiSelectIndependentlyByCanonicalCode()
    {
        var aircon = _state.AllAmenities.Single(a => a.Code == "aircon");
        var wifi = _state.AllAmenities.Single(a => a.Code == "wifi");

        _state.ToggleAmenity(aircon);
        _state.ToggleAmenity(wifi);
        Assert.That(_state.GetSelectedAmenityCodes(), Is.EquivalentTo(new[] { "aircon", "wifi" }));

        _state.ToggleAmenity(aircon);
        Assert.Multiple(() =>
        {
            Assert.That(aircon.IsSelected, Is.False);
            Assert.That(wifi.IsSelected, Is.True);
            Assert.That(_state.GetSelectedAmenityCodes(), Is.EquivalentTo(new[] { "wifi" }));
            Assert.That(_state.HasUserModifiedAmenities, Is.True);
        });
    }

    [Test]
    public void Facilities_SingleSelectDistinctFromNull()
    {
        Assert.That(_state.BathroomType, Is.Null);
        _state.SelectBathroom("Shared");
        Assert.That(_state.IsBathroomShared, Is.True);
        Assert.That(_state.IsBathroomPrivate, Is.False);

        _state.SelectBathroom("Private");
        Assert.That(_state.IsBathroomPrivate, Is.True);
        Assert.That(_state.IsBathroomShared, Is.False);

        _state.SelectBathroom("None");
        Assert.That(_state.IsBathroomNone, Is.True);
        Assert.That(_state.BathroomType, Is.EqualTo("None"));
    }

    [Test]
    public void ConditionalRentalRules_ClearDependentFieldsWhenPolicyChanges()
    {
        _state.SelectAccessHours("Curfew");
        _state.CurfewTimeValue = new TimeSpan(23, 30, 0);
        Assert.That(_state.HasCurfewTime, Is.True);

        _state.SelectAccessHours("Unrestricted");
        Assert.That(_state.HasCurfewTime, Is.False);

        _state.SelectVisitorPolicy("Conditional");
        _state.VisitorConditions = "No visitors after 10 PM";
        _state.SelectVisitorPolicy("Allowed");
        Assert.That(_state.VisitorConditions, Is.Empty);
    }

    [Test]
    public async Task ProvinceCascade_ClearsWardOnProvinceChange_PreservesWardWhenUnchanged()
    {
        await _state.LoadProvincesAsync();
        _state.SelectedProvince = ThaiNguyen;
        await _state.LoadWardsForProvinceAsync(ThaiNguyen.Code);
        _state.SelectedWard = QuyetThangWard;

        // Re-selecting same province must NOT wipe ward
        _state.SelectedProvince = ThaiNguyen;
        Assert.That(_state.SelectedWard, Is.EqualTo(QuyetThangWard));

        // Switching to different province must immediately clear ward
        _state.SelectedProvince = Hanoi;
        Assert.That(_state.SelectedWard, Is.Null);
    }

    [Test]
    public async Task ProvinceCascade_OutOfOrderWardResponseIsDiscarded()
    {
        var slowHanoiTcs = new TaskCompletionSource<IReadOnlyList<AdministrativeWardModel>>();
        _mockDivisionService.Setup(s => s.GetWardsByProvinceAsync("01", It.IsAny<CancellationToken>()))
            .Returns(slowHanoiTcs.Task);

        await _state.LoadProvincesAsync();
        _state.SelectedProvince = Hanoi;
        var hanoiLoad = _state.LoadWardsForProvinceAsync("01");

        // Switch quickly to Thai Nguyen before Hanoi finishes
        _state.SelectedProvince = ThaiNguyen;
        await _state.LoadWardsForProvinceAsync("19");

        // Now resolve stale Hanoi response
        slowHanoiTcs.SetResult([BaDinhWard]);
        await hanoiLoad;

        Assert.That(_state.FilteredWards.Select(w => w.Code), Is.EquivalentTo(new[] { "05437", "05440" }));
    }

    [Test]
    public async Task EditHydration_PreservesProvinceWardSavedPinAndLegacyUnknownAmenities_WithoutDirtyFlag()
    {
        var savedPin = new GeoCoordinate(21.5855, 105.8075);
        var detail = new LandlordListingDetailModel(
            "listing-1", "Modern Room", "10 Street, Xã Quyết Thắng, Tỉnh Thái Nguyên",
            2_500_000m, 0m, 25, "BoardingRoom", "Nice room", "Published", "Verified", true, true,
            ["https://img/1.jpg"], DateTime.UtcNow, null, savedPin.Latitude, savedPin.Longitude,
            AvailableRoomCount: 0,
            MaxOccupants: 2,
            AvailableFrom: "2026-12-15",
            RentalFees: new RentalFeesDto(
                new UtilityFeeDto(3500m, "PerKwh"),
                new UtilityFeeDto(null, "Free"),
                null, null, null,
                [new AdditionalFeeDto("Elevator", 50_000m, "PerMonth")]),
            AdministrativeAddress: new AdministrativeAddressDto("19", "Tỉnh Thái Nguyên", "05437", "Xã Quyết Thắng", "10 Street"),
            ContactInformation: new ContactInformationDto("Owner A", "0901234567", null, "Owner"),
            Amenities: ["aircon", "legacy_custom_token"],
            Facilities: new RoomFacilitiesDto("Shared", "Private", "None", "Shared"),
            RentalRules: new RentalRulesDto("Curfew", "23:00:00", false, false, true, "Conditional", "ID required", "Any", 0, 1, true));

        await _state.HydrateFromDetailAsync(detail);

        Assert.Multiple(() =>
        {
            Assert.That(_state.AvailableRoomCountText, Is.EqualTo("0"));
            Assert.That(_state.MaxOccupantsText, Is.EqualTo("2"));
            Assert.That(_state.HasAvailableFrom, Is.True);
            Assert.That(_state.SelectedProvince?.Code, Is.EqualTo("19"));
            Assert.That(_state.SelectedWard?.Code, Is.EqualTo("05437"));
            Assert.That(_state.ElectricityFee.AmountText, Is.EqualTo("3500"));
            Assert.That(_state.WaterFee.BillingTypeCode, Is.EqualTo("Free"));
            Assert.That(_state.OtherFees, Has.Count.EqualTo(1));
            Assert.That(_state.ContactZalo, Is.Empty);
            Assert.That(_state.GetSelectedAmenityCodes(), Is.EquivalentTo(new[] { "aircon" }));
            Assert.That(_state.PreservedLegacyUnknownAmenities, Is.EquivalentTo(new[] { "legacy_custom_token" }));
            Assert.That(_state.LocationResolutionState, Is.EqualTo(ListingLocationResolutionState.Saved));
            Assert.That(_state.HasUnsavedChanges(savedPin), Is.False);
        });

        // Must NOT auto-geocode over saved coordinates during Edit hydration
        _mockGeocodingService.Verify(g => g.GeocodeAddressAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Geocoding_OutOfOrderResponses_AndManualPinPriority_NeverOverwriteNewerState()
    {
        var firstTcs = new TaskCompletionSource<AddressGeocodeResult>();
        var secondCoord = new GeoCoordinate(21.6001, 105.8111);

        _mockGeocodingService.SetupSequence(g => g.GeocodeAddressAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(firstTcs.Task)
            .ReturnsAsync(AddressGeocodeResult.Success(secondCoord));

        GeoCoordinate? resolved = null;
        _state.AutoLocationResolved += c => resolved = c;

        await _state.LoadProvincesAsync();
        _state.SelectedProvince = ThaiNguyen;
        await _state.LoadWardsForProvinceAsync("19");
        _state.SelectedWard = QuyetThangWard;
        _state.StreetAddress = "10 Street A";

        var firstGeocode = _state.GeocodeAddressAsync();

        // User edits address to B and runs second geocode which completes immediately
        _state.StreetAddress = "20 Street B";
        await _state.GeocodeAddressAsync();
        Assert.That(resolved, Is.EqualTo(secondCoord));

        // Now stale response A arrives — must be ignored
        firstTcs.SetResult(AddressGeocodeResult.Success(new GeoCoordinate(21.1111, 105.1111)));
        await firstGeocode;
        Assert.That(resolved, Is.EqualTo(secondCoord));

        // Manual placement during an in-flight geocode must win
        var slowTcs = new TaskCompletionSource<AddressGeocodeResult>();
        _mockGeocodingService.Setup(g => g.GeocodeAddressAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(slowTcs.Task);

        var inFlight = _state.GeocodeAddressAsync();
        _state.RegisterManualLocationSelected();
        Assert.That(_state.LocationResolutionState, Is.EqualTo(ListingLocationResolutionState.ManualLocated));

        slowTcs.SetResult(AddressGeocodeResult.Success(new GeoCoordinate(20.0, 105.0)));
        await inFlight;
        Assert.That(_state.LocationResolutionState, Is.EqualTo(ListingLocationResolutionState.ManualLocated));
        Assert.That(resolved, Is.EqualTo(secondCoord));

        // Changing address after manual placement must mark coordinates Stale until a new location resolves
        _state.GeocodeDebounceDelay = TimeSpan.FromSeconds(5);
        var invalidated = false;
        _state.CoordinatesInvalidated += () => invalidated = true;
        _state.StreetAddress = "30 Street C";
        Assert.Multiple(() =>
        {
            Assert.That(_state.HasStaleCoordinates, Is.True);
            Assert.That(invalidated, Is.True);
        });
    }

    [Test]
    public void DraggableListingMap_RaisePinDragEnded_UpdatesValidCoordinatesAndRejectsInvalid()
    {
        var map = new DraggableListingMap();
        GeoCoordinate? dragged = null;
        map.PinDragEnded += (_, coord) => dragged = coord;

        map.RaisePinDragEnded(21.5891, 105.8123);
        Assert.That(dragged, Is.EqualTo(new GeoCoordinate(21.5891, 105.8123)));

        map.RaisePinDragEnded(999, 105.8123);
        Assert.That(dragged, Is.EqualTo(new GeoCoordinate(21.5891, 105.8123)));
    }

    [Test]
    public void StepperNavigation_AdvancesRewindsAndClampsWithinFourSteps()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_state.CurrentStep, Is.EqualTo(1));
            Assert.That(_state.StepProgressText, Is.EqualTo("Step 1/4"));
            Assert.That(_state.CanGoPrevious, Is.False);
            Assert.That(_state.IsStep1Visible, Is.True);
            Assert.That(_state.IsLastStep, Is.False);
        });

        _state.PreviousStep();
        Assert.That(_state.CurrentStep, Is.EqualTo(1));

        _state.GoToStep("3");
        Assert.Multiple(() =>
        {
            Assert.That(_state.CurrentStep, Is.EqualTo(3));
            Assert.That(_state.IsStep3Visible, Is.True);
            Assert.That(_state.IsStep2Completed, Is.True);
            Assert.That(_state.CanGoPrevious, Is.True);
        });

        _state.NextStep();
        Assert.Multiple(() =>
        {
            Assert.That(_state.CurrentStep, Is.EqualTo(4));
            Assert.That(_state.IsLastStep, Is.True);
            Assert.That(_state.IsNotLastStep, Is.False);
        });

        _state.NextStep();
        Assert.That(_state.CurrentStep, Is.EqualTo(4));
    }

    [Test]
    public void SmartZaloSuggestion_AppearsWhenPhoneEnteredAndAppliesOnCommand()
    {
        Assert.That(_state.ShowUsePhoneForZaloSuggestion, Is.False);

        _state.ContactPhone = "0901234567";
        Assert.Multiple(() =>
        {
            Assert.That(_state.ShowUsePhoneForZaloSuggestion, Is.True);
            Assert.That(_state.UsePhoneForZaloSuggestionText, Does.Contain("0901234567"));
        });

        _state.UsePhoneAsZalo();
        Assert.Multiple(() =>
        {
            Assert.That(_state.ContactZalo, Is.EqualTo("0901234567"));
            Assert.That(_state.ShowUsePhoneForZaloSuggestion, Is.False);
        });
    }

    [Test]
    public async Task SubmitListingAsync_JumpsToEarliestInvalidStepAndSurfacesExactError()
    {
        var createService = new Mock<ICreateListingService>();
        var mediaPicker = new Mock<IMediaPickerService>();
        var vm = new CreateListingViewModel(createService.Object, mediaPicker.Object);
        var scrolled = false;
        vm.ScrollToValidationErrorHandler = () => scrolled = true;

        // Start on Step 4 with invalid Title (Step 1) and invalid Price (Step 2)
        vm.Extended.GoToStep("4");
        vm.Title = "Short"; // < 10 chars -> Step 1 error
        vm.PriceText = "50.000"; // < 100,000 -> Step 2 error

        await vm.SubmitListingAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(vm.Extended.CurrentStep, Is.EqualTo(1), "Must jump to earliest invalid step (Step 1).");
            Assert.That(scrolled, Is.True);
            Assert.That(vm.HasError, Is.True);
            Assert.That(vm.ErrorMessage, Does.Contain("10 and 100 characters"));
        });
    }

    [TestCase("0", "0")]
    [TestCase("100000", "100.000")]
    [TestCase("1000000", "1.000.000")]
    [TestCase("25000000", "25.000.000")]
    [TestCase("100.0000", "1.000.000")]
    public void VndCurrencyEntryBehavior_FormatsMultiMillionAmountsWithoutOverflow(string input, string expected)
    {
        Assert.That(VndCurrencyEntryBehavior.FormatVndInput(input), Is.EqualTo(expected));
    }

    [Test]
    public async Task CreateListingRoute_NavigatesOnShellWithoutRoomsElementCollision()
    {
        var app = new Microsoft.Maui.Controls.Application();
        app.Resources["PageBackground"] = Microsoft.Maui.Graphics.Colors.White;
        app.Resources["PageBackgroundDark"] = Microsoft.Maui.Graphics.Colors.Black;
        app.Resources["CardBackground"] = Microsoft.Maui.Graphics.Colors.White;
        app.Resources["CardBackgroundDark"] = Microsoft.Maui.Graphics.Colors.Black;
        app.Resources["SurfaceSubtle"] = Microsoft.Maui.Graphics.Colors.LightGray;
        app.Resources["SurfaceSubtleDark"] = Microsoft.Maui.Graphics.Colors.DarkGray;
        app.Resources["BorderSubtle"] = Microsoft.Maui.Graphics.Colors.Gray;
        app.Resources["BorderSubtleDark"] = Microsoft.Maui.Graphics.Colors.DarkGray;
        app.Resources["TextPrimarySlate"] = Microsoft.Maui.Graphics.Colors.Black;
        app.Resources["TextPrimarySlateDark"] = Microsoft.Maui.Graphics.Colors.White;
        app.Resources["TextSecondarySlate"] = Microsoft.Maui.Graphics.Colors.Gray;
        app.Resources["TextSecondarySlateDark"] = Microsoft.Maui.Graphics.Colors.LightGray;
        app.Resources["TextMutedSlate"] = Microsoft.Maui.Graphics.Colors.Gray;
        app.Resources["TextMutedSlateDark"] = Microsoft.Maui.Graphics.Colors.LightGray;
        app.Resources["Error"] = Microsoft.Maui.Graphics.Colors.Red;
        app.Resources["Warning"] = Microsoft.Maui.Graphics.Colors.Orange;
        app.Resources["VerifiedBadgeBg"] = Microsoft.Maui.Graphics.Colors.LightGreen;
        app.Resources["VerifiedBadgeBgDark"] = Microsoft.Maui.Graphics.Colors.DarkGreen;
        app.Resources["VerifiedBadgeText"] = Microsoft.Maui.Graphics.Colors.DarkGreen;
        app.Resources["VerifiedBadgeTextDark"] = Microsoft.Maui.Graphics.Colors.LightGreen;
        app.Resources["PrimaryBrand"] = Microsoft.Maui.Graphics.Colors.Teal;
        app.Resources["PrimaryBrandDark"] = Microsoft.Maui.Graphics.Colors.LightSeaGreen;
        app.Resources["SecondaryButton"] = new Microsoft.Maui.Controls.Style(typeof(Microsoft.Maui.Controls.Button));
        Microsoft.Maui.Controls.Application.Current = app;

        var dispatcher = new Mock<Microsoft.Maui.Dispatching.IDispatcher>();
        dispatcher.SetupGet(d => d.IsDispatchRequired).Returns(false);
        dispatcher.Setup(d => d.Dispatch(It.IsAny<Action>())).Returns<Action>(a => { a(); return true; });
        var dispatcherProvider = new Mock<Microsoft.Maui.Dispatching.IDispatcherProvider>();
        dispatcherProvider.Setup(p => p.GetForCurrentThread()).Returns(dispatcher.Object);
        Microsoft.Maui.Dispatching.DispatcherProvider.SetCurrent(dispatcherProvider.Object);

        try
        {
            var createService = new Mock<ICreateListingService>();
            var mediaPicker = new Mock<IMediaPickerService>();
            var vm = new CreateListingViewModel(createService.Object, mediaPicker.Object, null, _mockDivisionService.Object, _mockGeocodingService.Object);

            var page = new CreateListingPage(vm);
            Assert.That(page.BindingContext, Is.SameAs(vm));
            Assert.That(vm.Extended.HasAvailableFrom, Is.False);

            var shell = new Microsoft.Maui.Controls.Shell();
            shell.Items.Add(new Microsoft.Maui.Controls.ShellContent
            {
                Route = RoomToRentRadar.Core.Constants.AppRoutes.RoomListings,
                Content = new Microsoft.Maui.Controls.ContentPage()
            });
            shell.Items.Add(new Microsoft.Maui.Controls.ShellContent
            {
                Route = "create-listing",
                ContentTemplate = new Microsoft.Maui.Controls.DataTemplate(() => new CreateListingPage(vm)),
                IsVisible = false
            });
            Microsoft.Maui.Controls.Routing.RegisterRoute(
                RoomToRentRadar.Core.Constants.AppRoutes.CreateListing,
                typeof(CreateListingPage));

            await shell.GoToAsync(RoomToRentRadar.Core.Constants.AppRoutes.CreateListing);

            Assert.That(shell.CurrentPage, Is.TypeOf<CreateListingPage>());
        }
        finally
        {
            Microsoft.Maui.Controls.Application.Current = null;
            Microsoft.Maui.Dispatching.DispatcherProvider.SetCurrent(null);
        }
    }

    [Test]
    public async Task ProvinceAndWardSearch_FiltersDiacriticInsensitivelyAndSelectsCleanly()
    {
        var state = new ListingExtendedFormState(_mockDivisionService.Object, _mockGeocodingService.Object);
        await state.LoadProvincesAsync();

        state.ToggleProvincePickerCommand.Execute(null);
        Assert.That(state.IsProvincePickerOpen, Is.True);

        state.ProvinceSearchText = "ha noi";
        Assert.That(state.FilteredProvinces, Has.Count.EqualTo(1));
        Assert.That(state.FilteredProvinces[0].Code, Is.EqualTo("01"));

        state.SelectProvinceCommand.Execute(state.FilteredProvinces[0]);
        Assert.That(state.SelectedProvince?.Code, Is.EqualTo("01"));
        Assert.That(state.IsProvincePickerOpen, Is.False);
        Assert.That(state.ProvinceSearchText, Is.Empty);

        await state.LoadWardsForProvinceAsync("01");
        state.ToggleWardPickerCommand.Execute(null);
        Assert.That(state.IsWardPickerOpen, Is.True);

        state.WardSearchText = "ba dinh";
        Assert.That(state.FilteredWards, Has.Count.EqualTo(1));
        Assert.That(state.FilteredWards[0].Code, Is.EqualTo("00001"));
        Assert.That(state.IsWardSelectorEnabled, Is.True);

        state.SelectWardCommand.Execute(state.FilteredWards[0]);
        Assert.That(state.SelectedWard?.Code, Is.EqualTo("00001"));
        Assert.That(state.IsWardPickerOpen, Is.False);
        Assert.That(state.WardSearchText, Is.Empty);
    }

    [Test]
    public async Task SubmitListing_WhenApiReturnsValidationFields_MapsFieldErrorsAndJumpsToEarliestStep()
    {
        var createService = new Mock<ICreateListingService>();
        createService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Failure("Please review the listing information and try again.") with
            {
                ValidationErrorFields = ["fees.electricityFee"]
            });

        var mediaPicker = new Mock<IMediaPickerService>();
        var vm = new CreateListingViewModel(
            createService.Object,
            mediaPicker.Object,
            null,
            _mockDivisionService.Object,
            _mockGeocodingService.Object);

        vm.Title = "Spacious room near campus";
        vm.SelectedRoomType = "BoardingRoom";
        vm.AreaText = "25";
        vm.PriceText = "2.500.000";
        vm.DepositText = "1.000.000";
        vm.Extended.GeocodeDebounceDelay = TimeSpan.FromMinutes(10);
        vm.Extended.AvailableRoomCountText = "2";
        vm.Extended.MaxOccupantsText = "3";
        vm.Extended.SelectedProvince = ThaiNguyen;
        vm.Extended.SelectedWard = QuyetThangWard;
        vm.Extended.StreetAddress = "123 Street";
        vm.Extended.RegisterManualLocationSelected();
        vm.Extended.ContactName = "Nguyen Van A";
        vm.Extended.ContactPhone = "0912345678";
        vm.Extended.LandlordType = "Owner";
        vm.Extended.SelectWashingMachine("Shared");
        vm.Extended.SelectBathroom("Private");
        vm.Extended.SelectKitchen("Private");
        vm.Extended.SelectParking("Shared");
        vm.Extended.SelectAccessHours("Unrestricted");
        vm.Extended.SelectLivesWithLandlord("false");
        vm.Extended.SelectAllowsPets("false");
        vm.Extended.SelectAllowsCooking("true");
        vm.Extended.SelectVisitorPolicy("Allowed");
        vm.Extended.SelectTenantGender("Any");
        vm.Extended.SelectedMinimumLeaseOption = ListingExtendedFormState.MinimumLeaseOptions[3];
        vm.Extended.SelectedPaymentCycleOption = ListingExtendedFormState.PaymentCycleOptions[1];
        vm.Extended.SelectHasRentalContract("true");
        vm.Address = "123 Street, Thai Nguyen";
        vm.Photos.Add(new ListingPhotoItem { FileName = "1.jpg", FilePath = "1.jpg", FileSizeBytes = 100 });
        vm.Photos.Add(new ListingPhotoItem { FileName = "2.jpg", FilePath = "2.jpg", FileSizeBytes = 100 });
        vm.Photos.Add(new ListingPhotoItem { FileName = "3.jpg", FilePath = "3.jpg", FileSizeBytes = 100 });
        vm.Extended.CurrentStep = 4;

        await vm.SubmitListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasError, Is.True);
            Assert.That(vm.Extended.ElectricityFee.ErrorMessage, Is.Not.Null.And.Not.Empty);
            Assert.That(vm.Extended.CurrentStep, Is.EqualTo(2));
            Assert.That(vm.ErrorMessage, Does.Contain("Electricity fee is invalid."));
        });
    }

    [Test]
    public void ValidateExtendedFields_StrictCreateMode_RequiresFacilitiesAndCoreRulesAndReportsStep3BeforeStep4()
    {
        _state.AvailableRoomCountText = "1";
        _state.MaxOccupantsText = "2";
        _state.SelectedProvince = ThaiNguyen;
        _state.SelectedWard = QuyetThangWard;
        _state.StreetAddress = "123 Z115 Street";
        _state.RegisterManualLocationSelected();
        _state.ContactName = "Nguyen Van A";
        _state.ContactPhone = "0912345678";
        _state.LandlordType = "Owner";

        // Missing Step 3 facilities and Step 4 rental rules
        var validMissingBoth = _state.ValidateExtendedFields(new GeoCoordinate(21.5855, 105.8075), requireExtendedFieldsOnCreate: true);
        var earliestStep3 = _state.GetEarliestExtendedValidationError();

        Assert.Multiple(() =>
        {
            Assert.That(validMissingBoth, Is.False);
            Assert.That(_state.WashingMachineError, Is.Not.Null);
            Assert.That(_state.BathroomError, Is.Not.Null);
            Assert.That(_state.KitchenError, Is.Not.Null);
            Assert.That(_state.ParkingError, Is.Not.Null);
            Assert.That(_state.AccessHoursError, Is.Not.Null);
            Assert.That(_state.LivesWithLandlordError, Is.Not.Null);
            Assert.That(_state.AllowsPetsError, Is.Not.Null);
            Assert.That(_state.AllowsCookingError, Is.Not.Null);
            Assert.That(_state.VisitorPolicyError, Is.Not.Null);
            Assert.That(_state.TenantGenderError, Is.Not.Null);
            Assert.That(_state.MinimumLeaseError, Is.Not.Null);
            Assert.That(_state.PaymentCycleError, Is.Not.Null);
            Assert.That(_state.HasRentalContractError, Is.Not.Null);
            Assert.That(earliestStep3.Step, Is.EqualTo(3));
        });

        // Fill Step 3 -> earliest error moves to Step 4
        _state.SelectWashingMachine("Shared");
        _state.SelectBathroom("Private");
        _state.SelectKitchen("Private");
        _state.SelectParking("Shared");
        var validMissingStep4 = _state.ValidateExtendedFields(new GeoCoordinate(21.5855, 105.8075), requireExtendedFieldsOnCreate: true);
        var earliestStep4 = _state.GetEarliestExtendedValidationError();

        Assert.Multiple(() =>
        {
            Assert.That(validMissingStep4, Is.False);
            Assert.That(earliestStep4.Step, Is.EqualTo(4));
        });

        // Fill all Step 4 core rules -> valid
        _state.SelectAccessHours("Unrestricted");
        _state.SelectLivesWithLandlord("false");
        _state.SelectAllowsPets("false");
        _state.SelectAllowsCooking("true");
        _state.SelectVisitorPolicy("Allowed");
        _state.SelectTenantGender("Any");
        _state.SelectedMinimumLeaseOption = ListingExtendedFormState.MinimumLeaseOptions[3];
        _state.SelectedPaymentCycleOption = ListingExtendedFormState.PaymentCycleOptions[1];
        _state.SelectHasRentalContract("true");

        Assert.That(_state.ValidateExtendedFields(new GeoCoordinate(21.5855, 105.8075), requireExtendedFieldsOnCreate: true), Is.True);
    }

    [Test]
    public void WholeVndRule_Accepts3500AndDotGrouped_RejectsFractionalWithoutStrippingSeparators()
    {
        Assert.Multiple(() =>
        {
            Assert.That(VndCurrencyEntryBehavior.FormatVndInput("3500"), Is.EqualTo("3.500"));
            Assert.That(VndCurrencyEntryBehavior.FormatVndInput("3.500"), Is.EqualTo("3.500"));
            Assert.That(VndCurrencyEntryBehavior.FormatVndInput("0,5"), Is.EqualTo("0,5"));
            Assert.That(VndCurrencyEntryBehavior.FormatVndInput("3.500,25"), Is.EqualTo("3.500,25"));
            Assert.That(VndCurrencyEntryBehavior.FormatVndInput("0.5"), Is.EqualTo("0.5"));

            Assert.That(ListingExtendedFormValidator.TryParseFeeAmount("3500", out var plain), Is.True);
            Assert.That(plain, Is.EqualTo(3500m));
            Assert.That(ListingExtendedFormValidator.TryParseFeeAmount("3.500", out var grouped), Is.True);
            Assert.That(grouped, Is.EqualTo(3500m));
            Assert.That(ListingExtendedFormValidator.TryParseFeeAmount("0,5", out _), Is.False);
            Assert.That(ListingExtendedFormValidator.TryParseFeeAmount("3.500,25", out _), Is.False);
            Assert.That(ListingExtendedFormValidator.TryParseFeeAmount("3500.25", out _), Is.False);
            Assert.That(ListingExtendedFormValidator.TryParseFeeAmount("0.5", out _), Is.False);
        });

        var fee = new UtilityFeeDraftItem(UtilityFeeKind.Electricity, "Electricity", ListingFeeBillingOptions.PerKwhOption);
        fee.AmountText = "0,5";
        Assert.That(fee.ErrorMessage, Is.Not.Null.And.Not.Empty);

        fee.AmountText = "3.500,25";
        Assert.That(fee.ErrorMessage, Is.Not.Null.And.Not.Empty);

        fee.AmountText = "3.500";
        Assert.That(fee.ErrorMessage, Is.Null);
    }

    [Test]
    public async Task EditLegacyListing_WithOutOfCatalogWard_AllowsPriceOnlySaveAndOmitsAdminAddressFields()
    {
        var state = new ListingExtendedFormState(_mockDivisionService.Object, _mockGeocodingService.Object);
        var detail = new LandlordListingDetailModel(
            ListingId: "legacy-1",
            Title: "Legacy room listing",
            Address: "123 Legacy St, Old Ward, Ha Noi",
            MonthlyRentVnd: 2_500_000m,
            DepositVnd: 1_000_000m,
            AreaM2: 20,
            RoomType: "BoardingRoom",
            Description: "Clean room",
            Status: "Active",
            ModerationState: "Approved",
            IsVerified: true,
            IsPubliclyVisible: true,
            ImageUrls: ["https://example.com/1.jpg", "https://example.com/2.jpg", "https://example.com/3.jpg"],
            CreatedAtUtc: DateTime.UtcNow,
            LastUpdatedUtc: null,
            Latitude: 21.0285,
            Longitude: 105.8542,
            AdministrativeAddress: new AdministrativeAddressDto("01", "Thanh pho Ha Noi", "99999", "Old Ward", "123 Legacy St"));

        await state.HydrateFromDetailAsync(detail);

        Assert.Multiple(() =>
        {
            Assert.That(state.SelectedProvince?.Code, Is.EqualTo("01"));
            Assert.That(state.SelectedWard, Is.Null);
            Assert.That(state.StreetAddress, Is.EqualTo("123 Legacy St"));
            Assert.That(state.ValidateExtendedFields(detail.Location, addressChangedOnEdit: false), Is.True);
            Assert.That(state.ProvinceError, Is.Null);
            Assert.That(state.WardError, Is.Null);
            Assert.That(state.StreetAddressError, Is.Null);
        });

        var payload = ListingExtendedRequestMapper.BuildUpdatePayload(state);
        Assert.Multiple(() =>
        {
            Assert.That(payload.Fields.ContainsKey("provinceCode"), Is.False);
            Assert.That(payload.Fields.ContainsKey("wardCode"), Is.False);
            Assert.That(payload.Fields.ContainsKey("streetAddress"), Is.False);
        });
    }

    [Test]
    public async Task EditListing_ClearingExistingAvailability_IsBlockedWhileZeroAndOriginallyNullStayAllowed()
    {
        var state = new ListingExtendedFormState(_mockDivisionService.Object, _mockGeocodingService.Object);
        var detailWithValues = new LandlordListingDetailModel(
            ListingId: "avail-1",
            Title: "Room with availability",
            Address: "123 Main St",
            MonthlyRentVnd: 2_500_000m,
            DepositVnd: 1_000_000m,
            AreaM2: 22,
            RoomType: "BoardingRoom",
            Description: "Desc",
            Status: "Active",
            ModerationState: "Approved",
            IsVerified: true,
            IsPubliclyVisible: true,
            ImageUrls: [],
            CreatedAtUtc: DateTime.UtcNow,
            LastUpdatedUtc: null,
            Latitude: 21.0285,
            Longitude: 105.8542,
            AvailableRoomCount: 3,
            MaxOccupants: 4);

        await state.HydrateFromDetailAsync(detailWithValues);

        state.AvailableRoomCountText = string.Empty;
        state.MaxOccupantsText = string.Empty;
        Assert.Multiple(() =>
        {
            Assert.That(state.ValidateExtendedFields(detailWithValues.Location), Is.False);
            Assert.That(state.AvailableRoomCountError, Is.Not.Null.And.Not.Empty);
            Assert.That(state.MaxOccupantsError, Is.Not.Null.And.Not.Empty);
        });

        state.AvailableRoomCountText = "0";
        state.MaxOccupantsText = "2";
        Assert.That(state.ValidateExtendedFields(detailWithValues.Location), Is.True);

        var legacyState = new ListingExtendedFormState(_mockDivisionService.Object, _mockGeocodingService.Object);
        var legacyDetail = detailWithValues with { AvailableRoomCount = null, MaxOccupants = null };
        await legacyState.HydrateFromDetailAsync(legacyDetail);
        Assert.That(legacyState.ValidateExtendedFields(legacyDetail.Location), Is.True);
    }

    [Test]
    public async Task ConfirmingSameLocationDuringPendingGeocode_PreventsStaleGeocodeOverwrite()
    {
        var geocodeTcs = new TaskCompletionSource<AddressGeocodeResult>();
        var pendingGeocoder = new Mock<IAddressGeocodingService>();
        pendingGeocoder
            .Setup(g => g.GeocodeAddressAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string _, CancellationToken ct) =>
            {
                ct.Register(() => geocodeTcs.TrySetCanceled(ct));
                return geocodeTcs.Task;
            });

        var createService = new Mock<ICreateListingService>();
        var mediaPicker = new Mock<IMediaPickerService>();
        var vm = new CreateListingViewModel(
            createService.Object,
            mediaPicker.Object,
            null,
            _mockDivisionService.Object,
            pendingGeocoder.Object);

        await vm.Extended.LoadProvincesAsync();
        vm.Extended.SelectedProvince = vm.Extended.Provinces[0];
        await vm.Extended.LoadWardsForProvinceAsync("01");
        vm.Extended.SelectedWard = vm.Extended.FilteredWards[0];
        vm.Extended.StreetAddress = "100 Main Street";

        var initialPin = new GeoCoordinate(21.0285, 105.8542);
        vm.LocationPickerHandler = _ => Task.FromResult(
            new ListingLocationPickerResult(ListingLocationPickerOutcome.Confirmed, initialPin));
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);
        Assert.That(vm.ConfirmedLocation, Is.EqualTo(initialPin));

        // Start a pending geocode, then confirm the exact same pin on the map picker before geocode completes.
        var pendingGeocodeTask = vm.Extended.GeocodeAddressCommand.ExecuteAsync(null);
        await vm.OpenLocationPickerCommand.ExecuteAsync(null);

        geocodeTcs.TrySetResult(AddressGeocodeResult.Success(new GeoCoordinate(21.9999, 105.9999)));
        await pendingGeocodeTask;

        Assert.Multiple(() =>
        {
            Assert.That(vm.ConfirmedLocation, Is.EqualTo(initialPin));
            Assert.That(vm.Extended.LocationResolutionState, Is.EqualTo(ListingLocationResolutionState.ManualLocated));
        });
    }
}
