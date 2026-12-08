using System.Globalization;
using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Navigation.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public sealed class HouseRulesEditorPageModelTests
{
    [Test]
    public async Task LoadForRoomAsync_WithExistingVersions_OrdersNewestFirstAndPrefillsLatest()
    {
        var gateway = Substitute.For<IMyListingGateway>();
        var navigation = Substitute.For<INavigationService>();
        var v1 = CreateDto(version: 1, guestPolicy: GuestPolicy.NotAllowed, otherRules: "Old rule");
        var v2 = CreateDto(version: 2, guestPolicy: GuestPolicy.Allowed, otherRules: "Latest rule");
        gateway.ListHouseRulesVersionsAsync("room-1", Arg.Any<CancellationToken>())
            .Returns([v1, v2]);

        var vm = new HouseRulesEditorPageModel(gateway, navigation);

        await vm.LoadForRoomAsync("room-1");

        Assert.That(vm.State, Is.EqualTo(ViewState.Content));
        Assert.That(vm.HasVersions, Is.True);
        Assert.That(vm.Versions.Select(v => v.VersionNumber), Is.EqualTo(new[] { 2, 1 }));
        Assert.That(vm.CurrentVersionBadgeText, Is.EqualTo("v2"));
        Assert.That(vm.SelectedGuestPolicy, Is.EqualTo(GuestPolicy.Allowed));
        Assert.That(vm.OtherRules, Is.EqualTo("Latest rule"));
    }

    [Test]
    public async Task LoadForRoomAsync_WithEmptyVersions_SetsContentStateAndDefaultForm()
    {
        var gateway = Substitute.For<IMyListingGateway>();
        var navigation = Substitute.For<INavigationService>();
        gateway.ListHouseRulesVersionsAsync("room-1", Arg.Any<CancellationToken>())
            .Returns([]);

        var vm = new HouseRulesEditorPageModel(gateway, navigation);

        await vm.LoadForRoomAsync("room-1");

        Assert.That(vm.State, Is.EqualTo(ViewState.Content));
        Assert.That(vm.HasVersions, Is.False);
        Assert.That(vm.CurrentVersionBadgeText, Is.Empty);
        Assert.That(vm.SelectedGuestPolicy, Is.EqualTo(GuestPolicy.DaytimeOnly));
        Assert.That(vm.SelectedCookingPolicy, Is.EqualTo(CookingPolicy.SharedKitchenOnly));
    }

    [Test]
    public async Task LoadForRoomAsync_WhenApiThrows404_SetsErrorState()
    {
        var gateway = Substitute.For<IMyListingGateway>();
        var navigation = Substitute.For<INavigationService>();
        gateway.ListHouseRulesVersionsAsync("room-404", Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<HouseRulesDto>>(_ => throw new ApiException("Not found", HttpStatusCode.NotFound, "ROOM_NOT_FOUND"));

        var vm = new HouseRulesEditorPageModel(gateway, navigation);

        await vm.LoadForRoomAsync("room-404");

        Assert.That(vm.State, Is.EqualTo(ViewState.Error));
        Assert.That(vm.ErrorMessage, Is.Not.Empty);
    }

    [Test]
    public async Task SaveCommand_ValidChanges_CallsGatewayAndPrependsNewVersion()
    {
        var gateway = Substitute.For<IMyListingGateway>();
        var navigation = Substitute.For<INavigationService>();
        var v1 = CreateDto(version: 1, guestPolicy: GuestPolicy.DaytimeOnly, otherRules: "Initial");
        var v2 = CreateDto(version: 2, guestPolicy: GuestPolicy.Allowed, otherRules: "Updated");

        gateway.ListHouseRulesVersionsAsync("room-1", Arg.Any<CancellationToken>())
            .Returns([v1]);
        gateway.UpdateHouseRulesAsync("room-1", Arg.Any<UpdateHouseRulesRequest>(), Arg.Any<CancellationToken>())
            .Returns(v2);

        var vm = new HouseRulesEditorPageModel(gateway, navigation);
        await vm.LoadForRoomAsync("room-1");

        vm.SelectGuestPolicyCommand.Execute(GuestPolicy.Allowed);
        vm.OtherRules = "Updated";

        await vm.SaveCommand.ExecuteAsync(null);

        await gateway.Received(1).UpdateHouseRulesAsync(
            "room-1",
            Arg.Is<UpdateHouseRulesRequest>(r => r.GuestPolicy == GuestPolicy.Allowed && r.OtherRules == "Updated"),
            Arg.Any<CancellationToken>());
        Assert.That(vm.Versions.Select(v => v.VersionNumber), Is.EqualTo(new[] { 2, 1 }));
        Assert.That(vm.CurrentVersionBadgeText, Is.EqualTo("v2"));
        Assert.That(vm.HasSaveSuccess, Is.True);
        Assert.That(vm.HasSaveError, Is.False);
    }

    [Test]
    public async Task SaveCommand_InvalidNoteLength_DoesNotCallGatewayAndSetsFieldError()
    {
        var gateway = Substitute.For<IMyListingGateway>();
        var navigation = Substitute.For<INavigationService>();
        gateway.ListHouseRulesVersionsAsync("room-1", Arg.Any<CancellationToken>())
            .Returns([]);

        var vm = new HouseRulesEditorPageModel(gateway, navigation);
        await vm.LoadForRoomAsync("room-1");
        vm.GuestPolicyNote = new string('x', HouseRuleVersion.GuestPolicyNoteMaxLength + 1);

        await vm.SaveCommand.ExecuteAsync(null);

        await gateway.DidNotReceive().UpdateHouseRulesAsync(
            Arg.Any<string>(),
            Arg.Any<UpdateHouseRulesRequest>(),
            Arg.Any<CancellationToken>());
        Assert.That(vm.GuestPolicyNoteError, Is.Not.Empty);
        Assert.That(vm.HasSaveError, Is.True);
    }

    [Test]
    public async Task SaveCommand_WhenGatewayThrowsApiException_PreservesFormAndSetsSaveError()
    {
        var gateway = Substitute.For<IMyListingGateway>();
        var navigation = Substitute.For<INavigationService>();
        gateway.ListHouseRulesVersionsAsync("room-1", Arg.Any<CancellationToken>())
            .Returns([]);
        gateway.UpdateHouseRulesAsync("room-1", Arg.Any<UpdateHouseRulesRequest>(), Arg.Any<CancellationToken>())
            .Returns<HouseRulesDto>(_ => throw new ApiException("Conflict", HttpStatusCode.Conflict, "CONCURRENCY_CONFLICT"));

        var vm = new HouseRulesEditorPageModel(gateway, navigation);
        await vm.LoadForRoomAsync("room-1");
        vm.OtherRules = "Keep quiet";

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.That(vm.OtherRules, Is.EqualTo("Keep quiet"));
        Assert.That(vm.HasSaveError, Is.True);
        Assert.That(vm.HasSaveSuccess, Is.False);
        Assert.That(vm.IsSaving, Is.False);
    }

    [Test]
    public async Task OnLanguageChanged_WhenCultureSwitches_RefreshesOptionLabelsAndVersionSummaries()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;

        try
        {
            var en = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.CurrentCulture = en;
            CultureInfo.CurrentUICulture = en;
            LocalizedStrings.Instance.SetCulture(en);

            var gateway = Substitute.For<IMyListingGateway>();
            var navigation = Substitute.For<INavigationService>();
            gateway.ListHouseRulesVersionsAsync("room-1", Arg.Any<CancellationToken>())
                .Returns([CreateDto(version: 1, guestPolicy: GuestPolicy.Allowed, otherRules: null)]);

            var vm = new HouseRulesEditorPageModel(gateway, navigation);
            await vm.LoadForRoomAsync("room-1");

            var englishOption = vm.GuestPolicyOptions[0].Label;
            var englishSummary = vm.Versions[0].SummaryText;

            var vi = CultureInfo.GetCultureInfo("vi-VN");
            CultureInfo.CurrentCulture = vi;
            CultureInfo.CurrentUICulture = vi;
            LocalizedStrings.Instance.SetCulture(vi);

            Assert.That(vm.GuestPolicyOptions[0].Label, Is.Not.EqualTo(englishOption));
            Assert.That(vm.Versions[0].SummaryText, Is.Not.EqualTo(englishSummary));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
            LocalizedStrings.Instance.SetCulture(previousCulture);
        }
    }

    [Test]
    public async Task BackCommand_CallsNavigationGoBack()
    {
        var gateway = Substitute.For<IMyListingGateway>();
        var navigation = Substitute.For<INavigationService>();
        var vm = new HouseRulesEditorPageModel(gateway, navigation);

        await vm.BackCommand.ExecuteAsync(null);

        await navigation.Received(1).GoBackAsync();
    }

    [Test]
    public void NavigationPolicy_HouseRulesEditor_RequiresLandlordRole()
    {
        Assert.That(NavigationPolicy.RequiredRole(AppRoutes.HouseRulesEditor), Is.EqualTo("Landlord"));
        Assert.That(NavigationPolicy.CanAccess("Landlord", AppRoutes.HouseRulesEditor), Is.True);
        Assert.That(NavigationPolicy.CanAccess("Student", AppRoutes.HouseRulesEditor), Is.False);
    }

    [Test]
    public async Task SaveCommand_WhenLoadFailedOrNotLoaded_DoesNotCallGateway()
    {
        var gateway = Substitute.For<IMyListingGateway>();
        var navigation = Substitute.For<INavigationService>();
        gateway.ListHouseRulesVersionsAsync("room-1", Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<HouseRulesDto>>(_ => throw new ApiException("Forbidden", HttpStatusCode.Forbidden, "FORBIDDEN"));

        var vm = new HouseRulesEditorPageModel(gateway, navigation);

        // Before load completes: CanSave must be false
        Assert.That(vm.CanSave, Is.False);
        await vm.SaveCommand.ExecuteAsync(null);
        await gateway.DidNotReceive().UpdateHouseRulesAsync(Arg.Any<string>(), Arg.Any<UpdateHouseRulesRequest>(), Arg.Any<CancellationToken>());

        // After load fails: CanSave and IsSaveBarVisible must be false
        await vm.LoadForRoomAsync("room-1");
        Assert.That(vm.State, Is.EqualTo(ViewState.Error));
        Assert.That(vm.CanSave, Is.False);
        Assert.That(vm.IsSaveBarVisible, Is.False);

        await vm.SaveCommand.ExecuteAsync(null);
        await gateway.DidNotReceive().UpdateHouseRulesAsync(Arg.Any<string>(), Arg.Any<UpdateHouseRulesRequest>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task LoadForRoomAsync_WhenApiThrows403_SetsErrorStateAndDisablesSave()
    {
        var gateway = Substitute.For<IMyListingGateway>();
        var navigation = Substitute.For<INavigationService>();
        gateway.ListHouseRulesVersionsAsync("room-403", Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<HouseRulesDto>>(_ => throw new ApiException("Forbidden", HttpStatusCode.Forbidden, "FORBIDDEN"));

        var vm = new HouseRulesEditorPageModel(gateway, navigation);

        await vm.LoadForRoomAsync("room-403");

        Assert.That(vm.State, Is.EqualTo(ViewState.Error));
        Assert.That(vm.CanSave, Is.False);
        Assert.That(vm.IsSaveBarVisible, Is.False);
    }

    [Test]
    public async Task LoadForRoomAsync_WhenNetworkErrorAfterContent_SetsOfflineState()
    {
        var gateway = Substitute.For<IMyListingGateway>();
        var navigation = Substitute.For<INavigationService>();
        var v1 = CreateDto(version: 1, guestPolicy: GuestPolicy.Allowed, otherRules: "Initial");
        gateway.ListHouseRulesVersionsAsync("room-1", Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromResult<IReadOnlyList<HouseRulesDto>>([v1]),
                _ => Task.FromException<IReadOnlyList<HouseRulesDto>>(
                    new ApiException("Offline", 0, ApiErrorCodes.NetworkError)));

        var vm = new HouseRulesEditorPageModel(gateway, navigation);

        await vm.LoadForRoomAsync("room-1");
        Assert.That(vm.State, Is.EqualTo(ViewState.Content));

        await vm.LoadForRoomAsync("room-1");
        Assert.That(vm.State, Is.EqualTo(ViewState.Offline));
        Assert.That(vm.IsSaveBarVisible, Is.True);
    }

    [Test]
    public async Task ApplyQueryAttributes_MissingOrEmptyId_SetsErrorStateAndDoesNotStayLoading()
    {
        var gateway = Substitute.For<IMyListingGateway>();
        var navigation = Substitute.For<INavigationService>();
        var vm = new HouseRulesEditorPageModel(gateway, navigation);

        vm.ApplyQueryAttributes(new Dictionary<string, object> { ["id"] = "   " });
        await Task.Delay(50);

        Assert.That(vm.State, Is.EqualTo(ViewState.Error));
        Assert.That(vm.CanSave, Is.False);
    }

    [Test]
    public async Task OnLanguageChanged_WithActiveValidationErrorsAndSaveSuccess_ReLocalizesAllMessages()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;

        try
        {
            var en = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.CurrentCulture = en;
            CultureInfo.CurrentUICulture = en;
            LocalizedStrings.Instance.SetCulture(en);

            var gateway = Substitute.For<IMyListingGateway>();
            var navigation = Substitute.For<INavigationService>();
            var v1 = CreateDto(version: 1, guestPolicy: GuestPolicy.Allowed, otherRules: null);
            gateway.ListHouseRulesVersionsAsync("room-1", Arg.Any<CancellationToken>())
                .Returns([v1]);

            var vm = new HouseRulesEditorPageModel(gateway, navigation);
            await vm.LoadForRoomAsync("room-1");

            vm.GuestPolicyNote = new string('x', HouseRuleVersion.GuestPolicyNoteMaxLength + 1);
            await vm.SaveCommand.ExecuteAsync(null);
            var englishError = vm.GuestPolicyNoteError;
            var englishSaveErr = vm.SaveErrorMessage;

            var vi = CultureInfo.GetCultureInfo("vi-VN");
            CultureInfo.CurrentCulture = vi;
            CultureInfo.CurrentUICulture = vi;
            LocalizedStrings.Instance.SetCulture(vi);

            Assert.That(vm.GuestPolicyNoteError, Is.Not.EqualTo(englishError));
            Assert.That(vm.SaveErrorMessage, Is.Not.EqualTo(englishSaveErr));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
            LocalizedStrings.Instance.SetCulture(previousCulture);
        }
    }

    [Test]
    public void Counters_WhenTextIsNull_DoNotThrowAndReturnZero()
    {
        var gateway = Substitute.For<IMyListingGateway>();
        var navigation = Substitute.For<INavigationService>();
        var vm = new HouseRulesEditorPageModel(gateway, navigation)
        {
            GuestPolicyNote = null!,
            ParkingRules = null!,
            OtherRules = null!
        };

        Assert.That(vm.GuestPolicyNoteCounter, Is.EqualTo($"0/{HouseRuleVersion.GuestPolicyNoteMaxLength}"));
        Assert.That(vm.ParkingRulesCounter, Is.EqualTo($"0/{HouseRuleVersion.ParkingRulesMaxLength}"));
        Assert.That(vm.OtherRulesCounter, Is.EqualTo($"0/{HouseRuleVersion.OtherRulesMaxLength}"));
    }

    private static HouseRulesDto CreateDto(int version, GuestPolicy guestPolicy, string? otherRules) =>
        new(
            QuietHoursStart: "22:00",
            QuietHoursEnd: "06:00",
            CurfewTime: "23:00",
            GuestPolicy: guestPolicy,
            GuestPolicyNote: null,
            CookingPolicy: CookingPolicy.SharedKitchenOnly,
            ParkingAvailable: true,
            ParkingRules: null,
            PetsAllowed: false,
            SmokingAllowed: false,
            OtherRules: otherRules,
            VersionNumber: version,
            UpdatedAtUtc: new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc).AddHours(version));
}
