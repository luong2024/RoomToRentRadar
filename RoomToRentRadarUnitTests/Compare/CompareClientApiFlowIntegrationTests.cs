using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Client.Adapters;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.DeviceAdapters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Compare.Core;
using RoomToRentRadar.Services.Device.Core;
using RoomToRentRadar.Services.Maps.Core;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Search.Core;
using RoomToRentRadarUnitTests.Compare.Fixtures;
using SkiaSharp;

namespace RoomToRentRadarUnitTests.Compare;

/// <summary>
/// US10 / T10.2 (Group 7) — Full real Client-to-API integration flows (no mocked gateway):
/// wires <see cref="CompareTrayService"/>, <see cref="CompareTrayInteractionHelper"/>,
/// <see cref="ComparePageModel"/>, <see cref="ComparisonTableBuilder"/>, and real <c>HttpRoomGateway</c>
/// (<see cref="IRoomComparisonGateway"/>) to the live ASP.NET Core API and SQLite database seeded by
/// <see cref="CompareDatasetSeeder"/>, cross-checked against <see cref="CompareOracle"/> and real RFC 2083 PNG exports.
/// </summary>
[TestFixture]
public class CompareClientApiFlowIntegrationTests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private CompareTestFactory _factory = null!;
    private ServiceProvider _provider = null!;
    private IRoomComparisonGateway _realGateway = null!;
    private IReadOnlyList<CompareSeedRoom> _dataset = null!;
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(En);
        _tempDir = Path.Combine(Path.GetTempPath(), $"rtrr-compare-flow-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);

        _dataset = CompareDatasetSeeder.CreateDataset();
        _factory = new CompareTestFactory();
        _factory.Seed(_dataset);

        var services = new ServiceCollection();
        services.AddSingleton<ISessionStore>(new InMemorySessionStore());
        services.ConfigureHttpClientDefaults(builder =>
            builder.ConfigurePrimaryHttpMessageHandler(() => _factory.WebApp.Server.CreateHandler()));
        services.AddClientAdapters(new ApiOptions { BaseUrl = new Uri("http://localhost") });
        _provider = services.BuildServiceProvider();
        _realGateway = _provider.GetRequiredService<IRoomComparisonGateway>();
    }

    [TearDown]
    public void TearDown()
    {
        LocalizedStrings.Instance.SetCulture(En);
        _provider.Dispose();
        _factory.Dispose();
        SqliteConnection.ClearAllPools();

        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
                // Best effort cleanup for temp SQLite / PNG files.
            }
        }
    }

    private (ComparePageModel PageModel, IComparisonImageRenderer Renderer, IShareService ShareService, INavigationService Navigation, IDeviceActions DeviceActions) CreatePageModel(
        ICompareTrayService trayService,
        ISearchCriteriaStore? criteriaStore = null,
        string selectedCampusId = "ICTU",
        IComparisonImageRenderer? renderer = null)
    {
        var navigation = Substitute.For<INavigationService>();
        var campusSelection = Substitute.For<ICampusSelectionService>();
        campusSelection.SelectedCampusId.Returns(selectedCampusId);
        var resolvedRenderer = renderer ?? CreateStubRenderer();
        var fileService = new CompareShareAsImagePipelineTests.TempDiskExportFileService(Path.Combine(_tempDir, "exports"));
        var shareService = Substitute.For<IShareService>();
        var deviceActions = Substitute.For<IDeviceActions>();

        var pageModel = new ComparePageModel(
            _realGateway,
            trayService,
            navigation,
            campusSelection,
            resolvedRenderer,
            fileService,
            shareService,
            deviceActions,
            criteriaStore,
            localNow: () => new DateTime(2026, 12, 2, 14, 0, 0));

        return (pageModel, resolvedRenderer, shareService, navigation, deviceActions);
    }

    private static IComparisonImageRenderer CreateStubRenderer()
    {
        var renderer = Substitute.For<IComparisonImageRenderer>();
        renderer.RenderPngAsync(Arg.Any<ComparisonExportDocument>(), Arg.Any<CancellationToken>())
            .Returns(_ => PngTestData.CreateValidPng(1080, 1420));
        return renderer;
    }

    [Test]
    public async Task Flow01_GuestSelectsThreeRooms_LoadsRealApiMatchesOracleAndSharesValidPng()
    {
        // US10 AC1, AC2, AC3 end-to-end against real SQLite + real API + real PNG disk export.
        var tray = new CompareTrayService(new SqliteFileCompareTrayStore(Path.Combine(_tempDir, "tray-1.db3")));
        await tray.ToggleAsync(CompareDatasetSeeder.CheapSmallId, "Cheap Small");
        await tray.ToggleAsync(CompareDatasetSeeder.MidBalancedId, "Mid Balanced");
        await tray.ToggleAsync(CompareDatasetSeeder.BigSafeId, "Big Safe");

        var (pageModel, _, shareService, _, _) = CreatePageModel(tray);
        string? exportedPngPath = null;
        shareService.ShareFileAsync(Arg.Any<string>(), Arg.Do<string>(p => exportedPngPath = p), "image/png")
            .Returns(Task.CompletedTask);

        await pageModel.InitializeAsync();

        var ictu = CompareDatasetSeeder.Campus("ICTU");
        var expectedDtos = new[]
        {
            CompareDatasetSeeder.ToExpectedCompareDto(_dataset.Single(r => r.Id == CompareDatasetSeeder.CheapSmallId), ictu),
            CompareDatasetSeeder.ToExpectedCompareDto(_dataset.Single(r => r.Id == CompareDatasetSeeder.MidBalancedId), ictu),
            CompareDatasetSeeder.ToExpectedCompareDto(_dataset.Single(r => r.Id == CompareDatasetSeeder.BigSafeId), ictu)
        };
        var oracleBest = CompareOracle.EvaluateBestValue(expectedDtos);

        Assert.Multiple(() =>
        {
            Assert.That(pageModel.State, Is.EqualTo(ViewState.Content));
            Assert.That(pageModel.CanShare, Is.True);
            Assert.That(pageModel.Columns.Select(c => c.RoomId), Is.EqualTo(expectedDtos.Select(d => d.Id)));
            Assert.That(BestColumns(pageModel, ComparisonRowKind.Rent), Is.EquivalentTo(oracleBest.WinningColumns(CompareBestValueRow.MonthlyRent)));
            Assert.That(BestColumns(pageModel, ComparisonRowKind.Deposit), Is.EquivalentTo(oracleBest.WinningColumns(CompareBestValueRow.Deposit)));
            Assert.That(BestColumns(pageModel, ComparisonRowKind.Area), Is.EquivalentTo(oracleBest.WinningColumns(CompareBestValueRow.Area)));
            Assert.That(BestColumns(pageModel, ComparisonRowKind.Distance), Is.EquivalentTo(oracleBest.WinningColumns(CompareBestValueRow.Distance)));
            Assert.That(BestColumns(pageModel, ComparisonRowKind.SafetyScore), Is.EquivalentTo(oracleBest.WinningColumns(CompareBestValueRow.SafetyScore)));
            Assert.That(BestColumns(pageModel, ComparisonRowKind.EstimatedMonthlyCost), Is.EquivalentTo(oracleBest.WinningColumns(CompareBestValueRow.EstimatedMonthlyTotal)));
        });

        await pageModel.ShareAsImageCommand.ExecuteAsync(null);

        Assert.That(exportedPngPath, Is.Not.Null);
        var pngResult = PngTestData.InspectFile(exportedPngPath!);
        Assert.Multiple(() =>
        {
            Assert.That(pngResult.IsValid, Is.True, pngResult.FailureReason);
            Assert.That(pngResult.Width, Is.EqualTo(1080));
            Assert.That(pngResult.Height, Is.EqualTo(1420));
        });
        await shareService.Received(1).ShareFileAsync(Arg.Any<string>(), exportedPngPath!, "image/png");
    }

    [Test]
    public async Task Flow02_FourthRoomReplacesSlot_ReloadsRealApiWithPartialTieAndVerifiedSafetyWinner()
    {
        // US10 AC1 + UC-13 A1 + BR-CPR-02 partial tie + BR-LST-08 verified-only safety winner.
        var tray = new CompareTrayService(new SqliteFileCompareTrayStore(Path.Combine(_tempDir, "tray-2.db3")));
        await tray.ToggleAsync(CompareDatasetSeeder.CheapSmallId, "Cheap Small");
        await tray.ToggleAsync(CompareDatasetSeeder.MidBalancedId, "Mid Balanced");
        await tray.ToggleAsync(CompareDatasetSeeder.BigSafeId, "Big Safe");

        var promptActions = Substitute.For<IDeviceActions>();
        promptActions.DisplayActionSheetAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string[]>())
            .Returns("Cheap Small");

        var outcome = await CompareTrayInteractionHelper.ToggleWithReplacePromptAsync(
            tray, promptActions, CompareDatasetSeeder.TieRentId, "Tie Rent");

        Assert.That(outcome, Is.EqualTo(CompareAddOutcome.Replaced));

        var (pageModel, _, _, _, _) = CreatePageModel(tray);
        await pageModel.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(pageModel.State, Is.EqualTo(ViewState.Content));
            Assert.That(pageModel.Columns.Select(c => c.RoomId), Is.EqualTo(new[]
            {
                CompareDatasetSeeder.TieRentId,
                CompareDatasetSeeder.MidBalancedId,
                CompareDatasetSeeder.BigSafeId
            }));
            // TieRent (2.5M) & MidBalanced (2.5M) tie for lowest Rent & Deposit -> both highlighted.
            Assert.That(BestColumns(pageModel, ComparisonRowKind.Rent), Is.EquivalentTo(new[] { 0, 1 }));
            Assert.That(BestColumns(pageModel, ComparisonRowKind.Deposit), Is.EquivalentTo(new[] { 0, 1 }));
            // BigSafe (5/5 verified) wins SafetyScore; TieRent is unverified (3/5) and never beats verified rooms.
            Assert.That(BestColumns(pageModel, ComparisonRowKind.SafetyScore), Is.EquivalentTo(new[] { 2 }));
        });
    }

    [Test]
    public async Task Flow03_SwitchingCampusFromIctuToTnue_FlipsDistanceBestValueAgainstRealApi()
    {
        // BR-CMP-01..03: MidBalanced is 0.8 km from ICTU, BigSafe is 0.2 km from TNUE.
        var tray = new CompareTrayService(new SqliteFileCompareTrayStore(Path.Combine(_tempDir, "tray-3.db3")));
        await tray.ToggleAsync(CompareDatasetSeeder.MidBalancedId, "Mid Balanced");
        await tray.ToggleAsync(CompareDatasetSeeder.BigSafeId, "Big Safe");

        var criteriaStore = new SearchCriteriaStore();
        criteriaStore.SetCampus("ICTU", "ICTU");

        var (pageModel, _, _, _, _) = CreatePageModel(tray, criteriaStore);
        await pageModel.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(pageModel.CampusName, Is.EqualTo("ICTU"));
            Assert.That(BestColumns(pageModel, ComparisonRowKind.Distance), Is.EquivalentTo(new[] { 0 }));
        });

        // Switch campus to TNUE and reload against real API.
        criteriaStore.SetCampus("TNUE", "TNUE");
        await pageModel.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(pageModel.CampusName, Is.EqualTo("TNUE"));
            Assert.That(BestColumns(pageModel, ComparisonRowKind.Distance), Is.EquivalentTo(new[] { 1 }));
        });
    }

    [Test]
    public async Task Flow04_ServerRoomBecomesRentedThenSuspended_HandlesUnavailableAnd404Recovery()
    {
        // UC-13 A2 (Rented stays shown & loses Best Value) -> BR-LST-04a (Suspended returns 404 -> NotFound state -> ClearTrayAndBrowse).
        var tray = new CompareTrayService(new SqliteFileCompareTrayStore(Path.Combine(_tempDir, "tray-4.db3")));
        await tray.ToggleAsync(CompareDatasetSeeder.CheapSmallId, "Cheap Small");
        await tray.ToggleAsync(CompareDatasetSeeder.MidBalancedId, "Mid Balanced");
        await tray.ToggleAsync(CompareDatasetSeeder.BigSafeId, "Big Safe");

        var (pageModel, _, _, navigation, _) = CreatePageModel(tray);

        // Transition CheapSmall (1.8M) -> Rented on live SQLite DB.
        _factory.UpdateRoomStatus(CompareDatasetSeeder.CheapSmallId, ListingStatus.Rented);
        await pageModel.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(pageModel.State, Is.EqualTo(ViewState.Content));
            Assert.That(pageModel.Columns[0].IsUnavailable, Is.True);
            Assert.That(pageModel.Columns[0].StatusBadgeText, Is.EqualTo("No longer available"));
            // CheapSmall (Rented, 1.8M) must NOT win Rent; MidBalanced (Available, 2.5M) beats BigSafe (3.8M).
            Assert.That(BestColumns(pageModel, ComparisonRowKind.Rent), Is.EquivalentTo(new[] { 1 }));
        });

        // Transition CheapSmall -> Suspended on live SQLite DB -> real API returns 404 ROOM_NOT_FOUND.
        _factory.UpdateRoomStatus(CompareDatasetSeeder.CheapSmallId, ListingStatus.Suspended);
        await pageModel.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(pageModel.State, Is.EqualTo(ViewState.Error));
            Assert.That(pageModel.IsNotFoundError, Is.True);
            Assert.That(pageModel.CanShare, Is.False);
        });

        await pageModel.ClearTrayAndBrowseCommand.ExecuteAsync(null);
        Assert.That(tray.Count, Is.Zero);
        await navigation.Received(1).GoToTabAsync(AppRoutes.Explore);
    }

    [Test]
    public async Task Flow05_RemoveColumnsFromThreeToTwoToOne_RecomputesBestValueAndEntersEmptyState()
    {
        // SCR-CMP-01: Remove 1 of 3 reloads real API with 2 rooms; remove 1 of 2 enters Empty & disables Share.
        var tray = new CompareTrayService(new SqliteFileCompareTrayStore(Path.Combine(_tempDir, "tray-5.db3")));
        await tray.ToggleAsync(CompareDatasetSeeder.CheapSmallId, "Cheap Small");
        await tray.ToggleAsync(CompareDatasetSeeder.MidBalancedId, "Mid Balanced");
        await tray.ToggleAsync(CompareDatasetSeeder.BigSafeId, "Big Safe");

        var (pageModel, _, _, _, _) = CreatePageModel(tray);
        await pageModel.InitializeAsync();

        await pageModel.RemoveRoomCommand.ExecuteAsync(CompareDatasetSeeder.CheapSmallId);
        Assert.Multiple(() =>
        {
            Assert.That(pageModel.State, Is.EqualTo(ViewState.Content));
            Assert.That(pageModel.Columns.Select(c => c.RoomId), Is.EqualTo(new[]
            {
                CompareDatasetSeeder.MidBalancedId,
                CompareDatasetSeeder.BigSafeId
            }));
            Assert.That(BestColumns(pageModel, ComparisonRowKind.Rent), Is.EquivalentTo(new[] { 0 }));
            Assert.That(BestColumns(pageModel, ComparisonRowKind.Area), Is.EquivalentTo(new[] { 1 }));
        });

        await pageModel.RemoveRoomCommand.ExecuteAsync(CompareDatasetSeeder.BigSafeId);
        Assert.Multiple(() =>
        {
            Assert.That(pageModel.State, Is.EqualTo(ViewState.Empty));
            Assert.That(pageModel.Columns, Is.Empty);
            Assert.That(pageModel.HasSingleTrayItem, Is.True);
            Assert.That(pageModel.CanShare, Is.False);
        });
    }

    [Test]
    public async Task Flow06_LanguageSwitchEnToViWithLiveApiData_UpdatesTableAndExportDocument()
    {
        // US15: switching language live re-formats API-loaded cells and Vietnamese share document.
        var tray = new CompareTrayService(new SqliteFileCompareTrayStore(Path.Combine(_tempDir, "tray-6.db3")));
        await tray.ToggleAsync(CompareDatasetSeeder.CheapSmallId, "Cheap Small");
        await tray.ToggleAsync(CompareDatasetSeeder.MidBalancedId, "Mid Balanced");

        var (pageModel, renderer, _, _, _) = CreatePageModel(tray);
        ComparisonExportDocument? exportedViDoc = null;
        renderer.RenderPngAsync(Arg.Do<ComparisonExportDocument>(d => exportedViDoc = d), Arg.Any<CancellationToken>())
            .Returns(PngTestData.CreateValidPng(64, 64));

        await pageModel.InitializeAsync();
        LocalizedStrings.Instance.SetCulture(Vi);
        await pageModel.ShareAsImageCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(pageModel.PageTitleText, Is.EqualTo("So sánh phòng"));
            Assert.That(pageModel.Rows.Single(r => r.Kind == ComparisonRowKind.Rent).Cells[0].DisplayText, Is.EqualTo("1,8 tr/tháng"));
            Assert.That(pageModel.Rows.Single(r => r.Kind == ComparisonRowKind.Distance).Cells[1].DisplayText, Is.EqualTo("0,8 km"));
            Assert.That(exportedViDoc, Is.Not.Null);
            Assert.That(exportedViDoc!.Title, Is.EqualTo("So sánh phòng"));
            Assert.That(exportedViDoc.SubtitleCampusAndDate, Does.Contain("02/12/2026"));
            Assert.That(exportedViDoc.BestValueBadgeText, Is.EqualTo("Tốt nhất"));
        });
    }

    [Test]
    public async Task Flow07_SqliteCompareTrayPersistenceAcrossRestart_RestoresItemsAndLoadsRealApi()
    {
        // BR-CPR-01 / docs/erd.md §5: CompareTray stored in real SQLite survives full service restart.
        var dbPath = Path.Combine(_tempDir, "tray-restart.db3");
        var clock = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var firstService = new CompareTrayService(new SqliteFileCompareTrayStore(dbPath), () =>
        {
            var current = clock;
            clock = clock.AddMinutes(1);
            return current;
        });

        await firstService.ToggleAsync(CompareDatasetSeeder.MidBalancedId, "Mid Balanced");
        await firstService.ToggleAsync(CompareDatasetSeeder.BigSafeId, "Big Safe");

        // Simulate app restart with fresh CompareTrayService pointing to the same SQLite DB file.
        var restartedService = new CompareTrayService(new SqliteFileCompareTrayStore(dbPath));
        var (pageModel, _, _, _, _) = CreatePageModel(restartedService);

        await pageModel.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(restartedService.Items.Select(i => i.RoomId), Is.EqualTo(new[]
            {
                CompareDatasetSeeder.MidBalancedId,
                CompareDatasetSeeder.BigSafeId
            }));
            Assert.That(pageModel.State, Is.EqualTo(ViewState.Content));
            Assert.That(pageModel.Columns.Select(c => c.RoomId), Is.EqualTo(new[]
            {
                CompareDatasetSeeder.MidBalancedId,
                CompareDatasetSeeder.BigSafeId
            }));
        });
    }

    [Test]
    public async Task Flow08_RealSkiaRenderer_LiveApiTableExportsDecodablePngToDisk()
    {
        // US10 AC3 / UC-14 / BR-CPR-03: real API + real SQLite + real Skia renderer -> decodable PNG on disk.
        var tray = new CompareTrayService(new SqliteFileCompareTrayStore(Path.Combine(_tempDir, "tray-8.db3")));
        await tray.ToggleAsync(CompareDatasetSeeder.CheapSmallId, "Cheap Small");
        await tray.ToggleAsync(CompareDatasetSeeder.MidBalancedId, "Mid Balanced");
        await tray.ToggleAsync(CompareDatasetSeeder.BigSafeId, "Big Safe");

        var (pageModel, _, shareService, _, _) = CreatePageModel(tray, renderer: new SkiaComparisonImageRenderer());
        string? exportedPngPath = null;
        shareService.ShareFileAsync(Arg.Any<string>(), Arg.Do<string>(p => exportedPngPath = p), "image/png")
            .Returns(Task.CompletedTask);

        await pageModel.InitializeAsync();

        Assert.That(pageModel.State, Is.EqualTo(ViewState.Content));
        Assert.That(pageModel.CurrentTable, Is.Not.Null);

        await pageModel.ShareAsImageCommand.ExecuteAsync(null);

        Assert.That(exportedPngPath, Is.Not.Null.And.Not.Empty);
        Assert.That(File.Exists(exportedPngPath!), Is.True);
        Assert.That(new FileInfo(exportedPngPath!).Length, Is.GreaterThan(1000), "A real rendered PNG is multi-KB.");

        var inspection = PngTestData.InspectFile(exportedPngPath!);
        var minimumExpectedHeight = CompareShareAsImagePipelineTests.ExpectedMinimumCanvasHeight(pageModel.CurrentTable!);
        using var bitmap = SKBitmap.Decode(File.ReadAllBytes(exportedPngPath!));

        Assert.Multiple(() =>
        {
            Assert.That(inspection.IsValid, Is.True, inspection.FailureReason);
            Assert.That(inspection.Width, Is.EqualTo(1080));
            Assert.That(inspection.Height, Is.GreaterThanOrEqualTo(minimumExpectedHeight));
            Assert.That(bitmap, Is.Not.Null, "The shared export must decode with SkiaSharp.");
            Assert.That(bitmap!.Width, Is.EqualTo(1080));
            Assert.That(bitmap.Height, Is.EqualTo(inspection.Height));
            Assert.That(bitmap.GetPixel(900, 80), Is.EqualTo(SKColor.Parse("#163A5F")), "Real brand header fill at (900,80).");
            Assert.That(bitmap.GetPixel(900, bitmap.Height - 50), Is.EqualTo(SKColor.Parse("#F8FAFC")), "Real footer band at bottom.");
            Assert.That(pageModel.IsSharing, Is.False);
        });

        await shareService.Received(1).ShareFileAsync(Arg.Any<string>(), exportedPngPath!, "image/png");
    }

    private static int[] BestColumns(ComparePageModel pageModel, ComparisonRowKind kind) =>
        pageModel.Rows
            .Single(r => r.Kind == kind)
            .Cells
            .Select((cell, index) => (cell, index))
            .Where(x => x.cell.IsBestValue)
            .Select(x => x.index)
            .ToArray();

    /// <summary>
    /// On-device SQLite <see cref="ICompareTrayStore"/> using the exact <c>CompareTray</c> schema from
    /// <c>SqliteCompareTrayStore</c> (<c>docs/erd.md</c> §5), runnable on <c>net10.0</c> without MAUI FileSystem.
    /// </summary>
    private sealed class SqliteFileCompareTrayStore(string dbPath) : ICompareTrayStore
    {
        private readonly string _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();

        public async Task<IReadOnlyList<CompareTrayItem>> LoadAsync(CancellationToken ct = default)
        {
            await EnsureSchemaAsync(ct).ConfigureAwait(false);
            await using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync(ct).ConfigureAwait(false);

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT RoomId, Title, AddedAtUtc FROM CompareTray ORDER BY AddedAtUtc ASC, RoomId ASC LIMIT 3;";
            var items = new List<CompareTrayItem>(ICompareTrayService.MaxItems);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var addedUtc = DateTime.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
                items.Add(new CompareTrayItem(reader.GetString(0), reader.GetString(1), addedUtc));
            }

            return items;
        }

        public async Task SaveAsync(IReadOnlyList<CompareTrayItem> items, CancellationToken ct = default)
        {
            await EnsureSchemaAsync(ct).ConfigureAwait(false);
            await using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync(ct).ConfigureAwait(false);

            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using (var del = conn.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM CompareTray;";
                await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await using (var ins = conn.CreateCommand())
            {
                ins.Transaction = tx;
                ins.CommandText = "INSERT INTO CompareTray (RoomId, Title, AddedAtUtc) VALUES (@roomId, @title, @addedAtUtc);";
                var roomIdParam = ins.Parameters.Add("@roomId", SqliteType.Text);
                var titleParam = ins.Parameters.Add("@title", SqliteType.Text);
                var addedParam = ins.Parameters.Add("@addedAtUtc", SqliteType.Text);

                foreach (var item in items.Take(ICompareTrayService.MaxItems))
                {
                    roomIdParam.Value = item.RoomId;
                    titleParam.Value = item.Title;
                    addedParam.Value = item.AddedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
                    await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
        }

        private async Task EnsureSchemaAsync(CancellationToken ct)
        {
            await using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS CompareTray (
                    RoomId     TEXT PRIMARY KEY,
                    Title      TEXT NOT NULL,
                    AddedAtUtc TEXT NOT NULL
                );
                """;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }
}
