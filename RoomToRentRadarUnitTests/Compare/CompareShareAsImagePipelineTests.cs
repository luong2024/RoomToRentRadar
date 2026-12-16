using System.Globalization;
using System.Net;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions.Rooms;
using RoomToRentRadar.DeviceAdapters;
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
using SkiaSharp;

namespace RoomToRentRadarUnitTests.Compare;

/// <summary>
/// US10 / T10.2 (Group 6 — AC3 / UC-14 / BR-CPR-03) — End-to-end Share-as-Image pipeline tests:
/// real RFC 2083 PNG binary verification on disk (magic bytes, IHDR dimensions, IDAT, IEND, CRC-32),
/// EN/VI app name &amp; date metadata, precondition guards, double-tap re-entrancy protection, cancellation,
/// IO/OS share error recovery, and stale export file cleanup.
/// </summary>
[TestFixture]
public class CompareShareAsImagePipelineTests
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private string _exportTempDir = null!;
    private TempDiskExportFileService _fileService = null!;
    private IRoomComparisonGateway _gateway = null!;
    private InMemoryTrayStore _trayStore = null!;
    private CompareTrayService _trayService = null!;
    private INavigationService _navigation = null!;
    private ICampusSelectionService _campusSelection = null!;
    private IComparisonImageRenderer _renderer = null!;
    private IShareService _shareService = null!;
    private IDeviceActions _deviceActions = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(En);
        _exportTempDir = Path.Combine(Path.GetTempPath(), $"rtrr-compare-export-{Guid.NewGuid():N}");
        _fileService = new TempDiskExportFileService(_exportTempDir);
        _gateway = Substitute.For<IRoomComparisonGateway>();
        _trayStore = new InMemoryTrayStore();
        _trayService = new CompareTrayService(_trayStore);
        _navigation = Substitute.For<INavigationService>();
        _campusSelection = Substitute.For<ICampusSelectionService>();
        _campusSelection.SelectedCampusId.Returns("ICTU");
        _renderer = Substitute.For<IComparisonImageRenderer>();
        _shareService = Substitute.For<IShareService>();
        _deviceActions = Substitute.For<IDeviceActions>();
    }

    [TearDown]
    public void TearDown()
    {
        LocalizedStrings.Instance.SetCulture(En);
        if (Directory.Exists(_exportTempDir))
        {
            try
            {
                Directory.Delete(_exportTempDir, recursive: true);
            }
            catch (IOException)
            {
                // Best effort cleanup for temp test folder.
            }
        }
    }

    private ComparePageModel CreatePageModel(
        IComparisonExportFileService? fileService = null,
        DateTime? fixedLocalDate = null,
        IComparisonImageRenderer? renderer = null) =>
        new(
            _gateway,
            _trayService,
            _navigation,
            _campusSelection,
            renderer ?? _renderer,
            fileService ?? _fileService,
            _shareService,
            _deviceActions,
            localNow: () => fixedLocalDate ?? new DateTime(2026, 12, 2, 10, 30, 0));

    private async Task<ComparePageModel> LoadTwoRoomTableAsync(
        IComparisonExportFileService? fileService = null,
        DateTime? fixedLocalDate = null,
        IComparisonImageRenderer? renderer = null)
    {
        await _trayService.ToggleAsync("r1", "Sunny Studio");
        await _trayService.ToggleAsync("r2", "Garden Room");
        _gateway.CompareRoomsAsync(Arg.Any<IReadOnlyList<string>>(), "ICTU", Arg.Any<CancellationToken>())
            .Returns(new ComparisonDto("ICTU",
            [
                new CompareRoomDto("r1", "Sunny Studio", null, ListingStatus.Available, 2_000_000, 2_000_000, 22, RoomType.BoardingRoom, 0.8, [Amenity.Wifi], 4, true, 2_500_000),
                new CompareRoomDto("r2", "Garden Room", null, ListingStatus.Rented, 1_500_000, 1_500_000, 18, RoomType.BoardingRoom, 1.2, [Amenity.Wifi, Amenity.AirConditioner], 3, true, 1_900_000)
            ]));

        var sut = CreatePageModel(fileService, fixedLocalDate, renderer);
        await sut.InitializeAsync();
        return sut;
    }

    [Test]
    public async Task ShareAsImage_ValidTable_WritesRfc2083PngToDiskAndOpensShareSheetWithMetadata()
    {
        // SHR-01 & SHR-02 (EN): real PNG binary on disk inspected for magic bytes, IHDR 1080x1480, IDAT, IEND, CRC-32.
        var sut = await LoadTwoRoomTableAsync(fixedLocalDate: new DateTime(2026, 12, 2, 9, 0, 0));
        ComparisonExportDocument? capturedDocument = null;
        string? sharedTitle = null;
        string? sharedPath = null;
        string? sharedContentType = null;

        var validPng = PngTestData.CreateValidPng(width: 1080, height: 1480);
        _renderer.RenderPngAsync(Arg.Do<ComparisonExportDocument>(doc => capturedDocument = doc), Arg.Any<CancellationToken>())
            .Returns(validPng);
        _shareService.ShareFileAsync(
                Arg.Do<string>(t => sharedTitle = t),
                Arg.Do<string>(p => sharedPath = p),
                Arg.Do<string>(ct => sharedContentType = ct))
            .Returns(Task.CompletedTask);

        await sut.ShareAsImageCommand.ExecuteAsync(null);

        Assert.That(sharedPath, Is.Not.Null.And.Not.Empty);
        var inspection = PngTestData.InspectFile(sharedPath!);

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsSharing, Is.False);
            Assert.That(sut.CanShare, Is.True);
            Assert.That(capturedDocument, Is.Not.Null);
            Assert.That(capturedDocument!.AppName, Is.EqualTo("RoomToRentRadar"));
            Assert.That(capturedDocument.Title, Is.EqualTo("Compare rooms"));
            Assert.That(capturedDocument.SubtitleCampusAndDate, Does.Contain("ICTU").And.Contain("2 Dec 2026"));
            Assert.That(capturedDocument.FooterText, Does.Contain("RoomToRentRadar").And.Contain("2 Dec 2026"));
            Assert.That(capturedDocument.BestValueBadgeText, Is.EqualTo("Best Value"));
            Assert.That(capturedDocument.UnavailableBadgeText, Is.EqualTo("No longer available"));
            Assert.That(sharedTitle, Is.EqualTo(AppResources.GetString("Compare_ShareSheetTitle", En)));
            Assert.That(sharedContentType, Is.EqualTo("image/png"));
            Assert.That(Path.GetExtension(sharedPath!), Is.EqualTo(".png"));
            Assert.That(inspection.IsValid, Is.True, inspection.FailureReason);
            Assert.That(inspection.Width, Is.EqualTo(1080));
            Assert.That(inspection.Height, Is.EqualTo(1480));
            Assert.That(inspection.HasIdat, Is.True);
            Assert.That(inspection.HasIend, Is.True);
        });
        await _deviceActions.DidNotReceiveWithAnyArgs().DisplayToastAsync(default!);
    }

    [Test]
    public async Task ShareAsImage_RealSkiaRenderer_SavesDecodablePngAndSharesDocumentMatchingCurrentTable()
    {
        // US10 AC3 / UC-14 / BR-CPR-03: the page model drives the real Skia renderer end-to-end.
        var capturing = new CapturingRenderer(new SkiaComparisonImageRenderer());
        var sut = await LoadTwoRoomTableAsync(renderer: capturing);
        string? sharedPath = null;

        _shareService.ShareFileAsync(Arg.Any<string>(), Arg.Do<string>(p => sharedPath = p), "image/png")
            .Returns(Task.CompletedTask);

        await sut.ShareAsImageCommand.ExecuteAsync(null);

        var document = capturing.Document;
        var table = sut.CurrentTable;
        Assert.That(document, Is.Not.Null, "The page model must render an export document.");
        Assert.That(table, Is.Not.Null, "The live comparison table must be available after loading.");

        // ComparisonTableModel record equality does not compare list contents, so project and compare explicitly.
        Assert.That(
            document!.Table.Columns.Select(c => c.RoomId),
            Is.EqualTo(table!.Columns.Select(c => c.RoomId)),
            "Export columns must match the live table column order and room ids.");
        Assert.That(
            document.Table.Rows.Select(r => r.Kind),
            Is.EqualTo(table.Rows.Select(r => r.Kind)),
            "Export rows must match the live table row order and kinds.");
        Assert.That(document.Table.Rows, Has.Count.EqualTo(table.Rows.Count));

        for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            Assert.That(
                ProjectCells(document.Table.Rows[rowIndex].Cells),
                Is.EqualTo(ProjectCells(table.Rows[rowIndex].Cells)),
                $"Row {rowIndex} ({table.Rows[rowIndex].Kind}) cells must match the live table.");
        }

        var minimumExpectedHeight = ExpectedMinimumCanvasHeight(document);

        Assert.That(sharedPath, Is.Not.Null.And.Not.Empty);
        Assert.That(File.Exists(sharedPath!), Is.True);
        Assert.That(Path.GetExtension(sharedPath!), Is.EqualTo(".png"));
        Assert.That(new FileInfo(sharedPath!).Length, Is.GreaterThan(1000), "A real rendered PNG is multi-KB.");

        var inspection = PngTestData.InspectFile(sharedPath!);
        using var bitmap = SKBitmap.Decode(File.ReadAllBytes(sharedPath!));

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
            Assert.That(sut.IsSharing, Is.False);
        });

        await _shareService.Received(1).ShareFileAsync(Arg.Any<string>(), sharedPath!, "image/png");
    }

    [Test]
    public async Task ShareAsImage_VietnameseCulture_FormatsAppNameDateAndShareTitleInVietnamese()
    {
        // SHR-02 (VI / US15): header/footer date uses dd/MM/yyyy and share title is Vietnamese.
        LocalizedStrings.Instance.SetCulture(Vi);
        var sut = await LoadTwoRoomTableAsync(fixedLocalDate: new DateTime(2026, 12, 2, 9, 0, 0));
        ComparisonExportDocument? capturedDocument = null;
        string? sharedTitle = null;

        _renderer.RenderPngAsync(Arg.Do<ComparisonExportDocument>(doc => capturedDocument = doc), Arg.Any<CancellationToken>())
            .Returns(PngTestData.CreateValidPng(64, 64));
        _shareService.ShareFileAsync(Arg.Do<string>(t => sharedTitle = t), Arg.Any<string>(), "image/png")
            .Returns(Task.CompletedTask);

        await sut.ShareAsImageCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(capturedDocument!.AppName, Is.EqualTo("RoomToRentRadar"));
            Assert.That(capturedDocument.Title, Is.EqualTo("So sánh phòng"));
            Assert.That(capturedDocument.SubtitleCampusAndDate, Does.Contain("ICTU").And.Contain("02/12/2026"));
            Assert.That(capturedDocument.FooterText, Does.Contain("02/12/2026"));
            Assert.That(sharedTitle, Is.EqualTo(AppResources.GetString("Compare_ShareSheetTitle", Vi)));
        });
    }

    [Test]
    public async Task ShareAsImage_EmptyOrErrorState_IsBlockedWithoutInvokingRendererOrShareSheet()
    {
        // SHR-03: precondition guard when < 2 rooms or 404 error.
        await _trayService.ToggleAsync("r1", "Only One");
        var emptyModel = CreatePageModel();
        await emptyModel.InitializeAsync();
        await emptyModel.ShareAsImageCommand.ExecuteAsync(null);

        await _trayService.ToggleAsync("missing", "Deleted Room");
        _gateway.CompareRoomsAsync(Arg.Any<IReadOnlyList<string>>(), "ICTU", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Not found", HttpStatusCode.NotFound, ProblemCodes.RoomNotFound));
        var errorModel = CreatePageModel();
        await errorModel.InitializeAsync();
        await errorModel.ShareAsImageCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(emptyModel.State, Is.EqualTo(ViewState.Empty));
            Assert.That(emptyModel.CanShare, Is.False);
            Assert.That(errorModel.State, Is.EqualTo(ViewState.Error));
            Assert.That(errorModel.CanShare, Is.False);
        });
        await _renderer.DidNotReceiveWithAnyArgs().RenderPngAsync(default!, default);
        await _shareService.DidNotReceiveWithAnyArgs().ShareFileAsync(default!, default!, default!);
    }

    [Test]
    public async Task ShareAsImage_DoubleTapWhileRenderInFlight_IgnoresSecondInvocationAndUpdatesButtonState()
    {
        // SHR-04: re-entrancy / double-tap guard.
        var sut = await LoadTwoRoomTableAsync();
        var renderGate = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        _renderer.RenderPngAsync(Arg.Any<ComparisonExportDocument>(), Arg.Any<CancellationToken>())
            .Returns(renderGate.Task);

        var firstShareTask = sut.ShareAsImageCommand.ExecuteAsync(null);

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsSharing, Is.True);
            Assert.That(sut.CanShare, Is.False);
            Assert.That(sut.ShareButtonText, Is.EqualTo(AppResources.GetString("Compare_Sharing", En)));
        });

        // Second concurrent tap while render is still running must be ignored.
        var secondShareTask = sut.ShareAsImageCommand.ExecuteAsync(null);
        await secondShareTask;

        renderGate.SetResult(PngTestData.CreateValidPng(32, 32));
        await firstShareTask;

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsSharing, Is.False);
            Assert.That(sut.CanShare, Is.True);
            Assert.That(sut.ShareButtonText, Is.EqualTo(AppResources.GetString("Compare_ShareAsImage", En)));
        });
        await _renderer.Received(1).RenderPngAsync(Arg.Any<ComparisonExportDocument>(), Arg.Any<CancellationToken>());
        await _shareService.Received(1).ShareFileAsync(Arg.Any<string>(), Arg.Any<string>(), "image/png");
    }

    [Test]
    public async Task ShareAsImage_EmptyBytesFileIoErrorOrShareSheetFailure_ShowsLocalizedToastAndResetsState()
    {
        // SHR-05 (empty payload, IO error, OS share error)
        var sut = await LoadTwoRoomTableAsync();

        // 1. Renderer returns empty byte array -> file service rejects -> error toast, no share sheet.
        _renderer.RenderPngAsync(Arg.Any<ComparisonExportDocument>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<byte>());
        await sut.ShareAsImageCommand.ExecuteAsync(null);

        Assert.That(sut.IsSharing, Is.False);
        await _shareService.DidNotReceiveWithAnyArgs().ShareFileAsync(default!, default!, default!);
        await _deviceActions.Received(1).DisplayToastAsync(AppResources.GetString("Compare_ShareFailed", En));

        // 2. File write fails with IOException -> error toast, no share sheet.
        var failingFileService = Substitute.For<IComparisonExportFileService>();
        failingFileService.SavePngAsync(Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new IOException("Disk full"));
        var sutIo = CreatePageModel(failingFileService);
        await sutIo.InitializeAsync();
        _renderer.RenderPngAsync(Arg.Any<ComparisonExportDocument>(), Arg.Any<CancellationToken>())
            .Returns(PngTestData.CreateValidPng());
        await sutIo.ShareAsImageCommand.ExecuteAsync(null);

        Assert.That(sutIo.IsSharing, Is.False);
        await _shareService.DidNotReceiveWithAnyArgs().ShareFileAsync(default!, default!, default!);
        await _deviceActions.Received(2).DisplayToastAsync(AppResources.GetString("Compare_ShareFailed", En));

        // 3. OS share sheet throws in Vietnamese culture -> Vietnamese error toast, IsSharing resets.
        LocalizedStrings.Instance.SetCulture(Vi);
        _shareService.ShareFileAsync(Arg.Any<string>(), Arg.Any<string>(), "image/png")
            .ThrowsAsync(new InvalidOperationException("No share target"));
        await sut.ShareAsImageCommand.ExecuteAsync(null);

        Assert.That(sut.IsSharing, Is.False);
        await _deviceActions.Received(1).DisplayToastAsync(AppResources.GetString("Compare_ShareFailed", Vi));
    }

    [Test]
    public async Task ShareAsImage_UserCancelsRenderOrShareSheet_ResetsStateWithoutErrorToast()
    {
        // SHR-06: OperationCanceledException is treated as benign user cancel (no error toast).
        var sut = await LoadTwoRoomTableAsync();
        _renderer.RenderPngAsync(Arg.Any<ComparisonExportDocument>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException());

        await sut.ShareAsImageCommand.ExecuteAsync(null);

        _renderer.RenderPngAsync(Arg.Any<ComparisonExportDocument>(), Arg.Any<CancellationToken>())
            .Returns(PngTestData.CreateValidPng());
        _shareService.ShareFileAsync(Arg.Any<string>(), Arg.Any<string>(), "image/png")
            .ThrowsAsync(new OperationCanceledException());

        await sut.ShareAsImageCommand.ExecuteAsync(null);

        Assert.That(sut.IsSharing, Is.False);
        await _deviceActions.DidNotReceiveWithAnyArgs().DisplayToastAsync(default!);
    }

    [Test]
    public async Task ShareAsImage_RepeatedExports_CleanUpStalePngFilesOnDisk()
    {
        // SHR-07: storage hygiene — exporting 3 times leaves only the latest PNG in the export cache folder.
        var sut = await LoadTwoRoomTableAsync();
        _renderer.RenderPngAsync(Arg.Any<ComparisonExportDocument>(), Arg.Any<CancellationToken>())
            .Returns(_ => PngTestData.CreateValidPng(16, 16));

        var sharedPaths = new List<string>();
        _shareService.ShareFileAsync(Arg.Any<string>(), Arg.Do<string>(p => sharedPaths.Add(p)), "image/png")
            .Returns(Task.CompletedTask);

        await sut.ShareAsImageCommand.ExecuteAsync(null);
        await sut.ShareAsImageCommand.ExecuteAsync(null);
        await sut.ShareAsImageCommand.ExecuteAsync(null);

        var remainingFiles = Directory.GetFiles(_exportTempDir, "room-comparison-*.png");

        Assert.Multiple(() =>
        {
            Assert.That(sharedPaths, Has.Count.EqualTo(3));
            Assert.That(remainingFiles, Has.Length.EqualTo(1));
            Assert.That(remainingFiles[0], Is.EqualTo(sharedPaths[^1]));
            Assert.That(PngTestData.InspectFile(remainingFiles[0]).IsValid, Is.True);
        });
    }

    /// <summary>
    /// Captures the export document handed to the renderer while delegating the actual PNG bytes to the
    /// real <see cref="SkiaComparisonImageRenderer"/> (US10 AC3, UC-14, BR-CPR-03).
    /// </summary>
    private sealed class CapturingRenderer(IComparisonImageRenderer inner) : IComparisonImageRenderer
    {
        public ComparisonExportDocument? Document { get; private set; }

        public async Task<byte[]> RenderPngAsync(ComparisonExportDocument document, CancellationToken ct = default)
        {
            Document = document;
            return await inner.RenderPngAsync(document, ct);
        }
    }

    private static (string RoomId, string DisplayText, string? SubText, bool IsBestValue, string? BestValueBadgeText)[] ProjectCells(
        IReadOnlyList<ComparisonCellModel> cells) =>
        cells.Select(c => (c.RoomId, c.DisplayText, c.SubText, c.IsBestValue, c.BestValueBadgeText)).ToArray();

    /// <summary>
    /// Minimum height baseline for <see cref="SkiaComparisonImageRenderer"/> (T10.4): outer margins,
    /// brand header, column headers, localized section headers, rows (56 amenity / >= 84 multi-slot / >= 68 standard),
    /// footer, outer margin (actual height may exceed this baseline when the Insights card or 3-line cells expand).
    /// </summary>
    internal static int ExpectedMinimumCanvasHeight(ComparisonExportDocument document)
    {
        var table = document.Table;
        var sectionCount = document.SectionTitles is null
            ? 0
            : table.Rows.Select(r => r.Section).Distinct().Count(s => document.SectionTitles.ContainsKey(s));

        var total = 28f + 132f + 112f + sectionCount * 44f + 62f + 28f;
        foreach (var row in table.Rows)
        {
            total += RowHeight(row);
        }

        return (int)Math.Ceiling(total);
    }

    internal static int ExpectedMinimumCanvasHeight(ComparisonTableModel table) =>
        ExpectedMinimumCanvasHeight(ComparisonTableBuilder.BuildExportDocument(table, new DateTime(2026, 12, 2)));

    private static float RowHeight(ComparisonRowModel row)
    {
        if (row.Kind == ComparisonRowKind.Amenity)
        {
            return 56f;
        }

        var needsMultipleLines = row.Cells.Any(cell =>
            cell.IsBestValue
            || !string.IsNullOrWhiteSpace(cell.SubText)
            || !string.IsNullOrWhiteSpace(cell.DeltaText));
        return needsMultipleLines ? 84f : 68f;
    }

    /// <summary>
    /// Disk-backed <see cref="IComparisonExportFileService"/> mirroring <c>MauiComparisonExportFileService</c>
    /// validation, stale file cleanup, and PNG file writing inside an isolated test temp directory.
    /// </summary>
    internal sealed class TempDiskExportFileService(string exportDirectory) : IComparisonExportFileService
    {
        private int _sequence;

        public async Task<string> SavePngAsync(byte[] pngBytes, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(pngBytes);
            if (pngBytes.Length == 0)
            {
                throw new ArgumentException("PNG payload cannot be empty.", nameof(pngBytes));
            }

            Directory.CreateDirectory(exportDirectory);
            foreach (var stale in Directory.EnumerateFiles(exportDirectory, "room-comparison-*.png"))
            {
                File.Delete(stale);
            }

            var seq = Interlocked.Increment(ref _sequence);
            var fullPath = Path.Combine(exportDirectory, $"room-comparison-20261202-{seq:D3}.png");
            await File.WriteAllBytesAsync(fullPath, pngBytes, ct).ConfigureAwait(false);
            return fullPath;
        }
    }

    private sealed class InMemoryTrayStore : ICompareTrayStore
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
