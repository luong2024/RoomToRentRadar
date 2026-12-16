using System.Globalization;
using System.Net;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Compare.Core;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Maps.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadarUnitTests.Compare.Fixtures;

namespace RoomToRentRadarUnitTests.PageModels;

/// <summary>
/// US10 AC1–AC3 / SCR-CMP-01 tests for <see cref="ComparePageModel"/>.
/// </summary>
[TestFixture]
public class ComparePageModelTests
{
    private IRoomComparisonGateway _gateway = null!;
    private InMemoryStore _trayStore = null!;
    private CompareTrayService _trayService = null!;
    private INavigationService _navigation = null!;
    private ICampusSelectionService _campusSelection = null!;
    private IComparisonImageRenderer _renderer = null!;
    private IComparisonExportFileService _fileService = null!;
    private IShareService _shareService = null!;
    private IDeviceActions _deviceActions = null!;
    private ComparePageModel _sut = null!;

    [SetUp]
    public void SetUp()
    {
        AppResources.Culture = CultureInfo.GetCultureInfo("en-US");
        _gateway = Substitute.For<IRoomComparisonGateway>();
        _trayStore = new InMemoryStore();
        _trayService = new CompareTrayService(_trayStore);
        _navigation = Substitute.For<INavigationService>();
        _campusSelection = Substitute.For<ICampusSelectionService>();
        _campusSelection.SelectedCampusId.Returns("ICTU");
        _renderer = Substitute.For<IComparisonImageRenderer>();
        _fileService = Substitute.For<IComparisonExportFileService>();
        _shareService = Substitute.For<IShareService>();
        _deviceActions = Substitute.For<IDeviceActions>();

        _sut = new ComparePageModel(
            _gateway,
            _trayService,
            _navigation,
            _campusSelection,
            _renderer,
            _fileService,
            _shareService,
            _deviceActions,
            localNow: () => new DateTime(2026, 12, 2, 10, 0, 0));
    }

    [TearDown]
    public void TearDown() => AppResources.Culture = CultureInfo.GetCultureInfo("en-US");

    private static ComparisonDto SampleComparison(params string[] ids) =>
        SampleComparisonWithValueMetrics(firstRoomValueMetrics: null, ids: ids);

    private static ComparisonDto SampleComparisonWithValueMetrics(
        CompareRoomValueMetricsDto? firstRoomValueMetrics,
        params string[] ids) => new(
        "ICTU",
        ids.Select((id, idx) => new CompareRoomDto(
            id, $"Room {idx + 1}", null, ListingStatus.Available,
            1_800_000 + idx * 300_000, 1_800_000, 20 + idx * 4, RoomType.BoardingRoom,
            0.8 + idx * 0.5, [Amenity.Wifi], 3 + idx, true, 2_300_000 + idx * 300_000,
            idx == 0 ? firstRoomValueMetrics : null)).ToList());

    [Test]
    public async Task InitializeAsync_WithOneRoomInTray_ShowsEmptyStateWithoutCallingGateway()
    {
        await _trayService.ToggleAsync("r1", "Only Room");

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
            Assert.That(_sut.Columns, Is.Empty);
            Assert.That(_sut.TrayItems, Has.Count.EqualTo(1));
        });
        await _gateway.DidNotReceiveWithAnyArgs().CompareRoomsAsync(default!, default, default);
    }

    [Test]
    public async Task InitializeAsync_WithTwoRooms_LoadsComparisonTableAndContentState()
    {
        await _trayService.ToggleAsync("r1", "Room 1");
        await _trayService.ToggleAsync("r2", "Room 2");
        _gateway.CompareRoomsAsync(
                Arg.Is<IReadOnlyList<string>>(ids => ids.SequenceEqual(new[] { "r1", "r2" })),
                "ICTU",
                Arg.Any<CancellationToken>())
            .Returns(SampleComparison("r1", "r2"));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.Columns.Select(c => c.RoomId), Is.EqualTo(new[] { "r1", "r2" }));
            Assert.That(_sut.Rows, Is.Not.Empty);
            Assert.That(_sut.CurrentTable, Is.Not.Null);
        });
    }

    [Test]
    public async Task RemoveRoomCommand_FromThreeToTwoReloads_FromTwoToOneShowsEmpty()
    {
        await _trayService.ToggleAsync("r1", "Room 1");
        await _trayService.ToggleAsync("r2", "Room 2");
        await _trayService.ToggleAsync("r3", "Room 3");
        _gateway.CompareRoomsAsync(
                Arg.Is<IReadOnlyList<string>>(ids => ids.Count == 3),
                "ICTU",
                Arg.Any<CancellationToken>())
            .Returns(SampleComparison("r1", "r2", "r3"));
        _gateway.CompareRoomsAsync(
                Arg.Is<IReadOnlyList<string>>(ids => ids.SequenceEqual(new[] { "r1", "r3" })),
                "ICTU",
                Arg.Any<CancellationToken>())
            .Returns(SampleComparison("r1", "r3"));

        await _sut.InitializeAsync();
        await _sut.RemoveRoomCommand.ExecuteAsync("r2");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.Columns.Select(c => c.RoomId), Is.EqualTo(new[] { "r1", "r3" }));
        });

        await _sut.RemoveRoomCommand.ExecuteAsync("r1");

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Empty));
            Assert.That(_sut.Columns, Is.Empty);
            Assert.That(_sut.TrayItems.Select(i => i.RoomId), Is.EqualTo(new[] { "r3" }));
        });
    }

    [Test]
    public async Task InitializeAsync_WhenGatewayReturns404RoomNotFound_SetsNotFoundErrorAndClearTrayNavigates()
    {
        await _trayService.ToggleAsync("r1", "Room 1");
        await _trayService.ToggleAsync("deleted", "Deleted Room");
        _gateway.CompareRoomsAsync(Arg.Any<IReadOnlyList<string>>(), "ICTU", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Not found", HttpStatusCode.NotFound, ProblemCodes.RoomNotFound));

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Error));
            Assert.That(_sut.IsNotFoundError, Is.True);
        });

        await _sut.ClearTrayAndBrowseCommand.ExecuteAsync(null);

        Assert.That(_trayService.Count, Is.Zero);
        await _navigation.Received(1).GoToTabAsync(AppRoutes.Explore);
    }

    [Test]
    public async Task ShareAsImageCommand_RendersPngSavesFileAndOpensOsShareSheet()
    {
        await _trayService.ToggleAsync("r1", "Room 1");
        await _trayService.ToggleAsync("r2", "Room 2");
        _gateway.CompareRoomsAsync(Arg.Any<IReadOnlyList<string>>(), "ICTU", Arg.Any<CancellationToken>())
            .Returns(SampleComparison("r1", "r2"));
        var fakePng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        _renderer.RenderPngAsync(Arg.Any<ComparisonExportDocument>(), Arg.Any<CancellationToken>())
            .Returns(fakePng);
        _fileService.SavePngAsync(fakePng, Arg.Any<CancellationToken>())
            .Returns("/cache/compare-exports/room-comparison.png");

        await _sut.InitializeAsync();
        await _sut.ShareAsImageCommand.ExecuteAsync(null);

        await _renderer.Received(1).RenderPngAsync(
            Arg.Is<ComparisonExportDocument>(d => d.AppName == "RoomToRentRadar" && d.Table.Columns.Count == 2),
            Arg.Any<CancellationToken>());
        await _fileService.Received(1).SavePngAsync(fakePng, Arg.Any<CancellationToken>());
        await _shareService.Received(1).ShareFileAsync(
            Arg.Any<string>(),
            "/cache/compare-exports/room-comparison.png",
            "image/png");
        Assert.That(_sut.IsSharing, Is.False);
    }

    [Test]
    public async Task ShareAsImageCommand_WhenRendererFails_ShowsErrorToastAndResetsSharingFlag()
    {
        await _trayService.ToggleAsync("r1", "Room 1");
        await _trayService.ToggleAsync("r2", "Room 2");
        _gateway.CompareRoomsAsync(Arg.Any<IReadOnlyList<string>>(), "ICTU", Arg.Any<CancellationToken>())
            .Returns(SampleComparison("r1", "r2"));
        _renderer.RenderPngAsync(Arg.Any<ComparisonExportDocument>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Skia failure"));

        await _sut.InitializeAsync();
        await _sut.ShareAsImageCommand.ExecuteAsync(null);

        Assert.That(_sut.IsSharing, Is.False);
        await _deviceActions.Received(1).DisplayToastAsync(Arg.Is<string>(m => !string.IsNullOrWhiteSpace(m)));
        await _shareService.DidNotReceiveWithAnyArgs().ShareFileAsync(default!, default!, default!);
    }

    [Test]
    public async Task LanguageSwitch_ToVietnamese_RebuildsLabelsAndTableRowsLive()
    {
        await _trayService.ToggleAsync("r1", "Room 1");
        await _trayService.ToggleAsync("r2", "Room 2");
        _gateway.CompareRoomsAsync(Arg.Any<IReadOnlyList<string>>(), "ICTU", Arg.Any<CancellationToken>())
            .Returns(SampleComparison("r1", "r2"));

        await _sut.InitializeAsync();
        Assert.That(_sut.PageTitleText, Is.EqualTo("Compare rooms"));

        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("vi-VN"));
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(_sut.PageTitleText, Is.EqualTo("So sánh phòng"));
                Assert.That(_sut.ShareButtonText, Is.EqualTo("Chia sẻ dạng ảnh"));
                Assert.That(_sut.Rows.First(r => r.Kind == ComparisonRowKind.Rent).Label, Is.EqualTo("Tiền thuê/tháng"));
                Assert.That(_sut.Rows.First(r => r.Kind == ComparisonRowKind.Rent).Cells[0].BestValueBadgeText, Is.EqualTo("Tốt nhất"));
            });
        }
        finally
        {
            LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
        }
    }

    [Test]
    public async Task InitializeAndShare_WithMixedNullValueMetrics_LoadsContentSwitchesLanguageAndShares()
    {
        // BR-CPR-04 client null-compatibility: one room carries a populated value-metrics block, the other
        // has ValueMetrics = null; build, language switch and PNG share must all succeed untouched.
        await _trayService.ToggleAsync("r1", "Room 1");
        await _trayService.ToggleAsync("r2", "Room 2");

        var populatedMetrics = CompareOracle.CalculateValueMetrics(
            monthlyRentVnd: 2_100_000,
            depositVnd: 1_800_000,
            areaM2: 24.0,
            electricityPriceVndPerKwh: 3_500,
            waterPriceVnd: 50_000,
            waterPriceUnit: WaterPriceUnit.PerPerson,
            internetFeeVnd: 100_000,
            parkingFeeVnd: 50_000,
            otherFeesNote: null);

        _gateway.CompareRoomsAsync(Arg.Any<IReadOnlyList<string>>(), "ICTU", Arg.Any<CancellationToken>())
            .Returns(SampleComparisonWithValueMetrics(populatedMetrics, "r1", "r2"));

        var fakePng = PngTestData.CreateValidPng(2, 1);
        _renderer.RenderPngAsync(Arg.Any<ComparisonExportDocument>(), Arg.Any<CancellationToken>())
            .Returns(fakePng);
        _fileService.SavePngAsync(fakePng, Arg.Any<CancellationToken>())
            .Returns("/cache/compare-exports/mixed-metrics.png");

        await _sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sut.State, Is.EqualTo(ViewState.Content));
            Assert.That(_sut.Columns.Select(c => c.RoomId), Is.EqualTo(new[] { "r1", "r2" }));
            Assert.That(_sut.Rows, Is.Not.Empty);
        });

        LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("vi-VN"));
        try
        {
            Assert.That(_sut.PageTitleText, Is.EqualTo("So sánh phòng"));
        }
        finally
        {
            LocalizedStrings.Instance.SetCulture(CultureInfo.GetCultureInfo("en-US"));
        }

        await _sut.ShareAsImageCommand.ExecuteAsync(null);

        await _renderer.Received(1).RenderPngAsync(
            Arg.Is<ComparisonExportDocument>(d => d.Table.Columns.Count == 2),
            Arg.Any<CancellationToken>());
        await _fileService.Received(1).SavePngAsync(fakePng, Arg.Any<CancellationToken>());
        await _shareService.Received(1).ShareFileAsync(
            Arg.Any<string>(),
            "/cache/compare-exports/mixed-metrics.png",
            "image/png");
        Assert.That(_sut.IsSharing, Is.False);
    }

    private sealed class InMemoryStore : ICompareTrayStore
    {
        private List<CompareTrayItem> _items = [];

        public Task<IReadOnlyList<CompareTrayItem>> LoadAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CompareTrayItem>>(_items.ToList());

        public Task SaveAsync(IReadOnlyList<CompareTrayItem> items, CancellationToken ct = default)
        {
            _items = items.ToList();
            return Task.CompletedTask;
        }
    }
}
