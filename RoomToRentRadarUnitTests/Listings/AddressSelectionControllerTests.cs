using System.Net;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;
using RoomToRentRadar.Services.Listings.Core;

namespace RoomToRentRadarUnitTests.Listings;

/// <summary>
/// T08.9 / US08 — cascading Province → Ward → optional Hamlet/Street selector state
/// (BR-ADDR-01..04, ADD-01..12). Pure controller: no MAUI/PageModel/XAML involved.
/// </summary>
[TestFixture]
public sealed class AddressSelectionControllerTests
{
    private IAddressCatalogGateway _gateway = null!;
    private AddressSelectionController _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _gateway = Substitute.For<IAddressCatalogGateway>();
        _sut = new AddressSelectionController(_gateway);
    }

    [TearDown]
    public void TearDown() => _sut.Dispose();

    [Test]
    public async Task EnsureInitializedAsync_LoadsOnlyActiveSupportedProvincesAndSelectsTheSingleOne()
    {
        // Arrange — one usable province among inactive/unsupported rows (ADD-01, BR-ADDR-02).
        UseProvinces(
            Province("01", "Hà Nội", isListingSupported: false),
            Province("19", "Thái Nguyên"),
            Province("20", "Inactive", isActive: false));
        _gateway.ListWardsAsync("19", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressWardDto>>([Ward("W1")]));

        // Act
        await _sut.EnsureInitializedAsync();

        // Assert
        Assert.That(_sut.Provinces.Select(p => p.ProvinceId), Is.EqualTo(new[] { "19" }));
        Assert.That(_sut.SelectedProvince?.ProvinceId, Is.EqualTo("19"));
        Assert.That(_sut.IsInitialized, Is.True);
        Assert.That(_sut.Wards.Select(w => w.WardId), Is.EqualTo(new[] { "W1" }));
        await _gateway.Received(1).ListProvincesAsync(true, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SelectProvinceAsync_ClearsWardAndHamletSelectionAndLoadsTheNewWards()
    {
        // Arrange — two supported provinces so the catalog does not auto-select one.
        UseProvinces(Province("19", "Thái Nguyên"), Province("20", "Khác"));
        UseWards("19", Ward("W19"));
        UseWards("20", Ward("W20", provinceId: "20"));
        UseHamlets("W19", Hamlet("H19", "W19"));
        await _sut.EnsureInitializedAsync();
        await _sut.SelectProvinceAsync(_sut.Provinces[0]);
        await _sut.SelectWardAsync(_sut.Wards[0]);
        _sut.SelectHamlet(_sut.Hamlets[0]);
        Assert.That(_sut.SelectedHamlet, Is.Not.Null);

        // Act
        await _sut.SelectProvinceAsync(_sut.Provinces[1]);

        // Assert — ADD-02.
        Assert.That(_sut.SelectedProvince?.ProvinceId, Is.EqualTo("20"));
        Assert.That(_sut.SelectedWard, Is.Null);
        Assert.That(_sut.SelectedHamlet, Is.Null);
        Assert.That(_sut.Hamlets, Is.Empty);
        Assert.That(_sut.Wards.Select(w => w.WardId), Is.EqualTo(new[] { "W20" }));
    }

    [Test]
    public async Task SelectWardAsync_ClearsThePreviousHamletAndLoadsTheNewHamlets()
    {
        // Arrange
        UseProvinces(Province("19", "Thái Nguyên"));
        UseWards("19", Ward("W1"), Ward("W2"));
        UseHamlets("W1", Hamlet("H1", "W1"));
        UseHamlets("W2", Hamlet("H2", "W2"));
        await _sut.EnsureInitializedAsync();
        await _sut.SelectWardAsync(_sut.Wards[0]);
        _sut.SelectHamlet(_sut.Hamlets[0]);

        // Act
        await _sut.SelectWardAsync(_sut.Wards[1]);

        // Assert — ADD-03.
        Assert.That(_sut.SelectedWard?.WardId, Is.EqualTo("W2"));
        Assert.That(_sut.SelectedHamlet, Is.Null);
        Assert.That(_sut.Hamlets.Select(h => h.HamletId), Is.EqualTo(new[] { "H2" }));
    }

    [Test]
    public async Task SelectProvinceAsync_SameProvinceKeepsWardAndHamletWithoutReloading()
    {
        // Arrange
        UseProvinces(Province("19", "Thái Nguyên"));
        UseWards("19", Ward("W1"));
        UseHamlets("W1", Hamlet("H1", "W1"));
        await _sut.EnsureInitializedAsync();
        await _sut.SelectWardAsync(_sut.Wards[0]);
        _sut.SelectHamlet(_sut.Hamlets[0]);

        // Act — re-select the same province (ADD-09: idempotent by query key).
        await _sut.SelectProvinceAsync(_sut.Provinces[0]);

        // Assert
        Assert.That(_sut.SelectedWard?.WardId, Is.EqualTo("W1"));
        Assert.That(_sut.SelectedHamlet?.HamletId, Is.EqualTo("H1"));
        Assert.That(_sut.Wards.Select(w => w.WardId), Is.EqualTo(new[] { "W1" }));
        Assert.That(_sut.Hamlets.Select(h => h.HamletId), Is.EqualTo(new[] { "H1" }));
        await _gateway.Received(1).ListWardsAsync("19", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SelectWardAsync_SameWardKeepsHamletWithoutReloading()
    {
        // Arrange
        UseProvinces(Province("19", "Thái Nguyên"));
        UseWards("19", Ward("W1"));
        UseHamlets("W1", Hamlet("H1", "W1"));
        await _sut.EnsureInitializedAsync();
        await _sut.SelectWardAsync(_sut.Wards[0]);
        _sut.SelectHamlet(_sut.Hamlets[0]);

        // Act — re-select the same ward (ADD-09).
        await _sut.SelectWardAsync(_sut.Wards[0]);

        // Assert
        Assert.That(_sut.SelectedHamlet?.HamletId, Is.EqualTo("H1"));
        Assert.That(_sut.Hamlets.Select(h => h.HamletId), Is.EqualTo(new[] { "H1" }));
        await _gateway.Received(1).ListHamletsAsync(
            "W1", Arg.Any<AddressSubdivisionKind?>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SelectWardAsync_ForeignWardIsIgnoredSilently()
    {
        // Arrange
        UseProvinces(Province("19", "Thái Nguyên"));
        UseWards("19");
        await _sut.EnsureInitializedAsync();

        // Act — a ward whose ProvinceId belongs to another province (ADD-04).
        await _sut.SelectWardAsync(Ward("W99", provinceId: "20"));

        // Assert
        Assert.That(_sut.SelectedWard, Is.Null);
        await _gateway.DidNotReceive().ListHamletsAsync(
            Arg.Any<string>(), Arg.Any<AddressSubdivisionKind?>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task SelectHamletNull_ClearsTheOptionalSelectionWithoutTouchingTheWard()
    {
        // Arrange
        UseProvinces(Province("19", "Thái Nguyên"));
        UseWards("19", Ward("W1"));
        UseHamlets("W1", Hamlet("H1", "W1"));
        await _sut.EnsureInitializedAsync();
        await _sut.SelectWardAsync(_sut.Wards[0]);
        _sut.SelectHamlet(_sut.Hamlets[0]);

        // Act
        _sut.SelectHamlet(null);

        // Assert — ADD-05.
        Assert.That(_sut.SelectedHamlet, Is.Null);
        Assert.That(_sut.SelectedWard?.WardId, Is.EqualTo("W1"));
    }

    [Test]
    public async Task SelectProvinceAsync_UnsupportedOrInactiveProvinceIsIgnored()
    {
        // Arrange
        UseProvinces(Province("19", "Thái Nguyên"));
        UseWards("19", Ward("W1"));
        await _sut.EnsureInitializedAsync();

        // Act — ADD-07.
        await _sut.SelectProvinceAsync(Province("01", "Hà Nội", isListingSupported: false));
        await _sut.SelectProvinceAsync(Province("20", "Inactive", isActive: false));

        // Assert
        Assert.That(_sut.SelectedProvince?.ProvinceId, Is.EqualTo("19"));
        Assert.That(_sut.Wards.Select(w => w.WardId), Is.EqualTo(new[] { "W1" }));
    }

    [Test]
    public async Task SelectProvinceAsync_StaleWardResponseDoesNotOverwriteTheNewerList()
    {
        // Arrange — two supported provinces, no auto-selection.
        UseProvinces(Province("19", "Thái Nguyên"), Province("20", "Khác"));
        await _sut.EnsureInitializedAsync();

        var slowWards = new TaskCompletionSource<IReadOnlyList<AddressWardDto>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _gateway.ListWardsAsync("19", Arg.Any<CancellationToken>()).Returns(slowWards.Task);
        UseWards("20", Ward("W20", provinceId: "20"));

        // Act — start province 19 (slow), then switch to province 20 before 19 answers.
        var staleCall = _sut.SelectProvinceAsync(_sut.Provinces[0]);
        await _sut.SelectProvinceAsync(_sut.Provinces[1]);
        slowWards.SetResult([Ward("W19", provinceId: "19")]);
        await staleCall;

        // Assert — the older response is discarded (ADD-09).
        Assert.That(_sut.SelectedProvince?.ProvinceId, Is.EqualTo("20"));
        Assert.That(_sut.Wards.Select(w => w.WardId), Is.EqualTo(new[] { "W20" }));
    }

    [Test]
    public async Task WardLoadError_KeepsProvinceAndRetryReloadsOnlyTheWardLevel()
    {
        // Arrange
        UseProvinces(Province("19", "Thái Nguyên"));
        var calls = 0;
        _gateway.ListWardsAsync("19", Arg.Any<CancellationToken>()).Returns(_ =>
        {
            calls++;
            return calls == 1
                ? Task.FromException<IReadOnlyList<AddressWardDto>>(
                    new ApiException("offline", HttpStatusCode.ServiceUnavailable, ApiErrorCodes.NetworkError))
                : Task.FromResult<IReadOnlyList<AddressWardDto>>([Ward("W1")]);
        });

        // Act
        await _sut.EnsureInitializedAsync();

        // Assert — error state, province kept, no error cached as an empty result (ADD-10).
        Assert.That(_sut.WardState, Is.EqualTo(AddressLoadState.Error));
        Assert.That(_sut.SelectedProvince?.ProvinceId, Is.EqualTo("19"));
        Assert.That(_sut.Wards, Is.Empty);
        Assert.That(calls, Is.EqualTo(1));

        // Act
        await _sut.RetryAsync(AddressLevel.Ward);

        // Assert — retry only reloads wards.
        Assert.That(_sut.WardState, Is.EqualTo(AddressLoadState.Loaded));
        Assert.That(_sut.Wards.Select(w => w.WardId), Is.EqualTo(new[] { "W1" }));
        await _gateway.Received(1).ListProvincesAsync(true, Arg.Any<CancellationToken>());
        Assert.That(calls, Is.EqualTo(2));
    }

    [Test]
    public async Task ProvinceLoadError_RetrySuccess_MarksInitializedAndLoadsProvinces()
    {
        // Arrange — first province load fails so the wizard stays uninitialized.
        var calls = 0;
        _gateway.ListProvincesAsync(true, Arg.Any<CancellationToken>()).Returns(_ => ++calls == 1
            ? Task.FromException<IReadOnlyList<AddressProvinceDto>>(
                new ApiException("offline", HttpStatusCode.ServiceUnavailable, ApiErrorCodes.NetworkError))
            : Task.FromResult<IReadOnlyList<AddressProvinceDto>>([Province("19", "Thái Nguyên")]));

        await _sut.EnsureInitializedAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.ProvinceState, Is.EqualTo(AddressLoadState.Error));
            Assert.That(_sut.IsInitialized, Is.False);
        });

        // Act — ADD-10: the succeeded retry marks the catalog initialized.
        await _sut.RetryAsync(AddressLevel.Province);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(_sut.ProvinceState, Is.EqualTo(AddressLoadState.Loaded));
            Assert.That(_sut.IsInitialized, Is.True);
            Assert.That(_sut.Provinces.Select(p => p.ProvinceId), Is.EqualTo(new[] { "19" }));
            Assert.That(calls, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task RestoreAsync_WithCatalogIds_SelectsTheMatchingOptions()
    {
        // Arrange
        UseProvinces(Province("19", "Thái Nguyên"));
        UseWards("19", Ward("W1"));
        UseHamlets("W1", Hamlet("H1", "W1", AddressSubdivisionKind.Street, name: "Đường Lương Ngọc Quyến"));

        // Act — ADD-11.
        await _sut.RestoreAsync(new AddressRestoreSelection(
            "19", "Thái Nguyên", "W1", "Ward 1", "H1", "Đường Lương Ngọc Quyến", AddressSubdivisionKind.Street));

        // Assert
        Assert.That(_sut.SelectedProvince?.ProvinceId, Is.EqualTo("19"));
        Assert.That(_sut.SelectedWard?.WardId, Is.EqualTo("W1"));
        Assert.That(_sut.SelectedHamlet?.HamletId, Is.EqualTo("H1"));
        Assert.That(_sut.SelectedHamletName, Is.EqualTo("Đường Lương Ngọc Quyến"));
        Assert.That(_sut.HamletState, Is.EqualTo(AddressLoadState.Loaded));
    }

    [Test]
    public async Task RestoreAsync_LegacyDraftWithoutProvince_DoesNotGuessAWard()
    {
        // Arrange
        UseProvinces(Province("19", "Thái Nguyên"));
        UseWards("19", Ward("W1"));

        // Act — ADD-12.
        await _sut.RestoreAsync(new AddressRestoreSelection(null, null, null, null, null, null, null));

        // Assert — province auto-selected, ward stays empty.
        Assert.That(_sut.SelectedProvince?.ProvinceId, Is.EqualTo("19"));
        Assert.That(_sut.SelectedWard, Is.Null);
        Assert.That(_sut.SelectedHamlet, Is.Null);
        Assert.That(_sut.Wards.Select(w => w.WardId), Is.EqualTo(new[] { "W1" }));
    }

    [Test]
    public async Task RestoreAsync_UnknownProvinceId_ClearsProvinceAndBelow()
    {
        // Arrange
        UseProvinces(Province("19", "Thái Nguyên"));

        // Act
        await _sut.RestoreAsync(new AddressRestoreSelection("99", "Gone", null, null, null, null, null));

        // Assert — the loaded province list stays available but nothing is selected.
        Assert.That(_sut.Provinces.Select(p => p.ProvinceId), Is.EqualTo(new[] { "19" }));
        Assert.That(_sut.SelectedProvince, Is.Null);
        Assert.That(_sut.SelectedWard, Is.Null);
        Assert.That(_sut.SelectedHamlet, Is.Null);
        Assert.That(_sut.Wards, Is.Empty);
    }

    [Test]
    public async Task RestoreAsync_HamletLoadFailure_KeepsTheValidProvinceAndWard()
    {
        // Arrange
        UseProvinces(Province("19", "Thái Nguyên"));
        UseWards("19", Ward("W1"));
        _gateway.ListHamletsAsync("W1", Arg.Any<AddressSubdivisionKind?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<AddressHamletDto>>(
                new ApiException("offline", HttpStatusCode.ServiceUnavailable, ApiErrorCodes.NetworkError)));

        // Act
        await _sut.RestoreAsync(new AddressRestoreSelection(
            "19", "Thái Nguyên", "W1", "Ward 1", "H1", "Hamlet 1", AddressSubdivisionKind.Hamlet));

        // Assert — higher selections survive, hamlet is not guessed (ADD-10/ADD-11).
        Assert.That(_sut.SelectedProvince?.ProvinceId, Is.EqualTo("19"));
        Assert.That(_sut.SelectedWard?.WardId, Is.EqualTo("W1"));
        Assert.That(_sut.SelectedHamlet, Is.Null);
        Assert.That(_sut.HamletState, Is.EqualTo(AddressLoadState.Error));
    }

    [Test]
    public async Task GetOptions_SearchIsDiacriticInsensitiveAndDoesNotMutateSelection()
    {
        // Arrange
        UseProvinces(Province("19", "Thái Nguyên"));
        UseWards("19", Ward("W1", name: "Phường Đồng Quang"), Ward("W2", name: "Phường Quang Trung"));
        await _sut.EnsureInitializedAsync();

        // Act
        var options = _sut.GetOptions(AddressLevel.Ward, "phuong dong quang");

        // Assert
        Assert.That(options.Select(o => o.Id), Is.EqualTo(new[] { "W1" }));
        Assert.That(_sut.SelectedWard, Is.Null);
    }

    [Test]
    public async Task SelectWardAsync_WithNoHamlets_SetsEmptyStateAndKeepsTheWard()
    {
        // Arrange
        UseProvinces(Province("19", "Thái Nguyên"));
        UseWards("19", Ward("W1"));
        UseHamlets("W1");
        await _sut.EnsureInitializedAsync();

        // Act
        await _sut.SelectWardAsync(_sut.Wards[0]);

        // Assert — ADD-05 (hamlet optional) / empty catalog never clears the ward.
        Assert.That(_sut.HamletState, Is.EqualTo(AddressLoadState.Empty));
        Assert.That(_sut.SelectedWard?.WardId, Is.EqualTo("W1"));
        Assert.That(_sut.Hamlets, Is.Empty);
    }

    [Test]
    public async Task SelectProvince_Repeatedly_UsesTheSessionCacheAndDoesNotCallTheGatewayAgain()
    {
        // Arrange — two provinces so nothing is auto-selected.
        UseProvinces(Province("19", "Thái Nguyên"), Province("20", "Khác"));
        UseWards("19", Ward("W19"));
        UseWards("20", Ward("W20", provinceId: "20"));
        await _sut.EnsureInitializedAsync();

        // Act
        await _sut.SelectProvinceAsync(_sut.Provinces[0]);
        await _sut.SelectProvinceAsync(_sut.Provinces[1]);
        await _sut.SelectProvinceAsync(_sut.Provinces[0]);

        // Assert
        await _gateway.Received(1).ListWardsAsync("19", Arg.Any<CancellationToken>());
        await _gateway.Received(1).ListWardsAsync("20", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task GetOptions_HamletBadgeComesFromTheSubdivisionKind()
    {
        // Arrange
        UseProvinces(Province("19", "Thái Nguyên"));
        UseWards("19", Ward("W1"));
        UseHamlets(
            "W1",
            Hamlet("H1", "W1", AddressSubdivisionKind.Hamlet),
            Hamlet("S1", "W1", AddressSubdivisionKind.Street));
        await _sut.EnsureInitializedAsync();
        await _sut.SelectWardAsync(_sut.Wards[0]);

        // Act
        var options = _sut.GetOptions(AddressLevel.Hamlet, null);

        // Assert
        Assert.That(options.Single(o => o.Id == "H1").BadgeKey, Is.EqualTo("ListingEditor_AddressPicker_Hamlet"));
        Assert.That(options.Single(o => o.Id == "S1").BadgeKey, Is.EqualTo("ListingEditor_AddressPicker_Street"));
        Assert.That(options.Single(o => o.Id == "H1").Level, Is.EqualTo(AddressLevel.Hamlet));
    }

    [Test]
    public async Task SelectProvince_LoadsOnlyActiveChildrenOfTheSelectedParent()
    {
        // Arrange
        UseProvinces(Province("19", "Thái Nguyên"));
        UseWards(
            "19",
            Ward("W1"),
            Ward("W2", isActive: false),
            Ward("W3", provinceId: "20"));
        UseHamlets(
            "W1",
            Hamlet("H1", "W1"),
            Hamlet("H2", "W1", isActive: false),
            Hamlet("H3", "W2"));
        await _sut.EnsureInitializedAsync();
        await _sut.SelectWardAsync(_sut.Wards[0]);

        // Assert
        Assert.That(_sut.Wards.Select(w => w.WardId), Is.EqualTo(new[] { "W1" }));
        Assert.That(_sut.Hamlets.Select(h => h.HamletId), Is.EqualTo(new[] { "H1" }));
    }

    [Test]
    public void SelectHamlet_ForeignHamletIsIgnoredSilently()
    {
        // Arrange
        _sut.SelectHamlet(Hamlet("H1", "W1"));

        // Assert — no ward selected yet, so nothing can be accepted.
        Assert.That(_sut.SelectedHamlet, Is.Null);
    }

    private void UseProvinces(params AddressProvinceDto[] provinces) =>
        _gateway.ListProvincesAsync(true, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressProvinceDto>>(provinces));

    private void UseWards(string provinceId, params AddressWardDto[] wards) =>
        _gateway.ListWardsAsync(provinceId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressWardDto>>(wards));

    private void UseHamlets(string wardId, params AddressHamletDto[] hamlets) =>
        _gateway.ListHamletsAsync(wardId, Arg.Any<AddressSubdivisionKind?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AddressHamletDto>>(hamlets));

    private static AddressProvinceDto Province(
        string id,
        string name,
        bool isActive = true,
        bool isListingSupported = true,
        int sortOrder = 0) =>
        new(id, name, name, "Province", isActive, isListingSupported, sortOrder);

    private static AddressWardDto Ward(
        string id,
        string provinceId = "19",
        bool isActive = true,
        string? name = null,
        int sortOrder = 0) =>
        new(id, provinceId, name ?? $"Ward {id}", "Ward", isActive, sortOrder);

    private static AddressHamletDto Hamlet(
        string id,
        string wardId,
        AddressSubdivisionKind kind = AddressSubdivisionKind.Hamlet,
        bool isActive = true,
        string? name = null,
        int sortOrder = 0) =>
        new(id, wardId, name ?? $"Hamlet {id}", kind, isActive, sortOrder);
}
