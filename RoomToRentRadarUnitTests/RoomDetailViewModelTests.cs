using System.Globalization;
using RoomToRentRadar.Constants;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Interactions;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Services.Storage;
using RoomToRentRadar.ViewModels;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Favourites;
using RoomToRentRadar.Shared.Listings;
using RoomToRentRadar.Shared.Notifications;
using RoomToRentRadar.Shared.Pagination;
using RoomToRentRadar.Shared.Reports;
using RoomToRentRadar.Shared.SavedSearches;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public class RoomDetailViewModelTests
{
    private static readonly Guid ListingId = Guid.Parse("2f1c1d4c-9b3a-4c49-9f5e-6a0d8f7c1234");

    [Test]
    public async Task LoadAsync_WhenDetailFound_PopulatesListingAndShowsContent()
    {
        var createdAt = new DateTime(2025, 3, 14, 8, 30, 0, DateTimeKind.Utc);
        var detail = CreateDetail(createdAt);
        var apiClient = new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, detail));
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(apiClient, errorHandler, new FakeNavigationService());
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        var expectedPostedOn = createdAt.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var expectedUpdatedOn = createdAt.AddDays(2).ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var listing = viewModel.Listing;
        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Content));
            Assert.That(listing, Is.Not.Null);
            Assert.That(listing?.Id, Is.EqualTo(ListingId));
            Assert.That(listing?.Title, Is.EqualTo("Sunny room"));
            Assert.That(listing?.Description, Is.EqualTo("Bright and quiet room near the market."));
            Assert.That(listing?.Price, Is.EqualTo(1_500_000));
            Assert.That(listing?.Deposit, Is.EqualTo(3_000_000));
            Assert.That(listing?.AreaM2, Is.EqualTo(25));
            Assert.That(listing?.RoomType, Is.EqualTo(RoomType.Apartment));
            Assert.That(listing?.Bedrooms, Is.EqualTo(1));
            Assert.That(listing?.Address, Is.EqualTo("1 Main St"));
            Assert.That(listing?.Status, Is.EqualTo(ListingStatus.Published));
            Assert.That(listing?.CreatedAt, Is.EqualTo(createdAt));
            Assert.That(listing?.UpdatedAt, Is.EqualTo(createdAt.AddDays(2)));
            Assert.That(listing?.LandlordName, Is.EqualTo("Landlord An"));
            Assert.That(viewModel.PostedOnText, Is.EqualTo(expectedPostedOn));
            Assert.That(viewModel.UpdatedOnText, Is.EqualTo(expectedUpdatedOn));
            Assert.That(viewModel.StatusText, Is.EqualTo("Available"));
            Assert.That(viewModel.RoomTypeText, Is.EqualTo("Apartment"));
            Assert.That(viewModel.AmenityLabels, Is.EqualTo(new[] { "Wi-Fi", "Air conditioning" }));
            Assert.That(viewModel.Rules, Is.EqualTo(new[] { "No smoking", "Quiet hours after 22:00" }));
            Assert.That(viewModel.HouseRules, Is.Not.Null);
            Assert.That(viewModel.HouseRules?.QuietHours, Is.EqualTo("22:00 - 06:00"));
            Assert.That(viewModel.HouseRules?.GuestPolicy, Is.EqualTo("Guests leave before 22:00"));
            Assert.That(viewModel.HouseRules?.CookingRules, Is.EqualTo("Cook in the shared kitchen"));
            Assert.That(viewModel.HouseRules?.ParkingRules, Is.EqualTo("Park on the ground floor"));
            Assert.That(viewModel.HouseRules?.Version, Is.EqualTo(2));
            Assert.That(viewModel.HouseRulesVersionText, Does.StartWith("Phiên bản 2"));
            Assert.That(viewModel.HasAmenities, Is.True);
            Assert.That(viewModel.HasRules, Is.True);
            Assert.That(viewModel.HasHouseRules, Is.True);
            Assert.That(viewModel.LandlordPhone, Is.Empty);
            Assert.That(viewModel.IsPhoneVisible, Is.False);
            Assert.That(viewModel.IsSignInPromptVisible, Is.True);
            Assert.That(viewModel.IsContentVisible, Is.True);
            Assert.That(viewModel.IsLoadingVisible, Is.False);
            Assert.That(viewModel.IsUnavailableVisible, Is.False);
            Assert.That(viewModel.IsNotFoundVisible, Is.False);
            Assert.That(viewModel.IsErrorVisible, Is.False);
            Assert.That(apiClient.RequestedIds, Has.Count.EqualTo(1));
            Assert.That(apiClient.RequestedIds[0], Is.EqualTo(ListingId));
            Assert.That(apiClient.RequestedContactIds, Has.Count.EqualTo(1));
            Assert.That(apiClient.RequestedContactIds[0], Is.EqualTo(ListingId));
            Assert.That(apiClient.RequestedSimilarIds, Is.Empty);
            Assert.That(errorHandler.HandledExceptions, Is.Empty);
        });
    }

    [Test]
    public async Task LoadAsync_WhenListingHasNoHouseRules_HidesSection()
    {
        var detail = CreateDetail(DateTime.UtcNow) with { HouseRules = null };
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, detail)),
            new FakeErrorHandler(),
            new FakeNavigationService());
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Content));
            Assert.That(viewModel.HouseRules, Is.Null);
            Assert.That(viewModel.HasHouseRules, Is.False);
            Assert.That(viewModel.HouseRulesVersionText, Is.Empty);
        });
    }

    [Test]
    public async Task LoadAsync_WhenContactFound_ShowsLandlordPhoneAndHidesSignInPrompt()
    {
        var apiClient = new FakeApiClient(
            new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow)))
        {
            ContactResult = new ListingContactFetchResult(
                ListingContactFetchOutcome.Found,
                new ListingContactDto("Landlord An", "+84 900 000 000"))
        };
        var viewModel = CreateViewModel(apiClient, new FakeErrorHandler(), new FakeNavigationService());
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Content));
            Assert.That(viewModel.LandlordPhone, Is.EqualTo("+84 900 000 000"));
            Assert.That(viewModel.IsPhoneVisible, Is.True);
            Assert.That(viewModel.IsSignInPromptVisible, Is.False);
            Assert.That(apiClient.RequestedContactIds, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task LoadAsync_WhenContactThrows_KeepsContentAndShowsSignInPrompt()
    {
        var apiClient = new FakeApiClient(
            new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow)))
        {
            ContactException = new HttpRequestException("network down")
        };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(apiClient, errorHandler, new FakeNavigationService());
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Content));
            Assert.That(viewModel.Listing, Is.Not.Null);
            Assert.That(viewModel.LandlordPhone, Is.Empty);
            Assert.That(viewModel.IsSignInPromptVisible, Is.True);
            Assert.That(errorHandler.HandledExceptions, Is.Empty);
        });
    }

    [Test]
    public async Task RefreshContactCommand_AfterSignIn_LoadsPhone()
    {
        var apiClient = new FakeApiClient(
            new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow)));
        var viewModel = CreateViewModel(apiClient, new FakeErrorHandler(), new FakeNavigationService());
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.That(viewModel.IsSignInPromptVisible, Is.True);

        apiClient.ContactResult = new ListingContactFetchResult(
            ListingContactFetchOutcome.Found,
            new ListingContactDto("Landlord An", "+84 900 000 000"));

        await viewModel.RefreshContactCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.LandlordPhone, Is.EqualTo("+84 900 000 000"));
            Assert.That(viewModel.IsPhoneVisible, Is.True);
            Assert.That(viewModel.IsSignInPromptVisible, Is.False);
            Assert.That(apiClient.RequestedContactIds, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public async Task RefreshContactCommand_WhenNoListingLoaded_DoesNotCallApi()
    {
        var apiClient = new FakeApiClient(
            new ListingDetailFetchResult(ListingDetailFetchOutcome.NotFound, null));
        var viewModel = CreateViewModel(apiClient, new FakeErrorHandler(), new FakeNavigationService());

        await viewModel.RefreshContactCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(apiClient.RequestedContactIds, Is.Empty);
            Assert.That(viewModel.LandlordPhone, Is.Empty);
        });
    }

    [Test]
    public async Task LoadAsync_WhenSignedInAndContactHasNoPhone_ShowsUnavailableInsteadOfSignInPrompt()
    {
        var apiClient = new FakeApiClient(
            new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow)))
        {
            ContactResult = new ListingContactFetchResult(
                ListingContactFetchOutcome.Found,
                new ListingContactDto("Landlord An", string.Empty))
        };
        var viewModel = CreateViewModel(
            apiClient,
            new FakeErrorHandler(),
            new FakeNavigationService(),
            authService: CreateSignedInAuthService(AppUserRole.Student));
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Content));
            Assert.That(viewModel.IsSignedIn, Is.True);
            Assert.That(viewModel.LandlordPhone, Is.Empty);
            Assert.That(viewModel.IsPhoneVisible, Is.False);
            Assert.That(viewModel.IsSignInPromptVisible, Is.False);
            Assert.That(viewModel.IsPhoneUnavailableVisible, Is.True);
        });
    }

    [Test]
    public async Task SignIn_WhileContentLoaded_RefreshesContactAndShowsPhone()
    {
        var apiClient = new FakeApiClient(
            new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow)));
        var authService = CreateSignedOutAuthService();
        var viewModel = CreateViewModel(
            apiClient,
            new FakeErrorHandler(),
            new FakeNavigationService(),
            authService: authService);
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.That(viewModel.IsSignInPromptVisible, Is.True);

        apiClient.ContactResult = new ListingContactFetchResult(
            ListingContactFetchOutcome.Found,
            new ListingContactDto("Landlord An", "+84 900 000 000"));

        await authService.SignInAsync("student@test.local", "Password@123");

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsSignedIn, Is.True);
            Assert.That(viewModel.LandlordPhone, Is.EqualTo("+84 900 000 000"));
            Assert.That(viewModel.IsPhoneVisible, Is.True);
            Assert.That(viewModel.IsSignInPromptVisible, Is.False);
            Assert.That(viewModel.IsPhoneUnavailableVisible, Is.False);
            Assert.That(apiClient.RequestedContactIds, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public async Task SignOut_WhileContentLoaded_ClearsPhoneAndRestoresSignInPrompt()
    {
        var apiClient = new FakeApiClient(
            new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow)))
        {
            ContactResult = new ListingContactFetchResult(
                ListingContactFetchOutcome.Found,
                new ListingContactDto("Landlord An", "+84 900 000 000"))
        };
        var authService = CreateSignedInAuthService(AppUserRole.Student);
        var viewModel = CreateViewModel(
            apiClient,
            new FakeErrorHandler(),
            new FakeNavigationService(),
            authService: authService);
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.That(viewModel.IsPhoneVisible, Is.True);

        await authService.SignOutAsync();

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsSignedIn, Is.False);
            Assert.That(viewModel.LandlordPhone, Is.Empty);
            Assert.That(viewModel.IsPhoneVisible, Is.False);
            Assert.That(viewModel.IsSignInPromptVisible, Is.True);
            Assert.That(viewModel.IsPhoneUnavailableVisible, Is.False);
        });
    }

    [Test]
    public async Task LoadAsync_WhenListingUnavailable_ShowsUnavailableStateAndLoadsSimilarRooms()
    {
        var similar = new[]
        {
            CreateSummary(Guid.NewGuid(), "Nearby room"),
            CreateSummary(Guid.NewGuid(), "Corner room")
        };
        var apiClient = new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Unavailable, null))
        {
            SimilarResult = similar
        };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(apiClient, errorHandler, new FakeNavigationService());
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Unavailable));
            Assert.That(viewModel.Listing, Is.Null);
            Assert.That(viewModel.IsUnavailableVisible, Is.True);
            Assert.That(viewModel.IsContentVisible, Is.False);
            Assert.That(viewModel.IsNotFoundVisible, Is.False);
            Assert.That(viewModel.IsErrorVisible, Is.False);
            Assert.That(viewModel.SimilarRooms.Select(room => room.Id), Is.EqualTo(similar.Select(room => room.Id)));
            Assert.That(viewModel.HasSimilarRooms, Is.True);
            Assert.That(viewModel.IsSimilarLoading, Is.False);
            Assert.That(viewModel.SimilarStatusMessage, Is.Empty);
            Assert.That(viewModel.HasSimilarStatusMessage, Is.False);
            Assert.That(apiClient.RequestedSimilarIds, Has.Count.EqualTo(1));
            Assert.That(apiClient.RequestedSimilarIds[0], Is.EqualTo(ListingId));
            Assert.That(apiClient.RequestedSimilarLimits, Has.Count.EqualTo(1));
            Assert.That(apiClient.RequestedSimilarLimits[0], Is.EqualTo(4));
            Assert.That(apiClient.RequestedContactIds, Is.Empty);
            Assert.That(errorHandler.HandledExceptions, Is.Empty);
        });
    }

    [Test]
    public async Task LoadAsync_WhenUnavailableAndNoSimilarRooms_ShowsEmptyMessage()
    {
        var apiClient = new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Unavailable, null));
        var viewModel = CreateViewModel(apiClient, new FakeErrorHandler(), new FakeNavigationService());
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Unavailable));
            Assert.That(viewModel.SimilarRooms, Is.Empty);
            Assert.That(viewModel.HasSimilarRooms, Is.False);
            Assert.That(viewModel.SimilarStatusMessage, Is.EqualTo("No similar rooms are available right now."));
            Assert.That(viewModel.HasSimilarStatusMessage, Is.True);
            Assert.That(viewModel.IsSimilarLoading, Is.False);
        });
    }

    [Test]
    public async Task LoadAsync_WhenSimilarRoomsThrow_StaysUnavailableAndShowsFailureMessage()
    {
        var apiClient = new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Unavailable, null))
        {
            SimilarException = new HttpRequestException("network down")
        };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(apiClient, errorHandler, new FakeNavigationService());
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Unavailable));
            Assert.That(viewModel.IsErrorVisible, Is.False);
            Assert.That(viewModel.SimilarRooms, Is.Empty);
            Assert.That(viewModel.SimilarStatusMessage, Is.EqualTo("Could not load similar rooms."));
            Assert.That(viewModel.HasSimilarStatusMessage, Is.True);
            Assert.That(viewModel.IsSimilarLoading, Is.False);
            Assert.That(errorHandler.HandledExceptions, Is.Empty);
        });
    }

    [Test]
    public async Task OpenSimilarRoomCommand_WhenInvoked_NavigatesToThatRoom()
    {
        var navigationService = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Unavailable, null)),
            new FakeErrorHandler(),
            navigationService);
        var similar = CreateSummary(Guid.NewGuid(), "Nearby room");

        await viewModel.OpenSimilarRoomCommand.ExecuteAsync(similar);

        Assert.Multiple(() =>
        {
            Assert.That(navigationService.RequestedListingIds, Has.Count.EqualTo(1));
            Assert.That(navigationService.RequestedListingIds[0], Is.EqualTo(similar.Id));
        });
    }

    [Test]
    public async Task ShowLoginCommand_WhenInvoked_NavigatesToLogin()
    {
        var navigationService = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.NotFound, null)),
            new FakeErrorHandler(),
            navigationService);

        await viewModel.ShowLoginCommand.ExecuteAsync(null);

        Assert.That(navigationService.GoToLoginCount, Is.EqualTo(1));
    }

    [Test]
    public async Task LoadAsync_WhenListingNotFound_ShowsNotFoundState()
    {
        var apiClient = new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.NotFound, null));
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(apiClient, errorHandler, new FakeNavigationService());
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.NotFound));
            Assert.That(viewModel.Listing, Is.Null);
            Assert.That(viewModel.IsNotFoundVisible, Is.True);
            Assert.That(viewModel.IsContentVisible, Is.False);
            Assert.That(viewModel.IsUnavailableVisible, Is.False);
            Assert.That(viewModel.IsErrorVisible, Is.False);
            Assert.That(apiClient.RequestedIds, Has.Count.EqualTo(1));
            Assert.That(apiClient.RequestedSimilarIds, Is.Empty);
            Assert.That(apiClient.RequestedContactIds, Is.Empty);
            Assert.That(errorHandler.HandledExceptions, Is.Empty);
        });
    }

    [Test]
    public async Task LoadAsync_WhenApiThrows_ShowsErrorStateAndReportsException()
    {
        var exception = new HttpRequestException("network down");
        var apiClient = new FakeApiClient(exception);
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(apiClient, errorHandler, new FakeNavigationService());
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Error));
            Assert.That(viewModel.Listing, Is.Null);
            Assert.That(viewModel.IsErrorVisible, Is.True);
            Assert.That(viewModel.IsContentVisible, Is.False);
            Assert.That(viewModel.IsUnavailableVisible, Is.False);
            Assert.That(viewModel.IsNotFoundVisible, Is.False);
            Assert.That(apiClient.RequestedIds, Has.Count.EqualTo(1));
            Assert.That(apiClient.RequestedContactIds, Is.Empty);
            Assert.That(apiClient.RequestedSimilarIds, Is.Empty);
            Assert.That(errorHandler.HandledExceptions, Has.Count.EqualTo(1));
            Assert.That(errorHandler.HandledExceptions[0], Is.SameAs(exception));
        });
    }

    [Test]
    public async Task LoadAsync_WhenFoundDetailIsNull_ShowsErrorStateAndReportsException()
    {
        var apiClient = new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, null));
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(apiClient, errorHandler, new FakeNavigationService());
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Error));
            Assert.That(viewModel.Listing, Is.Null);
            Assert.That(viewModel.IsErrorVisible, Is.True);
            Assert.That(viewModel.IsContentVisible, Is.False);
            Assert.That(apiClient.RequestedIds, Has.Count.EqualTo(1));
            Assert.That(errorHandler.HandledExceptions, Has.Count.EqualTo(1));
            Assert.That(errorHandler.HandledExceptions[0], Is.TypeOf<InvalidOperationException>());
        });
    }

    [Test]
    public async Task LoadAsync_WhenFirstAttemptFails_RetryLoadsContent()
    {
        var exception = new HttpRequestException("network down");
        var apiClient = new FakeApiClient(exception);
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(apiClient, errorHandler, new FakeNavigationService());
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Error));
            Assert.That(apiClient.RequestedIds, Has.Count.EqualTo(1));
            Assert.That(errorHandler.HandledExceptions, Has.Count.EqualTo(1));
            Assert.That(errorHandler.HandledExceptions[0], Is.SameAs(exception));
        });

        apiClient.Exception = null;
        apiClient.Result = new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Content));
            Assert.That(viewModel.Listing, Is.Not.Null);
            Assert.That(viewModel.Listing?.Id, Is.EqualTo(ListingId));
            Assert.That(viewModel.IsContentVisible, Is.True);
            Assert.That(viewModel.IsErrorVisible, Is.False);
            Assert.That(viewModel.IsLoadingVisible, Is.False);
            Assert.That(apiClient.RequestedIds, Has.Count.EqualTo(2));
            Assert.That(apiClient.RequestedIds[1], Is.EqualTo(ListingId));
            Assert.That(apiClient.RequestedContactIds, Has.Count.EqualTo(1));
            Assert.That(errorHandler.HandledExceptions, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task LoadAsync_BeforeQueryAttributes_DoesNotCallApi_ThenApplyLoadsDetails()
    {
        var apiClient = new FakeApiClient(
            new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow)));
        var viewModel = CreateViewModel(apiClient, new FakeErrorHandler(), new FakeNavigationService());

        // OnAppearing can fire before Shell applies the query attributes.
        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(apiClient.RequestedIds, Is.Empty);
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Initial));
            Assert.That(viewModel.IsLoadingVisible, Is.True);
            Assert.That(viewModel.Listing, Is.Null);
        });

        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(apiClient.RequestedIds, Has.Count.EqualTo(1));
            Assert.That(apiClient.RequestedIds[0], Is.EqualTo(ListingId));
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Content));
            Assert.That(viewModel.Listing, Is.Not.Null);
            Assert.That(viewModel.Listing?.Id, Is.EqualTo(ListingId));
        });
    }

    [TestCase(null, TestName = "ApplyQueryAttributes_WhenIdMissing_ShowsNotFoundStateAndDoesNotCallApi")]
    [TestCase("", TestName = "ApplyQueryAttributes_WhenIdIsEmpty_ShowsNotFoundStateAndDoesNotCallApi")]
    [TestCase("not-a-guid", TestName = "ApplyQueryAttributes_WhenIdIsInvalid_ShowsNotFoundStateAndDoesNotCallApi")]
    public async Task ApplyQueryAttributes_WhenIdMissingOrInvalid_ShowsNotFoundStateAndDoesNotCallApi(string? idValue)
    {
        var apiClient = new FakeApiClient(
            new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow)));
        var viewModel = CreateViewModel(apiClient, new FakeErrorHandler(), new FakeNavigationService());
        var query = new Dictionary<string, object>();
        if (idValue is not null)
            query[RoomDetailViewModel.ListingIdQueryKey] = idValue;

        viewModel.ApplyQueryAttributes(query);

        Assert.That(
            viewModel.LoadCommand.ExecutionTask,
            Is.Null,
            "An id that cannot be parsed must not start the load automatically.");

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.NotFound));
            Assert.That(viewModel.IsNotFoundVisible, Is.True);
            Assert.That(viewModel.Listing, Is.Null);
            Assert.That(apiClient.RequestedIds, Is.Empty);
        });
    }

    [Test]
    public async Task ApplyQueryAttributes_WhenIdProvided_StoresIdSoLoadUsesIt()
    {
        var listingId = Guid.NewGuid();
        var apiClient = new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.NotFound, null));
        var viewModel = CreateViewModel(apiClient, new FakeErrorHandler(), new FakeNavigationService());

        ApplyListingId(viewModel, listingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(apiClient.RequestedIds, Has.Count.EqualTo(1));
            Assert.That(apiClient.RequestedIds[0], Is.EqualTo(listingId));
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.NotFound));
        });
    }

    [Test]
    public async Task GoBackAsync_WhenInvoked_CallsNavigationService()
    {
        var navigationService = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.NotFound, null)),
            new FakeErrorHandler(),
            navigationService);

        await viewModel.GoBackCommand.ExecuteAsync(null);

        Assert.That(navigationService.GoBackCount, Is.EqualTo(1));
    }

    [Test]
    public async Task LoadAsync_WhenListingIsFavourite_ShowsFilledHeart()
    {
        var favouritesService = new FakeFavouritesService();
        favouritesService.CachedItems.Add(CreateFavourite(ListingId));
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            new FakeNavigationService(),
            favouritesService);
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsFavourite, Is.True);
            Assert.That(viewModel.FavouriteGlyph, Is.EqualTo("♥"));
        });
    }

    [Test]
    public async Task LoadAsync_WhenFavouritesRefreshFails_StillShowsContent()
    {
        var favouritesService = new FakeFavouritesService
        {
            RefreshException = new HttpRequestException("network down")
        };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            errorHandler,
            new FakeNavigationService(),
            favouritesService);
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Content));
            Assert.That(viewModel.IsFavourite, Is.False);
            Assert.That(errorHandler.HandledExceptions, Is.Empty);
        });
    }

    [Test]
    public async Task RefreshFavouriteCommand_WhenAccountGainedFavourite_FillsHeart()
    {
        var favouritesService = new FakeFavouritesService();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            new FakeNavigationService(),
            favouritesService);
        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        Assert.That(viewModel.IsFavourite, Is.False);

        // Another device saved this room under the same account.
        favouritesService.CachedItems.Add(CreateFavourite(ListingId));

        await viewModel.RefreshFavouriteCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsFavourite, Is.True);
            Assert.That(viewModel.FavouriteGlyph, Is.EqualTo("♥"));
        });
    }

    [Test]
    public async Task RefreshFavouriteCommand_WhenContentIsNotLoaded_SkipsRefresh()
    {
        var favouritesService = new FakeFavouritesService();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.NotFound, null)),
            new FakeErrorHandler(),
            new FakeNavigationService(),
            favouritesService);
        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);
        favouritesService.CachedItems.Add(CreateFavourite(ListingId));

        await viewModel.RefreshFavouriteCommand.ExecuteAsync(null);

        Assert.That(viewModel.IsFavourite, Is.False);
    }

    [Test]
    public async Task ToggleFavouriteCommand_WhenNotFavourite_AddsAndFillsHeart()
    {
        var favouritesService = new FakeFavouritesService();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            new FakeNavigationService(),
            favouritesService);
        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        await viewModel.ToggleFavouriteCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(favouritesService.AddedIds, Is.EqualTo(new[] { ListingId }));
            Assert.That(viewModel.IsFavourite, Is.True);
            Assert.That(viewModel.FavouriteGlyph, Is.EqualTo("♥"));
        });
    }

    [Test]
    public async Task ToggleFavouriteCommand_WhenFavourite_RemovesAndOffersUndo()
    {
        var favouritesService = new FakeFavouritesService();
        favouritesService.CachedItems.Add(CreateFavourite(ListingId));
        var undoService = new FakeUndoService();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            new FakeNavigationService(),
            favouritesService,
            undoService);
        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        await viewModel.ToggleFavouriteCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(favouritesService.RemovedIds, Is.EqualTo(new[] { ListingId }));
            Assert.That(undoService.Offered, Has.Count.EqualTo(1));
            Assert.That(undoService.Offered[0].ListingId, Is.EqualTo(ListingId));
            Assert.That(viewModel.IsFavourite, Is.False);
            Assert.That(viewModel.FavouriteGlyph, Is.EqualTo("♡"));
        });
    }

    [Test]
    public async Task ToggleFavouriteCommand_WhenUndoIsTaken_RestoresFilledHeart()
    {
        var favouritesService = new FakeFavouritesService();
        favouritesService.CachedItems.Add(CreateFavourite(ListingId));
        var undoService = new FakeUndoService
        {
            OnOffer = item => favouritesService.RestoreAsync(item)
        };
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            new FakeNavigationService(),
            favouritesService,
            undoService);
        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        await viewModel.ToggleFavouriteCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(favouritesService.IsFavourite(ListingId), Is.True);
            Assert.That(viewModel.IsFavourite, Is.True);
        });
    }

    [Test]
    public async Task ToggleFavouriteCommand_WhenServiceThrows_ReportsErrorAndKeepsHeartEmpty()
    {
        var favouritesService = new FakeFavouritesService
        {
            AddException = new HttpRequestException("network down")
        };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            errorHandler,
            new FakeNavigationService(),
            favouritesService);
        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        await viewModel.ToggleFavouriteCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsFavourite, Is.False);
            Assert.That(viewModel.FavouriteGlyph, Is.EqualTo("♡"));
            Assert.That(errorHandler.HandledExceptions, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task OpenReportCommand_OpensSheetAndSubmitsForLoadedListing()
    {
        var reportsClient = new FakeListingReportsClient();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            new FakeNavigationService(),
            reportViewModel: new RoomReportViewModel(
                reportsClient,
                new FakeNavigationService(),
                new FakeErrorHandler(),
                new FakeAlertPrompt()));
        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.That(viewModel.IsTabBarVisible, Is.True);

        viewModel.OpenReportCommand.Execute(null);

        Assert.That(viewModel.IsTabBarVisible, Is.False);
        Assert.That(viewModel.Report.IsOpen, Is.True);

        viewModel.Report.SelectReasonCommand.Execute(viewModel.Report.Reasons[0]);
        await viewModel.Report.SubmitCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Report.IsOpen, Is.False);
            Assert.That(viewModel.IsTabBarVisible, Is.True);
            Assert.That(viewModel.Report.ListingTitle, Is.EqualTo("Sunny room"));
            Assert.That(reportsClient.RequestedIds, Has.Count.EqualTo(1));
            Assert.That(reportsClient.RequestedIds[0], Is.EqualTo(ListingId));
        });
    }

    [Test]
    public async Task LoadAsync_WhenPhotosFound_PopulatesTheGalleryAndTheLightbox()
    {
        var photos = CreatePhotos(10);
        var photosApiClient = new FakePhotosApiClient
        {
            Result = new ListingPhotosFetchResult(ListingPhotosFetchOutcome.Found, photos)
        };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            errorHandler,
            new FakeNavigationService(),
            photosApiClient: photosApiClient);
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Content));
            Assert.That(viewModel.IsGalleryLoading, Is.False);
            Assert.That(viewModel.HasGalleryError, Is.False);
            Assert.That(viewModel.IsGalleryEmpty, Is.False);
            Assert.That(viewModel.HasPhotos, Is.True);
            Assert.That(viewModel.Photos, Has.Count.EqualTo(10));
            Assert.That(viewModel.CoverPhoto?.Id, Is.EqualTo(photos[0].Id));
            Assert.That(viewModel.PreviewThumbs, Has.Count.EqualTo(4));
            Assert.That(
                viewModel.PreviewThumbs.Select(photo => photo.Id),
                Is.EqualTo(photos.Skip(1).Take(4).Select(photo => photo.Id)));
            Assert.That(viewModel.HasPreviewThumbs, Is.True);
            Assert.That(viewModel.GalleryCountText, Is.EqualTo("10 ảnh"));
            Assert.That(viewModel.ViewAllText, Is.EqualTo("Xem tất cả 10 ảnh"));
            Assert.That(viewModel.Lightbox.Photos, Has.Count.EqualTo(10));
            Assert.That(viewModel.Lightbox.CurrentIndex, Is.Zero);
            Assert.That(viewModel.Lightbox.CounterText, Is.EqualTo("1 / 10"));
            Assert.That(photosApiClient.RequestedIds, Has.Count.EqualTo(1));
            Assert.That(photosApiClient.RequestedIds[0], Is.EqualTo(ListingId));
            Assert.That(errorHandler.HandledExceptions, Is.Empty);
        });
    }

    [Test]
    public async Task LoadAsync_WhenSinglePhotoFound_ShowsOnePhotoCountAndNoPreviewThumbs()
    {
        var photos = CreatePhotos(1);
        var photosApiClient = new FakePhotosApiClient
        {
            Result = new ListingPhotosFetchResult(ListingPhotosFetchOutcome.Found, photos)
        };
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            new FakeNavigationService(),
            photosApiClient: photosApiClient);
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Photos, Has.Count.EqualTo(1));
            Assert.That(viewModel.CoverPhoto?.Id, Is.EqualTo(photos[0].Id));
            Assert.That(viewModel.PreviewThumbs, Is.Empty);
            Assert.That(viewModel.HasPreviewThumbs, Is.False);
            Assert.That(viewModel.GalleryCountText, Is.EqualTo("1 ảnh"));
            Assert.That(viewModel.ViewAllText, Is.EqualTo("Xem tất cả 1 ảnh"));
            Assert.That(viewModel.IsGalleryEmpty, Is.False);
            Assert.That(viewModel.Lightbox.HasPhotos, Is.True);
            Assert.That(viewModel.Lightbox.Photos, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task LoadAsync_WhenNoPhotosFound_ShowsTheEmptyGallery()
    {
        var photosApiClient = new FakePhotosApiClient
        {
            Result = new ListingPhotosFetchResult(ListingPhotosFetchOutcome.Found, [])
        };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            errorHandler,
            new FakeNavigationService(),
            photosApiClient: photosApiClient);
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Content));
            Assert.That(viewModel.IsGalleryEmpty, Is.True);
            Assert.That(viewModel.HasPhotos, Is.False);
            Assert.That(viewModel.HasGalleryError, Is.False);
            Assert.That(viewModel.IsGalleryLoading, Is.False);
            Assert.That(viewModel.CoverPhoto, Is.Null);
            Assert.That(viewModel.PreviewThumbs, Is.Empty);
            Assert.That(viewModel.GalleryCountText, Is.EqualTo("0 ảnh"));
            Assert.That(viewModel.ViewAllText, Is.EqualTo("Xem tất cả ảnh"));
            Assert.That(viewModel.Lightbox.HasPhotos, Is.False);
            Assert.That(photosApiClient.RequestedIds, Has.Count.EqualTo(1));
            Assert.That(errorHandler.HandledExceptions, Is.Empty);
        });
    }

    [TestCase(ListingPhotosFetchOutcome.NotFound)]
    [TestCase(ListingPhotosFetchOutcome.Unavailable)]
    public async Task LoadAsync_WhenThePhotosAreMissing_ShowsTheEmptyGallery(ListingPhotosFetchOutcome outcome)
    {
        var photosApiClient = new FakePhotosApiClient
        {
            Result = new ListingPhotosFetchResult(outcome, [])
        };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            errorHandler,
            new FakeNavigationService(),
            photosApiClient: photosApiClient);
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Content));
            Assert.That(viewModel.IsGalleryEmpty, Is.True);
            Assert.That(viewModel.HasGalleryError, Is.False);
            Assert.That(viewModel.Photos, Is.Empty);
            Assert.That(viewModel.CoverPhoto, Is.Null);
            Assert.That(viewModel.GalleryCountText, Is.EqualTo("0 ảnh"));
            Assert.That(viewModel.ViewAllText, Is.EqualTo("Xem tất cả ảnh"));
            Assert.That(errorHandler.HandledExceptions, Is.Empty);
        });
    }

    [Test]
    public async Task LoadAsync_WhenThePhotosApiThrows_KeepsTheContentAndShowsTheGalleryError()
    {
        var photosApiClient = new FakePhotosApiClient
        {
            Exception = new HttpRequestException("gallery down")
        };
        var errorHandler = new FakeErrorHandler();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            errorHandler,
            new FakeNavigationService(),
            photosApiClient: photosApiClient);
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Content));
            Assert.That(viewModel.IsContentVisible, Is.True);
            Assert.That(viewModel.Listing, Is.Not.Null);
            Assert.That(viewModel.HasGalleryError, Is.True);
            Assert.That(viewModel.IsGalleryEmpty, Is.False);
            Assert.That(viewModel.IsGalleryLoading, Is.False);
            Assert.That(viewModel.Photos, Is.Empty);
            Assert.That(viewModel.CoverPhoto, Is.Null);
            Assert.That(viewModel.HasPhotos, Is.False);
            Assert.That(viewModel.PreviewThumbs, Is.Empty);
            Assert.That(viewModel.Lightbox.HasPhotos, Is.False);
            Assert.That(photosApiClient.RequestedIds, Has.Count.EqualTo(1));
            Assert.That(errorHandler.HandledExceptions, Is.Empty);
        });
    }

    [Test]
    public async Task LoadAsync_WhenThePhotoUrlsAreRelative_BuildsAbsoluteMediaUrls()
    {
        // ApiConstants.BaseAddress is http://localhost:5080/ on the net10.0 test target.
        var relativeUrl = "/media/room-cover.jpg";
        var photos = new[]
        {
            new ListingPhotoDto(
                PhotoId(0),
                ListingId,
                relativeUrl,
                null,
                1600,
                900,
                ListingPhotoKind.Photo,
                "Phòng khách",
                0,
                true)
        };
        var photosApiClient = new FakePhotosApiClient
        {
            Result = new ListingPhotosFetchResult(ListingPhotosFetchOutcome.Found, photos)
        };
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            new FakeNavigationService(),
            photosApiClient: photosApiClient);
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        var expectedUrl = $"{ApiConstants.BaseAddress}media/room-cover.jpg";
        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Photos[0].FullUrl, Is.EqualTo(expectedUrl));
            Assert.That(viewModel.Photos[0].ThumbUrl, Is.EqualTo(expectedUrl));
            Assert.That(new Uri(viewModel.Photos[0].FullUrl).IsAbsoluteUri, Is.True);
        });
    }

    [Test]
    public async Task OpenGalleryCommand_WithAPhoto_OpensTheLightboxAtThatIndex()
    {
        var photos = CreatePhotos(10);
        var viewModel = await LoadViewModelWithGalleryAsync(photos);

        viewModel.OpenGalleryCommand.Execute(viewModel.Photos[3]);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Lightbox.IsOpen, Is.True);
            Assert.That(viewModel.Lightbox.CurrentIndex, Is.EqualTo(3));
            Assert.That(viewModel.Lightbox.CurrentPhoto?.Id, Is.EqualTo(photos[3].Id));
            Assert.That(viewModel.Lightbox.CounterText, Is.EqualTo("4 / 10"));
        });
    }

    [Test]
    public async Task OpenGalleryCommand_WithNull_OpensTheFirstPhoto()
    {
        var photos = CreatePhotos(4);
        var viewModel = await LoadViewModelWithGalleryAsync(photos);

        // The gallery binds the tapped item; a tap without a payload must open the first photo.
        viewModel.OpenGalleryCommand.Execute(null!);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Lightbox.IsOpen, Is.True);
            Assert.That(viewModel.Lightbox.CurrentIndex, Is.Zero);
            Assert.That(viewModel.Lightbox.CurrentPhoto?.Id, Is.EqualTo(photos[0].Id));
        });
    }

    [Test]
    public async Task OpenGalleryCommand_WhenTheListingHasNoPhotos_KeepsTheLightboxClosed()
    {
        var viewModel = await LoadViewModelWithGalleryAsync([]);

        viewModel.OpenGalleryCommand.Execute(null!);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.Lightbox.IsOpen, Is.False);
            Assert.That(viewModel.Lightbox.CurrentIndex, Is.Zero);
            Assert.That(viewModel.Lightbox.HasPhotos, Is.False);
        });
    }

    [Test]
    public async Task RetryGalleryCommand_AfterAFailedLoad_PopulatesTheGallery()
    {
        var photos = CreatePhotos(3);
        var photosApiClient = new FakePhotosApiClient
        {
            Exception = new HttpRequestException("gallery down")
        };
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            new FakeNavigationService(),
            photosApiClient: photosApiClient);
        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.HasGalleryError, Is.True);
            Assert.That(viewModel.Photos, Is.Empty);
        });

        photosApiClient.Exception = null;
        photosApiClient.Result = new ListingPhotosFetchResult(ListingPhotosFetchOutcome.Found, photos);

        await viewModel.RetryGalleryCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.HasGalleryError, Is.False);
            Assert.That(viewModel.IsGalleryLoading, Is.False);
            Assert.That(viewModel.Photos, Has.Count.EqualTo(3));
            Assert.That(viewModel.CoverPhoto?.Id, Is.EqualTo(photos[0].Id));
            Assert.That(viewModel.GalleryCountText, Is.EqualTo("3 ảnh"));
            Assert.That(viewModel.ViewAllText, Is.EqualTo("Xem tất cả 3 ảnh"));
            Assert.That(viewModel.Lightbox.Photos, Has.Count.EqualTo(3));
            Assert.That(viewModel.IsGalleryEmpty, Is.False);
            Assert.That(photosApiClient.RequestedIds, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public void IsReportVisible_WhenSignedInAsStudent_ReturnsTrue()
    {
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            new FakeNavigationService(),
            authService: CreateSignedInAuthService(AppUserRole.Student));

        Assert.That(viewModel.IsReportVisible, Is.True);
    }

    [Test]
    public void IsReportVisible_WhenSignedInAsLandlord_ReturnsFalse()
    {
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            new FakeNavigationService(),
            authService: CreateSignedInAuthService(AppUserRole.Landlord));

        Assert.That(viewModel.IsReportVisible, Is.False);
    }

    [Test]
    public void IsReportVisible_WhenSignedOut_ReturnsFalse()
    {
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            new FakeNavigationService());

        Assert.That(viewModel.IsReportVisible, Is.False);
    }

    [Test]
    public async Task RefreshFavourite_AfterSigningInAsStudent_RaisesReportVisibilityChanged()
    {
        var authService = CreateSignedOutAuthService();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            new FakeNavigationService(),
            authService: authService);
        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        var notifiedProperties = new List<string?>();
        viewModel.PropertyChanged += (_, args) => notifiedProperties.Add(args.PropertyName);

        await authService.SignInAsync("student@test.local", "Password@123");
        await viewModel.RefreshFavouriteCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.IsReportVisible, Is.True);
            Assert.That(notifiedProperties, Does.Contain(nameof(RoomDetailViewModel.IsReportVisible)));
        });
    }

    private static async Task<RoomDetailViewModel> LoadViewModelWithGalleryAsync(ListingPhotoDto[] photos)
    {
        var photosApiClient = new FakePhotosApiClient
        {
            Result = new ListingPhotosFetchResult(ListingPhotosFetchOutcome.Found, photos)
        };
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(ListingDetailFetchOutcome.Found, CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            new FakeNavigationService(),
            photosApiClient: photosApiClient);
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        return viewModel;
    }

    private static ListingPhotoDto[] CreatePhotos(int count)
        => Enumerable.Range(0, count)
            .Select(index => new ListingPhotoDto(
                PhotoId(index),
                ListingId,
                $"/media/room-{index}.jpg",
                null,
                1600,
                900,
                index == 1 ? ListingPhotoKind.Panorama : ListingPhotoKind.Photo,
                index == 0 ? "Ảnh bìa" : null,
                index,
                index == 0))
            .ToArray();

    private static Guid PhotoId(int index) => new(index, 0, 0, new byte[8]);

    [Test]
    public async Task LoadAsync_WhenDepositIsPositive_ShowsReserveAction()
    {
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(
                ListingDetailFetchOutcome.Found,
                CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            new FakeNavigationService());
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Content));
            Assert.That(viewModel.IsReserveVisible, Is.True);
        });
    }

    [Test]
    public async Task LoadAsync_WhenDepositIsZero_HidesReserveAction()
    {
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(
                ListingDetailFetchOutcome.Found,
                CreateDetail(DateTime.UtcNow) with { Deposit = 0 })),
            new FakeErrorHandler(),
            new FakeNavigationService());
        ApplyListingId(viewModel, ListingId);

        await AwaitAutoStartedLoadAsync(viewModel);

        Assert.Multiple(() =>
        {
            Assert.That(viewModel.State, Is.EqualTo(RoomDetailState.Content));
            Assert.That(viewModel.IsReserveVisible, Is.False);
        });
    }

    [Test]
    public async Task ReserveCommand_WhenSignedOut_NavigatesToLogin()
    {
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(
                ListingDetailFetchOutcome.Found,
                CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            navigation);
        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        await viewModel.ReserveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(navigation.GoToLoginCount, Is.EqualTo(1));
            Assert.That(navigation.RequestedCheckoutListingIds, Is.Empty);
        });
    }

    [Test]
    public async Task ReserveCommand_WhenSignedIn_NavigatesToCheckout()
    {
        var navigation = new FakeNavigationService();
        var viewModel = CreateViewModel(
            new FakeApiClient(new ListingDetailFetchResult(
                ListingDetailFetchOutcome.Found,
                CreateDetail(DateTime.UtcNow))),
            new FakeErrorHandler(),
            navigation,
            authService: CreateSignedInAuthService(AppUserRole.Student));
        ApplyListingId(viewModel, ListingId);
        await AwaitAutoStartedLoadAsync(viewModel);

        await viewModel.ReserveCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(navigation.RequestedCheckoutListingIds, Is.EqualTo(new[] { ListingId }));
            Assert.That(navigation.GoToLoginCount, Is.Zero);
        });
    }

    private static RoomDetailViewModel CreateViewModel(
        IApiClient apiClient,
        IErrorHandler errorHandler,
        INavigationService navigationService,
        FakeFavouritesService? favouritesService = null,
        FakeUndoService? undoService = null,
        RoomReportViewModel? reportViewModel = null,
        FakePhotosApiClient? photosApiClient = null,
        AuthService? authService = null)
        => new(
            apiClient,
            photosApiClient ?? new FakePhotosApiClient(),
            errorHandler,
            navigationService,
            favouritesService ?? new FakeFavouritesService(),
            undoService ?? new FakeUndoService(),
            authService ?? CreateSignedOutAuthService(),
            reportViewModel ?? new RoomReportViewModel(
                new FakeListingReportsClient(),
                navigationService,
                errorHandler,
                new FakeAlertPrompt()));

    private static AuthService CreateSignedOutAuthService()
        => new(new FakeAuthApiClient(), new FakeAuthTokenStore());

    private static AuthService CreateSignedInAuthService(AppUserRole role)
    {
        var service = new AuthService(
            new FakeAuthApiClient(),
            new FakeAuthTokenStore { AccessToken = "token", Role = role });
        service.EnsureSignedInAsync().GetAwaiter().GetResult();
        return service;
    }

    private static FavouriteRoomDto CreateFavourite(Guid listingId)
        => new(
            listingId,
            "Sunny room",
            1_500_000,
            25,
            1,
            "1 Main St",
            ListingStatus.Published,
            null,
            new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));

    private static ListingDetailDto CreateDetail(DateTime createdAt)
        => new(
            ListingId,
            "Sunny room",
            "Bright and quiet room near the market.",
            1_500_000,
            3_000_000,
            25,
            RoomType.Apartment,
            1,
            "1 Main St",
            16.0,
            108.0,
            ListingStatus.Published,
            createdAt,
            createdAt.AddDays(2),
            new[] { AmenityCode.Wifi, AmenityCode.AirConditioner },
            new[] { "No smoking", "Quiet hours after 22:00" },
            new HouseRulesDto(
                "22:00 - 06:00",
                "Guests leave before 22:00",
                "Cook in the shared kitchen",
                "Park on the ground floor",
                2,
                createdAt.AddDays(1)),
            "Landlord An");

    private static ListingSummaryDto CreateSummary(Guid id, string title)
        => new(
            id,
            title,
            1_600_000,
            26,
            1,
            "2 Side St",
            16.1,
            108.1,
            DateTime.UtcNow,
            null);

    private static void ApplyListingId(RoomDetailViewModel viewModel, Guid listingId)
        => viewModel.ApplyQueryAttributes(new Dictionary<string, object>
        {
            [RoomDetailViewModel.ListingIdQueryKey] = listingId.ToString("D")
        });

    // A valid id starts the load inside ApplyQueryAttributes, so the test awaits the auto-started
    // execution instead of invoking the command a second time (which would issue a second call).
    private static Task AwaitAutoStartedLoadAsync(RoomDetailViewModel viewModel)
    {
        var executionTask = viewModel.LoadCommand.ExecutionTask;

        Assert.That(executionTask, Is.Not.Null, "Applying a valid listing id should start the load automatically.");

        return executionTask!;
    }

    private sealed class FakeAuthTokenStore : ITokenStore
    {
        public string? AccessToken { get; set; }

        public AppUserRole? Role { get; set; }

        public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(AccessToken);

        public Task<AppUserRole?> GetRoleAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Role);

        public Task SaveAsync(
            string accessToken,
            DateTime expiresAt,
            AppUserRole role,
            CancellationToken cancellationToken = default)
        {
            AccessToken = accessToken;
            Role = role;
            return Task.CompletedTask;
        }

        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            AccessToken = null;
            Role = null;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAuthApiClient : IAuthApiClient
    {
        public LoginResponse? LoginResult { get; set; } = new(
            "token",
            DateTime.UtcNow.AddDays(1),
            "Student Tester",
            AppUserRoleWire.Student);

        public Task<LoginResponse?> LoginAsync(
            LoginRequest request,
            CancellationToken cancellationToken = default)
            => Task.FromResult(LoginResult);

        public Task<RegisterChallengeResponse> BeginRegistrationAsync(
            RegisterRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<LoginResponse> VerifyRegistrationAsync(
            VerifyRegistrationRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<LoginResponse?> DemoLoginAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<LoginResponse?>(null);

        public Task LogoutAsync(CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FakeApiClient : IApiClient
    {
        public FakeApiClient(ListingDetailFetchResult result)
        {
            Result = result;
        }

        public FakeApiClient(Exception exception)
        {
            Exception = exception;
        }

        public List<Guid> RequestedIds { get; } = new();

        public List<Guid> RequestedContactIds { get; } = new();

        public List<Guid> RequestedSimilarIds { get; } = new();

        public List<int> RequestedSimilarLimits { get; } = new();

        public ListingDetailFetchResult? Result { get; set; }

        public Exception? Exception { get; set; }

        public ListingContactFetchResult ContactResult { get; set; } =
            new(ListingContactFetchOutcome.Unauthorized, null);

        public Exception? ContactException { get; set; }

        public IReadOnlyList<ListingSummaryDto> SimilarResult { get; set; } = Array.Empty<ListingSummaryDto>();

        public Exception? SimilarException { get; set; }

        public Task<ListingSearchResultDto> GetListingsAsync(
            int limit,
            string? cursor = null,
            ActiveListingFiltersDto? filters = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The room detail screen does not load listing summaries.");

        public Task<ListingDetailFetchResult> GetListingDetailAsync(Guid id, CancellationToken cancellationToken = default)
        {
            RequestedIds.Add(id);

            return Exception is { } exception
                ? Task.FromException<ListingDetailFetchResult>(exception)
                : Task.FromResult(Result!);
        }

        public Task<IReadOnlyList<ListingSummaryDto>> GetSimilarListingsAsync(
            Guid id,
            int limit = 4,
            CancellationToken cancellationToken = default)
        {
            RequestedSimilarIds.Add(id);
            RequestedSimilarLimits.Add(limit);

            return SimilarException is { } exception
                ? Task.FromException<IReadOnlyList<ListingSummaryDto>>(exception)
                : Task.FromResult(SimilarResult);
        }

        public Task<ListingContactFetchResult> GetListingContactAsync(
            Guid id,
            CancellationToken cancellationToken = default)
        {
            RequestedContactIds.Add(id);

            return ContactException is { } exception
                ? Task.FromException<ListingContactFetchResult>(exception)
                : Task.FromResult(ContactResult);
        }

        public Task<LoginResponse?> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The room detail screen does not sign in.");

        public Task<RegisterChallengeResponse> BeginRegistrationAsync(
            RegisterRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The room detail screen does not register accounts.");

        public Task<LoginResponse> VerifyRegistrationAsync(
            VerifyRegistrationRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The room detail screen does not register accounts.");

        public Task<LoginResponse?> DemoLoginAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The room detail screen does not sign in.");

        public Task LogoutAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The room detail screen does not sign out.");

        public Task<SearchResultDto<ListingSummaryDto>> SearchByAreaAsync(
            AreaSearchRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The room detail screen does not search by area.");

        public Task<SavedSearchDto> CreateSavedSearchAsync(
            CreateSavedSearchRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The room detail screen does not save searches.");

        public Task<SavedSearchDto?> SetSavedSearchAlertAsync(
            Guid id,
            SavedSearchAlertState alertState,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The room detail screen does not change alerts.");

        public Task DeleteSavedSearchAsync(Guid id, CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The room detail screen does not delete saved searches.");

        public Task<IReadOnlyList<NotificationDto>> GetNotificationsAsync(
            int limit = 20,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The room detail screen does not load notifications.");
    }

    private sealed class FakePhotosApiClient : IPhotosApiClient
    {
        public ListingPhotosFetchResult Result { get; set; } =
            new(ListingPhotosFetchOutcome.Found, Array.Empty<ListingPhotoDto>());

        public Exception? Exception { get; set; }

        public List<Guid> RequestedIds { get; } = new();

        public Task<ListingPhotosFetchResult> GetPhotosAsync(
            Guid listingId,
            CancellationToken cancellationToken = default)
        {
            RequestedIds.Add(listingId);

            return Exception is { } exception
                ? Task.FromException<ListingPhotosFetchResult>(exception)
                : Task.FromResult(Result);
        }

        public Task<ListingPhotosUploadResult> UploadPhotosAsync(
            Guid listingId,
            IReadOnlyList<ListingPhotoUpload> files,
            ListingPhotoKind kind,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException("The room detail screen does not upload photos.");
    }

    private sealed class FakeFavouritesService : IFavouritesService
    {
        public List<FavouriteRoomDto> CachedItems { get; } = new();

        public List<Guid> AddedIds { get; } = new();

        public List<Guid> RemovedIds { get; } = new();

        public Exception? RefreshException { get; set; }

        public Exception? AddException { get; set; }

        public IReadOnlyList<FavouriteRoomDto> Items => CachedItems;

        public bool IsFavourite(Guid listingId)
            => CachedItems.Exists(item => item.ListingId == listingId);

        public Task<bool> RefreshAsync(CancellationToken cancellationToken = default)
            => RefreshException is { } exception
                ? Task.FromException<bool>(exception)
                : Task.FromResult(true);

        public Task AddAsync(Guid listingId, CancellationToken cancellationToken = default)
        {
            AddedIds.Add(listingId);

            if (AddException is { } exception)
                return Task.FromException(exception);

            if (!IsFavourite(listingId))
                CachedItems.Insert(0, CreateFavourite(listingId));

            return Task.CompletedTask;
        }

        public Task<FavouriteRoomDto?> RemoveAsync(Guid listingId, CancellationToken cancellationToken = default)
        {
            RemovedIds.Add(listingId);
            var index = CachedItems.FindIndex(item => item.ListingId == listingId);
            if (index < 0)
                return Task.FromResult<FavouriteRoomDto?>(null);

            var removed = CachedItems[index];
            CachedItems.RemoveAt(index);
            return Task.FromResult<FavouriteRoomDto?>(removed);
        }

        public Task RestoreAsync(FavouriteRoomDto item, CancellationToken cancellationToken = default)
        {
            if (!IsFavourite(item.ListingId))
                CachedItems.Insert(0, item);

            return Task.CompletedTask;
        }
    }

    private sealed class FakeUndoService : IUndoService
    {
        public List<FavouriteRoomDto> Offered { get; } = new();

        public Func<FavouriteRoomDto, Task>? OnOffer { get; set; }

        public async Task OfferRemovalUndoAsync(
            FavouriteRoomDto item,
            CancellationToken cancellationToken = default)
        {
            Offered.Add(item);

            if (OnOffer is not null)
                await OnOffer(item);
        }
    }

    private sealed class FakeAlertPrompt : IAlertPrompt
    {
        public List<(string Title, string Message)> Alerts { get; } = new();

        public Task ShowAsync(
            string title,
            string message,
            string dismissText = "OK",
            CancellationToken cancellationToken = default)
        {
            Alerts.Add((title, message));
            return Task.CompletedTask;
        }

        public Task<bool> ConfirmAsync(
            string title,
            string message,
            string acceptText,
            string cancelText,
            CancellationToken cancellationToken = default)
            => Task.FromResult(true);
    }

    private sealed class FakeListingReportsClient : IListingReportsClient
    {
        public List<Guid> RequestedIds { get; } = new();

        public Task<ListingReportSubmitResult> CreateReportAsync(
            Guid listingId,
            ListingReportReason reason,
            string? details,
            CancellationToken cancellationToken = default)
        {
            RequestedIds.Add(listingId);
            return Task.FromResult(new ListingReportSubmitResult(
                ListingReportSubmitOutcome.Created,
                Guid.NewGuid()));
        }
    }

    private sealed class FakeErrorHandler : IErrorHandler
    {
        public List<Exception> HandledExceptions { get; } = new();

        public void HandleError(Exception ex)
        {
            HandledExceptions.Add(ex);
        }
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public Task GoToListingEditorAsync(Guid? listingId = null) => Task.CompletedTask;

        public List<Guid> RequestedListingIds { get; } = new();

        public List<Guid> RequestedCheckoutListingIds { get; } = new();

        public int GoBackCount { get; private set; }

        public int GoToLoginCount { get; private set; }

        public Task GoToRoomDetailAsync(Guid listingId)
        {
            RequestedListingIds.Add(listingId);
            return Task.CompletedTask;
        }

        public Task GoToCheckoutAsync(Guid listingId)
        {
            RequestedCheckoutListingIds.Add(listingId);
            return Task.CompletedTask;
        }

        public Task GoToLoginAsync()
        {
            GoToLoginCount++;
            return Task.CompletedTask;
        }

        public Task GoToRegisterAsync() => Task.CompletedTask;

        public Task GoToRoleRootAsync(RoomToRentRadar.Models.AppUserRole? role) => Task.CompletedTask;

        public Task GoToDirectionsAsync(
            double destinationLat,
            double destinationLng,
            double? originLat,
            double? originLng)
            => throw new NotSupportedException("The room detail screen does not open directions directly.");

        public Task GoToComparisonAsync()
            => throw new NotSupportedException("The room detail screen does not open room comparison.");

        public Task GoBackAsync()
        {
            GoBackCount++;
            return Task.CompletedTask;
        }
    }
}
