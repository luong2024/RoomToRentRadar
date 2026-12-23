using System.Globalization;
using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Search.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>SCR-SAVED-01 / UC-07 / UC-08 (US07, US05 AC4): SavedSearchesPageModel flows &amp; state handling.</summary>
[TestFixture]
public class SavedSearchesPageModelTests
{
    private static readonly CampusDto Ictu = new("ICTU", "ICT University", "ICTU", 21.5851, 105.8066, true);
    private static readonly CampusDto Tuaf = new("TUAF", "Agriculture University", "TUAF", 21.59462, 105.80550, false);

    private ISavedSearchGateway _gateway = null!;
    private SearchCriteriaStore _criteriaStore = null!;
    private SavedSearchDraftStore _draftStore = null!;
    private ICampusSelectionService _campusSelection = null!;
    private INavigationService _navigation = null!;
    private INotificationPermissionService _notificationPermission = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        _gateway = Substitute.For<ISavedSearchGateway>();
        _criteriaStore = new SearchCriteriaStore();
        _draftStore = new SavedSearchDraftStore();
        _campusSelection = Substitute.For<ICampusSelectionService>();
        _campusSelection.SelectedCampusId.Returns("ICTU");
        _campusSelection.CachedCampuses.Returns([Ictu, Tuaf]);
        _navigation = Substitute.For<INavigationService>();
        _notificationPermission = Substitute.For<INotificationPermissionService>();
        _notificationPermission.IsGrantedAsync().Returns(true);
    }

    [TearDown]
    public void TearDown() => LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

    private SavedSearchesPageModel CreateModel() => new(
        _gateway,
        _criteriaStore,
        _draftStore,
        _campusSelection,
        _navigation,
        _notificationPermission);

    private static SavedSearchDto SampleDto(
        string id = "ss-1",
        string name = "Near ICTU",
        string campusId = "ICTU",
        AlertState alertState = AlertState.Active,
        IReadOnlyList<GeoPointDto>? polygon = null) =>
        new(
            id,
            name,
            new SearchCriteriaDto(campusId, 1_000_000, 2_500_000, null, null, [RoomType.BoardingRoom], 2.0, "distance", polygon),
            alertState,
            DateTime.UtcNow,
            DateTime.UtcNow);

    [Test]
    public async Task AppearAsync_LoadsItems_SetsContentStateAndResolvesCampusShortName()
    {
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns([SampleDto("ss-1", "Near TUAF", "TUAF")]);
        var model = CreateModel();

        await model.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(model.State, Is.EqualTo(ViewState.Content));
            Assert.That(model.HasContent, Is.True);
            Assert.That(model.Items, Has.Count.EqualTo(1));
            Assert.That(model.Items[0].CampusDisplayName, Is.EqualTo("TUAF"));
        });
    }

    [Test]
    public async Task AppearAsync_EmptyList_SetsEmptyState()
    {
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns(Array.Empty<SavedSearchDto>());
        var model = CreateModel();

        await model.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(model.State, Is.EqualTo(ViewState.Empty));
            Assert.That(model.HasContent, Is.False);
            Assert.That(model.Items, Is.Empty);
        });
    }

    [Test]
    public async Task AppearAsync_WithPendingDraft_OpensSaveSheetWithSuggestedName()
    {
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns(Array.Empty<SavedSearchDto>());
        _draftStore.SetPendingDraft(new SavedSearchDraft(
            new SearchCriteriaDto("ICTU", null, 2_000_000, null, null, null, null, "distance", null),
            "ICTU",
            IsAreaSearch: false));
        var model = CreateModel();

        await model.AppearAsync();

        Assert.Multiple(() =>
        {
            Assert.That(model.IsSheetOpen, Is.True);
            Assert.That(model.IsRenameMode, Is.False);
            Assert.That(model.SheetAlertsEnabled, Is.True);
            Assert.That(model.SheetName, Is.Not.Empty);
            Assert.That(model.SheetName.Length, Is.LessThanOrEqualTo(50));
        });
    }

    [Test]
    public async Task SubmitSheetAsync_InvalidName_ShowsErrorWithoutCallingGateway()
    {
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns(Array.Empty<SavedSearchDto>());
        var model = CreateModel();
        await model.AppearAsync();
        model.OpenSaveCurrentSheetCommand.Execute(null);
        model.SheetName = "   ";

        await model.SubmitSheetCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(model.HasSheetError, Is.True);
            Assert.That(model.IsSheetOpen, Is.True);
        });
        await _gateway.DidNotReceive().CreateSavedSearchAsync(Arg.Any<CreateSavedSearchRequest>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SubmitSheetAsync_ValidCreate_InsertsRowAndTransitionsToContent()
    {
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns(Array.Empty<SavedSearchDto>());
        _gateway.CreateSavedSearchAsync(Arg.Any<CreateSavedSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(SampleDto("ss-new", "Budget ICTU", "ICTU", AlertState.Active));
        var model = CreateModel();
        await model.AppearAsync();
        model.OpenSaveCurrentSheetCommand.Execute(null);
        model.SheetName = "Budget ICTU";

        await model.SubmitSheetCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(model.IsSheetOpen, Is.False);
            Assert.That(model.State, Is.EqualTo(ViewState.Content));
            Assert.That(model.Items, Has.Count.EqualTo(1));
            Assert.That(model.Items[0].Name, Is.EqualTo("Budget ICTU"));
        });
    }

    [Test]
    public async Task SubmitSheetAsync_LimitExceeded_DisplaysLocalizedSheetError()
    {
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns([SampleDto()]);
        _gateway.CreateSavedSearchAsync(Arg.Any<CreateSavedSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns<SavedSearchDto>(_ => throw new ApiException("Limit reached", HttpStatusCode.Conflict, "LIMIT_EXCEEDED"));
        var model = CreateModel();
        await model.AppearAsync();
        model.OpenSaveCurrentSheetCommand.Execute(null);
        model.SheetName = "11th Search";

        await model.SubmitSheetCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(model.HasSheetError, Is.True);
            Assert.That(model.SheetError, Is.EqualTo(AppResources.GetString("Error_LIMIT_EXCEEDED")));
            Assert.That(model.IsSheetOpen, Is.True);
        });
    }

    [Test]
    public async Task CycleAlertStateAsync_CyclesAndHandlesOfflineError()
    {
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns([SampleDto(alertState: AlertState.Active)]);
        _gateway.SetSavedSearchAlertAsync("ss-1", Arg.Is<SetAlertStateRequest>(r => r.AlertState == AlertState.Paused), Arg.Any<CancellationToken>())
            .Returns(SampleDto(alertState: AlertState.Paused));
        var model = CreateModel();
        await model.AppearAsync();

        await model.CycleAlertStateCommand.ExecuteAsync(model.Items[0]);
        Assert.That(model.Items[0].AlertState, Is.EqualTo(AlertState.Paused));

        _gateway.SetSavedSearchAlertAsync("ss-1", Arg.Is<SetAlertStateRequest>(r => r.AlertState == AlertState.Off), Arg.Any<CancellationToken>())
            .Returns<SavedSearchDto>(_ => throw new ApiException("Offline", 0, ApiErrorCodes.NetworkError));

        await model.CycleAlertStateCommand.ExecuteAsync(model.Items[0]);

        Assert.Multiple(() =>
        {
            Assert.That(model.HasBannerMessage, Is.True);
            Assert.That(model.BannerMessage, Is.EqualTo(AppResources.GetString("SavedSearches_OfflineNotice")));
            Assert.That(model.Items[0].AlertState, Is.EqualTo(AlertState.Paused));
        });
    }

    [Test]
    public async Task ShowRowActions_RenameAndDelete_ExecutesExpectedGatewayCalls()
    {
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns([SampleDto("ss-1", "Original")]);
        _gateway.UpdateSavedSearchAsync("ss-1", Arg.Any<UpdateSavedSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(SampleDto("ss-1", "Renamed"));
        var model = CreateModel();
        await model.AppearAsync();

        model.ActionSheetRequested = (_, _, _, _) => Task.FromResult<string?>(AppResources.GetString("SavedSearches_Action_Rename"));
        await model.ShowRowActionsCommand.ExecuteAsync(model.Items[0]);
        Assert.Multiple(() =>
        {
            Assert.That(model.IsSheetOpen, Is.True);
            Assert.That(model.IsRenameMode, Is.True);
            Assert.That(model.ShowAlertToggle, Is.False);
        });

        model.SheetName = "Renamed";
        await model.SubmitSheetCommand.ExecuteAsync(null);
        Assert.That(model.Items[0].Name, Is.EqualTo("Renamed"));

        model.ActionSheetRequested = (_, _, delete, _) => Task.FromResult<string?>(delete);
        model.ConfirmDialogRequested = (_, _, _, _) => Task.FromResult(true);
        await model.ShowRowActionsCommand.ExecuteAsync(model.Items[0]);

        await _gateway.Received(1).DeleteSavedSearchAsync("ss-1", Arg.Any<CancellationToken>());
        Assert.Multiple(() =>
        {
            Assert.That(model.Items, Is.Empty);
            Assert.That(model.State, Is.EqualTo(ViewState.Empty));
        });
    }

    [Test]
    public async Task OpenSavedSearch_WithoutAndWithPolygon_AppliesCampusAndNavigates()
    {
        var polygon = new[]
        {
            new GeoPointDto(21.590, 105.800),
            new GeoPointDto(21.590, 105.810),
            new GeoPointDto(21.598, 105.810)
        };
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns([
                SampleDto("ss-list", "List Search", "TUAF", AlertState.Off, null),
                SampleDto("ss-map", "Area Search", "TUAF", AlertState.Active, polygon)
            ]);
        var model = CreateModel();
        await model.AppearAsync();

        await model.OpenSavedSearchCommand.ExecuteAsync(model.Items[0]);
        Assert.That(_criteriaStore.Current.CampusId, Is.EqualTo("TUAF"));
        await _navigation.Received(1).GoToTabAsync(AppRoutes.Explore);

        await model.OpenSavedSearchCommand.ExecuteAsync(model.Items[1]);
        var pending = _draftStore.ConsumePendingMapArea();
        Assert.Multiple(() =>
        {
            Assert.That(pending, Is.Not.Null);
            Assert.That(pending!.CampusId, Is.EqualTo("TUAF"));
            Assert.That(pending.CampusDisplayName, Is.EqualTo("TUAF"));
            Assert.That(pending.Polygon, Has.Count.EqualTo(3));
        });
        await _navigation.Received(1).GoToTabAsync(AppRoutes.Map);
    }

    [Test]
    public async Task LanguageChanged_UpdatesLocalizedRowAndPageStrings()
    {
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns([SampleDto(alertState: AlertState.Active)]);
        var model = CreateModel();
        await model.AppearAsync();

        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(model.TitleText, Is.EqualTo(AppResources.GetString("SavedSearches_Title")));
            Assert.That(model.Items[0].AlertBadgeText, Is.EqualTo(AppResources.GetString("SavedSearches_Alert_Active")));
        });
    }

    [Test]
    public async Task SubmitSheetAsync_CreateWithAlertsEnabledAndPermissionDenied_RequestsPermissionAndStillCreates()
    {
        _notificationPermission.IsGrantedAsync().Returns(false);
        _notificationPermission.RequestAsync().Returns(false);
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns(Array.Empty<SavedSearchDto>());
        _gateway.CreateSavedSearchAsync(Arg.Any<CreateSavedSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(SampleDto("ss-new", "Alerts On", "ICTU", AlertState.Active));
        var model = CreateModel();
        await model.AppearAsync();
        model.OpenSaveCurrentSheetCommand.Execute(null);
        model.SheetName = "Alerts On";
        model.SheetAlertsEnabled = true;

        await model.SubmitSheetCommand.ExecuteAsync(null);

        await _notificationPermission.Received(1).RequestAsync();
        await _gateway.Received(1).CreateSavedSearchAsync(
            Arg.Is<CreateSavedSearchRequest>(r => r.AlertState == AlertState.Active),
            Arg.Any<CancellationToken>());
        Assert.That(model.IsSheetOpen, Is.False);
    }

    [Test]
    public async Task SubmitSheetAsync_CreateWithAlertsDisabled_DoesNotRequestNotificationPermission()
    {
        _notificationPermission.IsGrantedAsync().Returns(false);
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns(Array.Empty<SavedSearchDto>());
        _gateway.CreateSavedSearchAsync(Arg.Any<CreateSavedSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(SampleDto("ss-new", "Alerts Off", "ICTU", AlertState.Off));
        var model = CreateModel();
        await model.AppearAsync();
        model.OpenSaveCurrentSheetCommand.Execute(null);
        model.SheetName = "Alerts Off";
        model.SheetAlertsEnabled = false;

        await model.SubmitSheetCommand.ExecuteAsync(null);

        await _notificationPermission.DidNotReceive().RequestAsync();
    }

    [Test]
    public async Task CycleAlertStateAsync_TransitionToActive_RequestsNotificationPermission()
    {
        _notificationPermission.IsGrantedAsync().Returns(false);
        _notificationPermission.RequestAsync().Returns(true);
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns([SampleDto(alertState: AlertState.Off)]);
        _gateway.SetSavedSearchAlertAsync("ss-1", Arg.Is<SetAlertStateRequest>(r => r.AlertState == AlertState.Active), Arg.Any<CancellationToken>())
            .Returns(SampleDto(alertState: AlertState.Active));
        _gateway.SetSavedSearchAlertAsync("ss-1", Arg.Is<SetAlertStateRequest>(r => r.AlertState == AlertState.Paused), Arg.Any<CancellationToken>())
            .Returns(SampleDto(alertState: AlertState.Paused));
        var model = CreateModel();
        await model.AppearAsync();

        // Off -> Active requests permission
        await model.CycleAlertStateCommand.ExecuteAsync(model.Items[0]);
        await _notificationPermission.Received(1).RequestAsync();

        // Active -> Paused does not request permission again
        await model.CycleAlertStateCommand.ExecuteAsync(model.Items[0]);
        await _notificationPermission.Received(1).RequestAsync();
    }

    [Test]
    public void AlertCapHintText_ReturnsLocalizedThreeAlertsPerDayHint_InEnglishAndVietnamese()
    {
        var model = CreateModel();
        var changed = new List<string?>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
        Assert.Multiple(() =>
        {
            Assert.That(model.AlertCapHintText, Is.EqualTo(AppResources.GetString("SavedSearches_Sheet_AlertCapHint")));
            Assert.That(model.AlertCapHintText, Does.Contain("3"));
        });

        changed.Clear();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));
        Assert.Multiple(() =>
        {
            Assert.That(model.AlertCapHintText, Is.EqualTo(AppResources.GetString("SavedSearches_Sheet_AlertCapHint")));
            Assert.That(model.AlertCapHintText, Does.Contain("3"));
            Assert.That(changed, Does.Contain(nameof(SavedSearchesPageModel.AlertCapHintText)));
        });
    }

    [Test]
    public async Task ResetForSignedOut_ClearsItemsClosesSheetAndResetsBanner()
    {
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns([SampleDto("ss-1", "Near ICTU")]);
        var model = CreateModel();
        await model.AppearAsync();
        model.OpenSaveCurrentSheetCommand.Execute(null);
        model.BannerMessage = "Offline";

        model.ResetForSignedOut();

        Assert.Multiple(() =>
        {
            Assert.That(model.Items, Is.Empty);
            Assert.That(model.IsSheetOpen, Is.False);
            Assert.That(model.BannerMessage, Is.Empty);
            Assert.That(model.HasContent, Is.False);
            Assert.That(model.State, Is.EqualTo(ViewState.Empty));
        });
    }

    [Test]
    public async Task AppearAsync_WhenResetForSignedOutCalledBeforeSlowResponseCompletes_IgnoresStaleItemsAndStaysEmpty()
    {
        var tcs = new TaskCompletionSource<IReadOnlyList<SavedSearchDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns(_ => tcs.Task);
        var model = CreateModel();

        var appearTask = model.AppearAsync();
        model.ResetForSignedOut();
        tcs.SetResult([SampleDto("ss-old", "Old User Search")]);
        await appearTask;

        Assert.Multiple(() =>
        {
            Assert.That(model.Items, Is.Empty);
            Assert.That(model.HasContent, Is.False);
            Assert.That(model.State, Is.EqualTo(ViewState.Empty));
        });
    }

    [Test]
    public async Task AppearAsync_WhenResetForSignedOutCalledBeforeSlowFailure_IgnoresStaleErrorAndStaysEmpty()
    {
        var tcs = new TaskCompletionSource<IReadOnlyList<SavedSearchDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns(_ => tcs.Task);
        var model = CreateModel();

        var appearTask = model.AppearAsync();
        model.ResetForSignedOut();
        tcs.SetException(new ApiException("Offline", 0, ApiErrorCodes.NetworkError));
        await appearTask;

        Assert.Multiple(() =>
        {
            Assert.That(model.Items, Is.Empty);
            Assert.That(model.HasContent, Is.False);
            Assert.That(model.ErrorMessage, Is.Empty);
            Assert.That(model.State, Is.EqualTo(ViewState.Empty));
        });
    }

    [Test]
    public async Task CycleAlertStateAsync_WhenResetForSignedOutCalledMidFlight_DoesNotMutateBannerOrRow()
    {
        _gateway.ListMySavedSearchesAsync(Arg.Any<CancellationToken>())
            .Returns([SampleDto("ss-1", "Old Search", alertState: AlertState.Active)]);
        var mutationTcs = new TaskCompletionSource<SavedSearchDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        _gateway.SetSavedSearchAlertAsync("ss-1", Arg.Any<SetAlertStateRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => mutationTcs.Task);
        var model = CreateModel();
        await model.AppearAsync();
        var row = model.Items[0];

        var cycleTask = model.CycleAlertStateCommand.ExecuteAsync(row);
        model.ResetForSignedOut();
        mutationTcs.SetException(new ApiException("Offline", 0, ApiErrorCodes.NetworkError));
        await cycleTask;

        Assert.Multiple(() =>
        {
            Assert.That(model.Items, Is.Empty);
            Assert.That(model.BannerMessage, Is.Empty);
            Assert.That(model.State, Is.EqualTo(ViewState.Empty));
        });
    }
}
