using Moq;
using NUnit.Framework;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.RoomListings;
using RoomToRentRadar.ViewModels.RoomListings;
using RoomToRentRadar.Views.RoomListings;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class CreateListingViewModelTests
{
    private Mock<ICreateListingService> _mockCreateListingService = null!;
    private Mock<IMediaPickerService> _mockMediaPickerService = null!;
    private CreateListingViewModel _viewModel = null!;

    [SetUp]
    public void SetUp()
    {
        _mockCreateListingService = new Mock<ICreateListingService>();
        _mockMediaPickerService = new Mock<IMediaPickerService>();

        _viewModel = new CreateListingViewModel(
            _mockCreateListingService.Object,
            _mockMediaPickerService.Object);
    }

    [Test]
    public void Constructor_InitializesDefaults()
    {
        Assert.That(_viewModel.RoomTypeOptions, Is.Not.Null);
        Assert.That(_viewModel.RoomTypeOptions.Count, Is.EqualTo(4));
        Assert.That(_viewModel.Photos, Is.Empty);
        Assert.That(_viewModel.IsSubmitting, Is.False);
        Assert.That(_viewModel.HasError, Is.False);
        Assert.That(_viewModel.IsSuccess, Is.False);
    }

    [Test]
    public async Task LocationPicker_ConfirmThenCancelPreservesSelectionAndForm()
    {
        var location = new GeoCoordinate(21.5855, 105.8075);
        var photo = new ListingPhotoItem { FilePath = "room.jpg", FileName = "room.jpg" };
        _viewModel.Title = "Room near campus";
        _viewModel.Address = "Campus road";
        _viewModel.TitleError = "Prior validation";
        _viewModel.Photos.Add(photo);
        _viewModel.LocationPickerHandler = _ => Task.FromResult(
            new ListingLocationPickerResult(ListingLocationPickerOutcome.Confirmed, location));

        await _viewModel.OpenLocationPickerAsync();

        GeoCoordinate? reopenedAt = null;
        _viewModel.LocationPickerHandler = initial =>
        {
            reopenedAt = initial;
            return Task.FromResult(new ListingLocationPickerResult(ListingLocationPickerOutcome.Cancelled));
        };
        await _viewModel.OpenLocationPickerAsync();

        Assert.Multiple(() =>
        {
            Assert.That(reopenedAt, Is.EqualTo(location));
            Assert.That(_viewModel.ConfirmedLocation, Is.EqualTo(location));
            Assert.That(_viewModel.Title, Is.EqualTo("Room near campus"));
            Assert.That(_viewModel.Address, Is.EqualTo("Campus road"));
            Assert.That(_viewModel.TitleError, Is.EqualTo("Prior validation"));
            Assert.That(_viewModel.Photos, Is.EqualTo(new[] { photo }));
        });
    }

    [Test]
    public async Task LocationPicker_DoubleOpenAndSubmitAreBlockedUntilNavigationCompletes()
    {
        var gate = new TaskCompletionSource<ListingLocationPickerResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var opens = 0;
        _viewModel.LocationPickerHandler = _ =>
        {
            opens++;
            return gate.Task;
        };

        var firstOpen = _viewModel.OpenLocationPickerAsync();
        await _viewModel.OpenLocationPickerAsync();
        await _viewModel.SubmitListingAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(opens, Is.EqualTo(1));
            Assert.That(_viewModel.CanSubmit, Is.False);
            Assert.That(_viewModel.ShouldBlockNavigation(), Is.False);
            Assert.That(_viewModel.HasError, Is.False);
        });
        _mockCreateListingService.VerifyNoOtherCalls();

        gate.SetResult(new(ListingLocationPickerOutcome.Cancelled));
        await firstOpen;

        Assert.That(_viewModel.CanSubmit, Is.True);
    }

    [Test]
    public async Task LocationPicker_NavigationFailureReleasesGuardAndCanBeRetried()
    {
        _viewModel.LocationPickerHandler = _ => throw new InvalidOperationException("Navigation failed.");

        await _viewModel.OpenLocationPickerAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasLocationNavigationError, Is.True);
            Assert.That(_viewModel.CanSubmit, Is.True);
            Assert.That(_viewModel.ConfirmedLocation, Is.Null);
        });

        _viewModel.LocationPickerHandler = _ => Task.FromResult(
            new ListingLocationPickerResult(ListingLocationPickerOutcome.Confirmed, new GeoCoordinate(0, 0)));
        await _viewModel.OpenLocationPickerAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasLocationNavigationError, Is.False);
            Assert.That(_viewModel.ConfirmedLocation, Is.EqualTo(new GeoCoordinate(0, 0)));
        });
    }

    [Test]
    public async Task LocationPicker_AccountSwitchDropsOldSelectionAndIgnoresPendingResult()
    {
        var activeEpoch = 1L;
        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(service => service.SessionEpoch).Returns(() => activeEpoch);
        var viewModel = new CreateListingViewModel(
            _mockCreateListingService.Object, _mockMediaPickerService.Object, session.Object);
        var location = new GeoCoordinate(21, 105);
        viewModel.LocationPickerHandler = _ => Task.FromResult(
            new ListingLocationPickerResult(ListingLocationPickerOutcome.Confirmed, location));
        await viewModel.OpenLocationPickerAsync();
        Assert.That(viewModel.ConfirmedLocation, Is.EqualTo(location));

        var gate = new TaskCompletionSource<ListingLocationPickerResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.LocationPickerHandler = _ => gate.Task;
        var pendingOpen = viewModel.OpenLocationPickerAsync();

        activeEpoch++;
        gate.SetResult(new(ListingLocationPickerOutcome.Confirmed, new GeoCoordinate(22, 106)));
        await pendingOpen;
        Assert.That(viewModel.ConfirmedLocation, Is.Null);

        GeoCoordinate? reopenedAt = location;
        viewModel.LocationPickerHandler = initial =>
        {
            reopenedAt = initial;
            return Task.FromResult(new ListingLocationPickerResult(ListingLocationPickerOutcome.Cancelled));
        };
        await viewModel.OpenLocationPickerAsync();

        Assert.That(reopenedAt, Is.Null);
    }

    #region Title Validation Tests

    [TestCase("")]
    [TestCase("   ")]
    [TestCase(null)]
    public void ValidateForm_EmptyTitle_SetsTitleError(string? title)
    {
        _viewModel.Title = title!;
        _viewModel.ValidateForm();

        Assert.That(_viewModel.TitleError, Is.Not.Null);
        Assert.That(_viewModel.TitleError, Does.Contain("enter a listing title"));
    }

    [Test]
    public void ValidateForm_TitleTooShort_SetsTitleError()
    {
        _viewModel.Title = "Ngắn quá"; // 8 chars
        _viewModel.ValidateForm();

        Assert.That(_viewModel.TitleError, Is.Not.Null);
        Assert.That(_viewModel.TitleError, Does.Contain("between 10 and 100 characters"));
    }

    [Test]
    public void ValidateForm_TitleTooLong_SetsTitleError()
    {
        _viewModel.Title = new string('A', 101);
        _viewModel.ValidateForm();

        Assert.That(_viewModel.TitleError, Is.Not.Null);
        Assert.That(_viewModel.TitleError, Does.Contain("between 10 and 100 characters"));
    }

    [Test]
    public void ValidateForm_ValidTitle_HasNoTitleError()
    {
        _viewModel.Title = "Phòng trọ sinh viên khép kín gần ICTU";
        _viewModel.ValidateForm();

        Assert.That(_viewModel.TitleError, Is.Null);
    }

    #endregion

    #region Room Type Validation Tests

    [Test]
    public void ValidateForm_NoRoomType_SetsRoomTypeError()
    {
        _viewModel.SelectedRoomType = null;
        _viewModel.ValidateForm();

        Assert.That(_viewModel.RoomTypeError, Is.Not.Null);
        Assert.That(_viewModel.RoomTypeError, Does.Contain("select a property type"));
    }

    [Test]
    public void ValidateForm_InvalidRoomType_SetsRoomTypeError()
    {
        _viewModel.SelectedRoomType = "PenthouseLuxury";
        _viewModel.ValidateForm();

        Assert.That(_viewModel.RoomTypeError, Is.Not.Null);
        Assert.That(_viewModel.RoomTypeError, Does.Contain("invalid"));
    }

    [TestCase("BoardingRoom")]
    [TestCase("MiniApartment")]
    [TestCase("WholeHouse")]
    [TestCase("Dormitory")]
    public void ValidateForm_ValidRoomType_HasNoRoomTypeError(string roomType)
    {
        _viewModel.SelectRoomType(roomType);
        _viewModel.ValidateForm();

        Assert.That(_viewModel.RoomTypeError, Is.Null);
        Assert.That(_viewModel.SelectedRoomType, Is.EqualTo(roomType));
    }

    #endregion

    #region Area Validation Tests

    [TestCase("")]
    [TestCase("   ")]
    public void ValidateForm_EmptyArea_SetsAreaError(string areaText)
    {
        _viewModel.AreaText = areaText;
        _viewModel.ValidateForm();

        Assert.That(_viewModel.AreaError, Is.Not.Null);
        Assert.That(_viewModel.AreaError, Does.Contain("enter the room area"));
    }

    [TestCase("abc")]
    [TestCase("twenty")]
    [TestCase("NaN")]
    [TestCase("nan")]
    [TestCase("Infinity")]
    [TestCase("-Infinity")]
    public void ValidateForm_InvalidAreaFormat_SetsAreaError(string areaText)
    {
        _viewModel.AreaText = areaText;
        _viewModel.ValidateForm();

        Assert.That(_viewModel.AreaError, Does.Contain("valid number").Or.Contain("between 5 m² and 200 m²"));
    }

    [TestCase("4.9")]
    [TestCase("0")]
    [TestCase("-10")]
    public void ValidateForm_AreaLessThan5_SetsAreaError(string areaText)
    {
        _viewModel.AreaText = areaText;
        _viewModel.ValidateForm();

        Assert.That(_viewModel.AreaError, Does.Contain("between 5 m² and 200 m²"));
    }

    [TestCase("200.1")]
    [TestCase("350")]
    public void ValidateForm_AreaGreaterThan200_SetsAreaError(string areaText)
    {
        _viewModel.AreaText = areaText;
        _viewModel.ValidateForm();

        Assert.That(_viewModel.AreaError, Does.Contain("between 5 m² and 200 m²"));
    }

    [TestCase("25")]
    [TestCase("25.5")]
    [TestCase("25,5")]
    [TestCase("5")]
    [TestCase("200")]
    public void ValidateForm_ValidArea_HasNoAreaError(string areaText)
    {
        _viewModel.AreaText = areaText;
        _viewModel.ValidateForm();

        Assert.That(_viewModel.AreaError, Is.Null);
    }

    #endregion

    #region Address Validation Tests

    [TestCase("")]
    [TestCase("   ")]
    public void ValidateForm_EmptyAddress_SetsAddressError(string address)
    {
        _viewModel.Address = address;
        _viewModel.ValidateForm();

        Assert.That(_viewModel.AddressError, Does.Contain("enter the room address"));
    }

    [Test]
    public void ValidateForm_AddressTooLong_SetsAddressError()
    {
        _viewModel.Address = new string('X', 501);
        _viewModel.ValidateForm();

        Assert.That(_viewModel.AddressError, Does.Contain("exceed 500 characters"));
    }

    [Test]
    public void ValidateForm_ValidAddress_HasNoAddressError()
    {
        _viewModel.Address = "Ngõ 12 Đường Z115, Xã Quyết Thắng, TP. Thái Nguyên";
        _viewModel.ValidateForm();

        Assert.That(_viewModel.AddressError, Is.Null);
    }

    #endregion

    #region Price & Deposit Validation Tests

    [TestCase("")]
    [TestCase("abc")]
    public void ValidateForm_EmptyOrInvalidPrice_SetsPriceError(string priceText)
    {
        _viewModel.PriceText = priceText;
        _viewModel.ValidateForm();

        Assert.That(_viewModel.PriceError, Is.Not.Null);
    }

    [TestCase("99999")]
    [TestCase("50000001")]
    public void ValidateForm_PriceOutOfRange_SetsPriceError(string priceText)
    {
        _viewModel.PriceText = priceText;
        _viewModel.ValidateForm();

        Assert.That(_viewModel.PriceError, Does.Contain("between 100,000 ₫ and 50,000,000 ₫"));
    }

    [TestCase("1500000")]
    [TestCase("1.500.000")]
    [TestCase("1,500,000")]
    public void ValidateForm_ValidPrice_HasNoPriceError(string priceText)
    {
        _viewModel.PriceText = priceText;
        _viewModel.ValidateForm();

        Assert.That(_viewModel.PriceError, Is.Null);
        Assert.That(_viewModel.FormattedPricePreview, Does.Contain("1.500.000"));
        Assert.That(_viewModel.FormattedPricePreview, Does.Contain("month"));
    }

    [TestCase("-1000")]
    public void ValidateForm_DepositNegative_SetsDepositError(string depositText)
    {
        _viewModel.PriceText = "2000000";
        _viewModel.DepositText = depositText;
        _viewModel.ValidateForm();

        Assert.That(_viewModel.DepositError, Does.Contain("cannot be negative"));
    }

    [TestCase("0")]
    public void ValidateForm_DepositZero_HasNoDepositError(string depositText)
    {
        _viewModel.PriceText = "2000000";
        _viewModel.DepositText = depositText;
        _viewModel.ValidateForm();

        Assert.That(_viewModel.DepositError, Is.Null);
        Assert.That(_viewModel.FormattedDepositPreview, Does.Contain("No deposit required"));
    }

    [Test]
    public void ValidateForm_DepositExceedsThreeTimesRent_SetsDepositError()
    {
        _viewModel.PriceText = "2000000";
        _viewModel.DepositText = "6000001"; // > 3 * 2,000,000
        _viewModel.ValidateForm();

        Assert.That(_viewModel.DepositError, Does.Contain("cannot exceed 3 times the monthly rent"));
    }

    [Test]
    public void ValidateForm_DepositExactlyThreeTimesRent_HasNoDepositError()
    {
        _viewModel.PriceText = "2000000";
        _viewModel.DepositText = "6000000"; // = 3 * 2,000,000
        _viewModel.ValidateForm();

        Assert.That(_viewModel.DepositError, Is.Null);
    }

    #endregion

    #region Photos Validation Tests

    [Test]
    public void ValidateForm_LessThan3Photos_SetsPhotosError()
    {
        AddTestPhotos(2);

        _viewModel.ValidateForm();

        Assert.That(_viewModel.PhotosError, Does.Contain("at least 3 room photos"));
        Assert.That(_viewModel.HasMinimumPhotos, Is.False);
    }

    [Test]
    public void ValidateForm_AtLeast3Photos_HasNoPhotosError()
    {
        AddTestPhotos(3);

        _viewModel.ValidateForm();

        Assert.That(_viewModel.PhotosError, Is.Null);
        Assert.That(_viewModel.HasMinimumPhotos, Is.True);
        Assert.That(_viewModel.Photos[0].IsCover, Is.True);
    }

    [Test]
    public void ValidateForm_OversizedPhoto_SetsPhotosError()
    {
        AddTestPhotos(3);
        _viewModel.Photos.Add(new ListingPhotoItem
        {
            FilePath = "C:/photos/huge.jpg",
            FileName = "huge.jpg",
            FileSizeBytes = CreateListingViewModel.MaxPhotoSizeBytes + 1024
        });

        _viewModel.ValidateForm();

        Assert.That(_viewModel.PhotosError, Does.Contain("exceeds the maximum allowed size"));
    }

    [Test]
    public async Task PickPhotosCommand_FiltersInvalidExtension()
    {
        var picked = new List<ListingPhotoItem>
        {
            new() { FilePath = "C:/doc.pdf", FileName = "doc.pdf", FileSizeBytes = 50000 },
            new() { FilePath = "C:/valid.jpg", FileName = "valid.jpg", FileSizeBytes = 50000 }
        };

        _mockMediaPickerService
            .Setup(s => s.PickPhotosAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(picked);

        await _viewModel.PickPhotosCommand.ExecuteAsync(null);

        Assert.That(_viewModel.Photos.Count, Is.EqualTo(1));
        Assert.That(_viewModel.Photos[0].FileName, Is.EqualTo("valid.jpg"));
    }

    [Test]
    public void RemovePhotoCommand_RemovesPhotoAndUpdatesCover()
    {
        AddTestPhotos(3);
        var firstPhoto = _viewModel.Photos[0];
        var secondPhoto = _viewModel.Photos[1];

        _viewModel.RemovePhotoCommand.Execute(firstPhoto);

        Assert.That(_viewModel.Photos.Count, Is.EqualTo(2));
        Assert.That(_viewModel.Photos[0], Is.EqualTo(secondPhoto));
        Assert.That(_viewModel.Photos[0].IsCover, Is.True);
        Assert.That(_viewModel.PhotosError, Does.Contain("at least 3 room photos"));
    }

    #endregion

    #region Full Form Submit Tests

    [Test]
    public async Task SubmitListing_WhenFormInvalid_DoesNotCallService()
    {
        // Missing required fields
        _viewModel.Title = "";

        await _viewModel.SubmitListingCommand.ExecuteAsync(null);

        Assert.That(_viewModel.HasError, Is.True);
        Assert.That(_viewModel.ErrorMessage, Does.Contain("fix the highlighted fields"));
        _mockCreateListingService.Verify(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task SubmitListing_WhenValid_CallsServiceAndSetsSuccess()
    {
        FillValidFormData();

        _mockCreateListingService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Success("listing-123"));

        await _viewModel.SubmitListingCommand.ExecuteAsync(null);

        Assert.That(_viewModel.IsSuccess, Is.True);
        Assert.That(_viewModel.SuccessMessage, Does.Contain("created successfully"));
        Assert.That(_viewModel.HasError, Is.False);
        _mockCreateListingService.Verify(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task SubmitListing_WhenServiceFails_SetsErrorMessage()
    {
        FillValidFormData();

        _mockCreateListingService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Failure("Máy chủ quá tải, vui lòng thử lại sau."));

        await _viewModel.SubmitListingCommand.ExecuteAsync(null);

        Assert.That(_viewModel.IsSuccess, Is.False);
        Assert.That(_viewModel.HasError, Is.True);
        Assert.That(_viewModel.ErrorMessage, Does.Contain("Máy chủ quá tải"));
    }

    [Test]
    public async Task SubmitListing_UsesConfirmedSnapshotAndAppliesAuthoritativeResponse()
    {
        FillValidFormData();
        var selected = new GeoCoordinate(21.5855, 105.8075);
        var persisted = selected with { Latitude = 21.58550001 };
        var photos = _viewModel.Photos.ToArray();
        var result = new TaskCompletionSource<CreateListingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CreateListingRequest? sent = null;
        _viewModel.LocationPickerHandler = _ => Task.FromResult(
            new ListingLocationPickerResult(ListingLocationPickerOutcome.Confirmed, selected));
        await _viewModel.OpenLocationPickerAsync();

        _mockCreateListingService.Setup(service => service.CreateListingAsync(
                It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .Returns((CreateListingRequest request, CancellationToken _) =>
            {
                sent = request;
                return result.Task;
            });

        var submit = _viewModel.SubmitListingAsync(CancellationToken.None);
        await _viewModel.SubmitListingAsync(CancellationToken.None);
        await _viewModel.OpenLocationPickerAsync();

        Assert.Multiple(() =>
        {
            Assert.That(sent, Is.Not.Null);
            Assert.That(sent!.Location, Is.EqualTo(selected));
            Assert.That(sent.Photos, Is.EqualTo(photos));
            Assert.That(_viewModel.LocationSummary, Is.EqualTo(ListingLocation.Describe(selected)));
            Assert.That(_viewModel.OpenLocationPickerCommand.CanExecute(null), Is.False);
        });

        result.SetResult(CreateListingResult.Success("listing-123") with { PersistedLocation = persisted });
        await submit;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsSuccess, Is.True);
            Assert.That(_viewModel.ConfirmedLocation, Is.EqualTo(persisted));
            Assert.That(_viewModel.LocationSummary, Is.EqualTo(ListingLocation.Describe(persisted, saved: true)));
            Assert.That(_viewModel.Photos, Is.EqualTo(photos));
        });
        _mockCreateListingService.Verify(service => service.CreateListingAsync(
            It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task SubmitListing_CoordinateErrorPreservesFormPhotosAndConfirmedLocation()
    {
        FillValidFormData();
        var title = _viewModel.Title;
        var photos = _viewModel.Photos.ToArray();
        var selected = new GeoCoordinate(21.5855, 105.8075);
        _viewModel.LocationPickerHandler = _ => Task.FromResult(
            new ListingLocationPickerResult(ListingLocationPickerOutcome.Confirmed, selected));
        await _viewModel.OpenLocationPickerAsync();
        _mockCreateListingService.Setup(service => service.CreateListingAsync(
                It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Failure(AppResources.GetString("ListingSubmit_InvalidLocation"))
                with { HasLocationError = true });

        await _viewModel.SubmitListingAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.HasError, Is.True);
            Assert.That(_viewModel.HasLocationSubmissionError, Is.True);
            Assert.That(_viewModel.Title, Is.EqualTo(title));
            Assert.That(_viewModel.Photos, Is.EqualTo(photos));
            Assert.That(_viewModel.ConfirmedLocation, Is.EqualTo(selected));
            Assert.That(_viewModel.LocationSummary, Is.EqualTo(ListingLocation.Describe(selected)));
        });
    }

    [Test]
    public async Task SubmitListing_InvalidSavedLocationKeepsConfirmedSelectionAndShowsWarning()
    {
        FillValidFormData();
        var selected = new GeoCoordinate(21.5855, 105.8075);
        _viewModel.LocationPickerHandler = _ => Task.FromResult(
            new ListingLocationPickerResult(ListingLocationPickerOutcome.Confirmed, selected));
        await _viewModel.OpenLocationPickerAsync();
        _mockCreateListingService.Setup(service => service.CreateListingAsync(
                It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Success("listing-123") with { HasLocationResponseWarning = true });

        await _viewModel.SubmitListingAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsSuccess, Is.True);
            Assert.That(_viewModel.HasLocationResponseWarning, Is.True);
            Assert.That(_viewModel.ConfirmedLocation, Is.EqualTo(selected));
            Assert.That(_viewModel.LocationSummary, Is.EqualTo(ListingLocation.Describe(selected)));
        });
    }

    [Test]
    public void SubmitListing_WhenCancelled_RethrowsOperationCanceledException()
    {
        FillValidFormData();

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        _mockCreateListingService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException(cts.Token));

        Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await _viewModel.SubmitListingAsync(cts.Token));

        Assert.That(_viewModel.IsSubmitting, Is.False);
    }

    #endregion

    [Test]
    public async Task GoBackAsync_WhenNavigationBackHandlerProvided_InvokesHandler()
    {
        var invoked = false;
        _viewModel.NavigationBackHandler = () =>
        {
            invoked = true;
            return Task.CompletedTask;
        };

        await _viewModel.GoBackCommand.ExecuteAsync(null);

        Assert.That(invoked, Is.True);
    }

    [Test]
    public async Task SubmitListing_WhenSuccess_ShowsSuccessPopupThenNavigatesBack()
    {
        FillValidFormData();
        var events = new List<string>();

        _mockCreateListingService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Success("listing-123"));

        _viewModel.ResultPopupHandler = (_, _, isSuccess) =>
        {
            events.Add($"popup:{isSuccess}");
            return Task.CompletedTask;
        };
        _viewModel.NavigationBackHandler = () =>
        {
            events.Add("back");
            return Task.CompletedTask;
        };

        await _viewModel.SubmitListingCommand.ExecuteAsync(null);

        Assert.That(events, Is.EqualTo(new[] { "popup:True", "back" }));
    }

    [Test]
    public async Task SubmitListing_WhenSuccess_HidesSubmittingOverlayBeforeShowingApprovalPopupAndNavigatesOnDismiss()
    {
        FillValidFormData();
        var serviceGate = new TaskCompletionSource<CreateListingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var popupOpened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var popupGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool? isSubmittingWhenPopupOpened = null;
        string? popupTitle = null;
        string? popupMessage = null;
        var navigatedBack = false;

        _mockCreateListingService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .Returns(serviceGate.Task);

        _viewModel.ResultPopupHandler = (title, message, isSuccess) =>
        {
            isSubmittingWhenPopupOpened = _viewModel.IsSubmitting;
            popupTitle = title;
            popupMessage = message;
            Assert.That(isSuccess, Is.True);
            popupOpened.TrySetResult();
            return popupGate.Task;
        };
        _viewModel.NavigationBackHandler = () =>
        {
            navigatedBack = true;
            return Task.CompletedTask;
        };

        var submitTask = _viewModel.SubmitListingCommand.ExecuteAsync(null);
        Assert.That(_viewModel.IsSubmitting, Is.True);

        serviceGate.SetResult(CreateListingResult.Success("listing-123"));
        await popupOpened.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Multiple(() =>
        {
            Assert.That(isSubmittingWhenPopupOpened, Is.False);
            Assert.That(_viewModel.IsSubmitting, Is.False);
            Assert.That(popupTitle, Is.EqualTo("Success"));
            Assert.That(popupMessage, Does.Contain("created successfully"));
            Assert.That(navigatedBack, Is.False);
            Assert.That(_viewModel.CanSubmit, Is.False);
            Assert.That(_viewModel.ShouldBlockNavigation(), Is.False);
        });

        popupGate.SetResult(true);
        await submitTask;

        Assert.Multiple(() =>
        {
            Assert.That(navigatedBack, Is.True);
            Assert.That(_viewModel.CanSubmit, Is.True);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SubmitListing_WhenServiceFailsOrThrows_HidesSubmittingOverlayBeforeShowingFailurePopup(bool throwsException)
    {
        FillValidFormData();
        bool? isSubmittingWhenPopupOpened = null;
        bool? popupIsSuccess = null;

        if (throwsException)
        {
            _mockCreateListingService
                .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Boom"));
        }
        else
        {
            _mockCreateListingService
                .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(CreateListingResult.Failure("Server error"));
        }

        _viewModel.ResultPopupHandler = (_, _, isSuccess) =>
        {
            isSubmittingWhenPopupOpened = _viewModel.IsSubmitting;
            popupIsSuccess = isSuccess;
            return Task.CompletedTask;
        };

        await _viewModel.SubmitListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(isSubmittingWhenPopupOpened, Is.False);
            Assert.That(popupIsSuccess, Is.False);
            Assert.That(_viewModel.IsSubmitting, Is.False);
            Assert.That(_viewModel.HasError, Is.True);
        });
    }

    [Test]
    public async Task SubmitListing_WhenInvalidOrFailed_ShowsFailurePopupWithoutNavigatingBack()
    {
        var popupResults = new List<bool>();
        var navigatedBack = false;

        _viewModel.ResultPopupHandler = (_, _, isSuccess) =>
        {
            popupResults.Add(isSuccess);
            return Task.CompletedTask;
        };
        _viewModel.NavigationBackHandler = () =>
        {
            navigatedBack = true;
            return Task.CompletedTask;
        };

        await _viewModel.SubmitListingCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(popupResults, Is.EqualTo(new[] { false }));
            Assert.That(navigatedBack, Is.False);
        });

        FillValidFormData();
        _mockCreateListingService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateListingResult.Failure("Upload failed"));

        await _viewModel.SubmitListingCommand.ExecuteAsync(null);
        Assert.Multiple(() =>
        {
            Assert.That(popupResults, Is.EqualTo(new[] { false, false }));
            Assert.That(navigatedBack, Is.False);
        });
    }

    [Test]
    public async Task SubmitListing_WhileInFlight_ExposesIsSubmittingForLoadingOverlayAndBlocksGoBack()
    {
        FillValidFormData();
        var gate = new TaskCompletionSource<CreateListingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var backInvoked = false;
        _viewModel.NavigationBackHandler = () =>
        {
            backInvoked = true;
            return Task.CompletedTask;
        };

        _mockCreateListingService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .Returns(gate.Task);

        var submitTask = _viewModel.SubmitListingCommand.ExecuteAsync(null);
        await _viewModel.GoBackCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsSubmitting, Is.True);
            Assert.That(_viewModel.CanSubmit, Is.False);
            Assert.That(backInvoked, Is.False);
        });

        gate.SetResult(CreateListingResult.Success("listing-loading-1"));
        await submitTask;

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsSubmitting, Is.False);
            Assert.That(_viewModel.CanSubmit, Is.True);
            Assert.That(_viewModel.IsSuccess, Is.True);
        });
    }

    [Test]
    public async Task SubmitListing_StopWaitingReleasesNavigationWhenServiceIgnoresCancellation()
    {
        FillValidFormData();
        var serviceGate = new TaskCompletionSource<CreateListingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken requestToken = default;
        _mockCreateListingService
            .Setup(service => service.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .Returns((CreateListingRequest _, CancellationToken token) =>
            {
                requestToken = token;
                return serviceGate.Task;
            });

        var submission = _viewModel.SubmitListingCommand.ExecuteAsync(null);
        _viewModel.CancelSubmissionCommand.Execute(null);
        try
        {
            await submission.WaitAsync(TimeSpan.FromSeconds(2));

            Assert.Multiple(() =>
            {
                Assert.That(requestToken.IsCancellationRequested, Is.True);
                Assert.That(_viewModel.IsSubmitting, Is.False);
                Assert.That(_viewModel.ShouldBlockNavigation(), Is.False);
                Assert.That(_viewModel.CanSubmit, Is.True);
                Assert.That(_viewModel.HasError, Is.True);
            });
        }
        finally
        {
            serviceGate.TrySetResult(CreateListingResult.Success("late-result"));
        }

        Assert.That(_viewModel.IsSuccess, Is.False);
    }

    [Test]
    public async Task NavigationGuard_WhileSubmitting_BlocksBackUntilCompleteAndAllowsSessionExpiry()
    {
        var isAuthenticated = true;
        var sessionEpoch = 10L;
        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(() => isAuthenticated);
        session.SetupGet(s => s.SessionEpoch).Returns(() => sessionEpoch);

        var viewModel = new CreateListingViewModel(
            _mockCreateListingService.Object,
            _mockMediaPickerService.Object,
            session.Object);
        FillValidFormData(viewModel);

        var gate = new TaskCompletionSource<CreateListingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _mockCreateListingService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .Returns(gate.Task);

        var backHandlerCalls = 0;
        viewModel.NavigationBackHandler = () =>
        {
            backHandlerCalls++;
            return Task.CompletedTask;
        };

        var submitTask = viewModel.SubmitListingCommand.ExecuteAsync(null);
        await viewModel.GoBackCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.ShouldBlockNavigation(), Is.True);
            Assert.That(viewModel.ShouldBlockNavigation(isForcedSessionRedirect: true), Is.False);
            Assert.That(backHandlerCalls, Is.Zero);
        });

        // Simulate forced session expiry while submission is still in flight
        isAuthenticated = false;
        sessionEpoch++;
        Assert.That(viewModel.ShouldBlockNavigation(), Is.False);

        // Restore active session and finish submission cleanly
        isAuthenticated = true;
        sessionEpoch = 10L;
        Assert.That(viewModel.ShouldBlockNavigation(), Is.True);

        // After a non-navigating completion (failure), the back guard releases cleanly for manual Back.
        gate.SetResult(CreateListingResult.Failure("listing-nav-1 failure"));
        await submitTask;
        Assert.That(backHandlerCalls, Is.Zero);

        await viewModel.GoBackCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.ShouldBlockNavigation(), Is.False);
            Assert.That(backHandlerCalls, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task CreateListingPage_ShouldBlockBackNavigation_BlocksHardwareBackWhileSubmitting()
    {
        var isAuthenticated = true;
        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(s => s.IsAuthenticated).Returns(() => isAuthenticated);
        session.SetupGet(s => s.SessionEpoch).Returns(1L);

        var viewModel = new CreateListingViewModel(
            _mockCreateListingService.Object,
            _mockMediaPickerService.Object,
            session.Object);
        FillValidFormData(viewModel);

        var gate = new TaskCompletionSource<CreateListingResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _mockCreateListingService
            .Setup(s => s.CreateListingAsync(It.IsAny<CreateListingRequest>(), It.IsAny<CancellationToken>()))
            .Returns(gate.Task);

        Assert.That(CreateListingPage.ShouldBlockBackNavigation(viewModel), Is.False);

        var submitTask = viewModel.SubmitListingCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(CreateListingPage.ShouldBlockBackNavigation(viewModel), Is.True);
            Assert.That(CreateListingPage.ShouldBlockBackNavigation(viewModel, isForcedSessionRedirect: true), Is.False);
        });

        isAuthenticated = false;
        Assert.That(CreateListingPage.ShouldBlockBackNavigation(viewModel), Is.False);

        isAuthenticated = true;
        gate.SetResult(CreateListingResult.Success("listing-page-1"));
        await submitTask;

        Assert.That(CreateListingPage.ShouldBlockBackNavigation(viewModel), Is.False);
    }

    [Test]
    public void ValidateForm_StandardPlusPanoramaExceeds12_PreservesPhotosErrorInEnglish()
    {
        FillValidFormData();
        _viewModel.Photos.Clear();
        AddTestPhotos(10);
        for (var i = 1; i <= 3; i++)
        {
            _viewModel.PanoramaPhotos.Add(new ListingPhotoItem
            {
                FilePath = $"C:/photos/pano_{i}.jpg",
                FileName = $"pano_{i}.jpg",
                FileSizeBytes = 1024 * 1024,
                Is360 = true
            });
        }

        var isValid = _viewModel.ValidateForm();

        Assert.Multiple(() =>
        {
            Assert.That(isValid, Is.False);
            Assert.That(_viewModel.PhotosError, Is.Not.Null.And.Contains("cannot exceed 12 photos"));
            Assert.That(_viewModel.PanoramaPhotosError, Is.Null);
        });
    }

    [Test]
    public void ValidateForm_MissingRequiredExtendedFields_FailsAndResolvesEarliestStep()
    {
        _viewModel.Title = "Spacious student room near ICTU gate";
        _viewModel.SelectRoomType("BoardingRoom");
        _viewModel.AreaText = "25";
        _viewModel.Address = "12 Z115 Street, Thai Nguyen";
        _viewModel.PriceText = "1500000";
        _viewModel.DepositText = "1000000";
        AddTestPhotos(3);

        var isValid = _viewModel.ValidateForm();
        var (step, error) = _viewModel.ResolveEarliestValidationError();

        Assert.Multiple(() =>
        {
            Assert.That(isValid, Is.False);
            Assert.That(_viewModel.Extended.AvailableRoomCountError, Is.Not.Null);
            Assert.That(_viewModel.Extended.MaxOccupantsError, Is.Not.Null);
            Assert.That(_viewModel.Extended.ProvinceError, Is.Not.Null);
            Assert.That(_viewModel.Extended.WashingMachineError, Is.Not.Null);
            Assert.That(_viewModel.Extended.AccessHoursError, Is.Not.Null);
            Assert.That(step, Is.EqualTo(1));
            Assert.That(error, Is.EqualTo(_viewModel.Extended.AvailableRoomCountError));
        });
    }

    private void FillValidFormData() => FillValidFormData(_viewModel);

    private void FillValidFormData(CreateListingViewModel target)
    {
        target.Title = "Phòng trọ sinh viên khép kín gần cổng ICTU";
        target.SelectRoomType("BoardingRoom");
        target.AreaText = "25";
        target.PriceText = "1500000";
        target.DepositText = "1000000";
        target.Description = "Phòng đầy đủ nóng lạnh, điều hòa, wifi tốc độ cao.";
        FillRequiredExtendedFields(target.Extended);
        target.Address = "Ngõ 12 Đường Z115, Xã Quyết Thắng, TP. Thái Nguyên";
        AddTestPhotos(3, target);
    }

    private static void FillRequiredExtendedFields(ListingExtendedFormState extended)
    {
        extended.GeocodeDebounceDelay = TimeSpan.FromMinutes(10);
        extended.AvailableRoomCountText = "2";
        extended.MaxOccupantsText = "3";
        extended.SelectedProvince = new AdministrativeProvinceModel("19", "Tỉnh Thái Nguyên");
        extended.SelectedWard = new AdministrativeWardModel("05437", "Xã Quyết Thắng", "19");
        extended.StreetAddress = "Ngõ 12 Đường Z115";
        extended.RegisterManualLocationSelected();
        extended.ContactName = "Nguyen Van A";
        extended.ContactPhone = "0912345678";
        extended.LandlordType = "Owner";
        extended.SelectWashingMachine("Shared");
        extended.SelectBathroom("Private");
        extended.SelectKitchen("Private");
        extended.SelectParking("Shared");
        extended.SelectAccessHours("Unrestricted");
        extended.SelectLivesWithLandlord("false");
        extended.SelectAllowsPets("false");
        extended.SelectAllowsCooking("true");
        extended.SelectVisitorPolicy("Allowed");
        extended.SelectTenantGender("Any");
        extended.SelectedMinimumLeaseOption = ListingExtendedFormState.MinimumLeaseOptions[3];
        extended.SelectedPaymentCycleOption = ListingExtendedFormState.PaymentCycleOptions[1];
        extended.SelectHasRentalContract("true");
    }

    private void AddTestPhotos(int count, CreateListingViewModel? target = null)
    {
        target ??= _viewModel;
        for (int i = 1; i <= count; i++)
        {
            target.Photos.Add(new ListingPhotoItem
            {
                FilePath = $"C:/photos/photo_{i}.jpg",
                FileName = $"photo_{i}.jpg",
                FileSizeBytes = 1024 * 1024 // 1 MB
            });
        }
    }
}
