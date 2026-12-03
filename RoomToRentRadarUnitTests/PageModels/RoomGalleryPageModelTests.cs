using System.Globalization;
using System.Net;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Media.Core;

namespace RoomToRentRadarUnitTests.PageModels;

[TestFixture]
public class RoomGalleryPageModelTests
{
    private IRoomGateway _roomGateway = null!;
    private IPhotoContentCache _photoCache = null!;
    private FakeDeviceMotionService _motionService = null!;
    private RoomGalleryPageModel _sut = null!;
    private List<string> _toasts = null!;

    [SetUp]
    public void SetUp()
    {
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));

        _roomGateway = Substitute.For<IRoomGateway>();
        _photoCache = Substitute.For<IPhotoContentCache>();
        _motionService = new FakeDeviceMotionService();
        _toasts = [];

        _photoCache.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new PhotoCacheResult("cache-key", Path.Combine(Path.GetTempPath(), "panorama.jpg"), "image/jpeg"));

        _sut = new RoomGalleryPageModel(_roomGateway, _photoCache, _motionService)
        {
            RoomId = "room-test-1",
            CampusId = "ictu"
        };
        _sut.ToastOverride = message =>
        {
            _toasts.Add(message);
            return Task.CompletedTask;
        };
    }

    [TearDown]
    public void TearDown()
    {
        _sut?.Dispose();
        LocalizedStrings.Instance.SetCulture(new CultureInfo("en-US"));
    }

    [Test]
    public async Task InitializeAsync_WhenPhotosAreUnsorted_OrdersThemAndShowsCounter()
    {
        // Arrange
        var photos = Enumerable.Range(0, 10)
            .Reverse()
            .Select(sortOrder => CreatePhoto($"photo-{sortOrder}", PhotoKind.Standard, sortOrder))
            .ToList();

        // Act
        await InitializeAsync(CreateRoom(photos));

        // Assert
        Assert.That(_sut.Photos, Has.Count.EqualTo(10));
        Assert.That(_sut.Photos.Select(item => item.Photo.SortOrder), Is.EqualTo(Enumerable.Range(0, 10)));
        Assert.That(_sut.Photos[0].IndexOneBased, Is.EqualTo(1));
        Assert.That(_sut.Photos[9].IndexOneBased, Is.EqualTo(10));
        Assert.That(_sut.HasContent, Is.True);
        Assert.That(_sut.IsEmpty, Is.False);
        Assert.That(_sut.IsLoading, Is.False);
        Assert.That(_sut.HasError, Is.False);
        Assert.That(_sut.SelectedItem, Is.SameAs(_sut.Photos[0]));
        Assert.That(_sut.SelectedIndex, Is.Zero);
        Assert.That(_sut.HeaderTitle, Is.EqualTo("1 / 10"));
    }

    [Test]
    public async Task InitializeAsync_WhenRoomHasNoPhotos_ShowsEmptyState()
    {
        // Act
        await InitializeAsync(CreateRoom([]));

        // Assert
        Assert.That(_sut.IsEmpty, Is.True);
        Assert.That(_sut.ShowEmptyState, Is.True);
        Assert.That(_sut.HasContent, Is.False);
        Assert.That(_sut.Photos, Is.Empty);
        Assert.That(_sut.SelectedItem, Is.Null);
        Assert.That(_sut.SelectedIndex, Is.Zero);
        Assert.That(_sut.HeaderTitle, Is.Empty);
        Assert.That(_sut.IsLoading, Is.False);
    }

    [Test]
    public async Task InitializeAsync_WhenIndexQuerySet_OpensThatPhoto()
    {
        // Arrange
        var photos = Enumerable.Range(0, 5)
            .Select(sortOrder => CreatePhoto($"photo-{sortOrder}", PhotoKind.Standard, sortOrder))
            .ToList();

        // Act
        await InitializeAsync(CreateRoom(photos), index: 3);

        // Assert
        Assert.That(_sut.SelectedIndex, Is.EqualTo(2));
        Assert.That(_sut.SelectedItem, Is.SameAs(_sut.Photos[2]));
        Assert.That(_sut.Photos[2].IsSelected, Is.True);
        Assert.That(_sut.HeaderTitle, Is.EqualTo("3 / 5"));
    }

    [Test]
    public async Task InitializeAsync_WhenModeIsPanorama_OpensFirstPanorama()
    {
        // Arrange
        var photos = new List<PhotoDto>
        {
            CreatePhoto("photo-0", PhotoKind.Standard, 0),
            CreatePhoto("photo-1", PhotoKind.Panorama, 1),
            CreatePhoto("photo-2", PhotoKind.Standard, 2),
            CreatePhoto("photo-3", PhotoKind.Panorama, 3),
            CreatePhoto("photo-4", PhotoKind.Standard, 4)
        };

        // Act
        await InitializeAsync(CreateRoom(photos), mode: "panorama");

        // Assert
        Assert.That(_sut.SelectedIndex, Is.EqualTo(1));
        Assert.That(_sut.IsPanoramaSelected, Is.True);
        Assert.That(_sut.IsStandardSelected, Is.False);
        Assert.That(_sut.HeaderTitle, Is.EqualTo("360° view · 2 / 5"));
    }

    [Test]
    public async Task SelectPhotoAsync_WhenPanoramaSelected_LoadsCacheAndSwitchingBackResetsViewer()
    {
        // Arrange
        var photos = new List<PhotoDto>
        {
            CreatePhoto("photo-0", PhotoKind.Standard, 0),
            CreatePhoto("photo-1", PhotoKind.Standard, 1),
            CreatePhoto("photo-2", PhotoKind.Panorama, 2)
        };
        await InitializeAsync(CreateRoom(photos));
        var panorama = _sut.Photos[2];

        // Act
        await _sut.SelectPhotoAsync(panorama);

        // Assert
        Assert.That(_sut.IsPanoramaSelected, Is.True);
        Assert.That(_sut.PanoramaCachePath, Is.EqualTo(Path.Combine(Path.GetTempPath(), "panorama.jpg")));
        Assert.That(_sut.PanoramaContentType, Is.EqualTo("image/jpeg"));
        Assert.That(_sut.IsPanoramaLoading, Is.True, "The viewer clears loading only after Pannellum reports loaded/error.");
        Assert.That(_sut.HeaderTitle, Is.EqualTo("360° view · 3 / 3"));
        _ = _photoCache.Received(1).GetAsync(panorama.OriginalUrl, Arg.Any<CancellationToken>());

        // Act - switch back to a standard photo
        await _sut.SelectPhotoAsync(_sut.Photos[0]);

        // Assert
        Assert.That(_sut.IsStandardSelected, Is.True);
        Assert.That(_sut.IsPanoramaSelected, Is.False);
        Assert.That(_sut.PanoramaCachePath, Is.Null);
        Assert.That(_sut.PanoramaContentType, Is.Null);
        Assert.That(_sut.IsPanoramaLoading, Is.False);
        Assert.That(_sut.HeaderTitle, Is.EqualTo("1 / 3"));
    }

    [Test]
    public async Task InitializeAsync_WhenPanoramaCacheFails_FallsBackToFlatPhotoAndToasts()
    {
        // Arrange
        _photoCache.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<PhotoCacheResult>(new HttpRequestException("offline")));
        var photos = new List<PhotoDto>
        {
            CreatePhoto("photo-0", PhotoKind.Panorama, 0),
            CreatePhoto("photo-1", PhotoKind.Standard, 1)
        };

        // Act
        await InitializeAsync(CreateRoom(photos), mode: "panorama");

        // Assert
        Assert.That(_sut.Photos[0].IsPanoramaFallback, Is.True);
        Assert.That(_sut.IsPanoramaFallback, Is.True);
        Assert.That(_sut.IsPanoramaSelected, Is.False);
        Assert.That(_sut.IsStandardSelected, Is.True);
        Assert.That(_sut.PanoramaCachePath, Is.Null);
        Assert.That(_sut.IsPanoramaLoading, Is.False);
        Assert.That(_sut.HasError, Is.False);
        Assert.That(_toasts, Does.Contain(AppResources.GetString("Gallery_PanoramaFallbackToast")));
    }

    [Test]
    public async Task HandlePanoramaLoadFailedAsync_WhenViewerFails_FallsBackAndToasts()
    {
        // Arrange
        var photos = new List<PhotoDto>
        {
            CreatePhoto("photo-0", PhotoKind.Panorama, 0),
            CreatePhoto("photo-1", PhotoKind.Standard, 1),
            CreatePhoto("photo-2", PhotoKind.Standard, 2)
        };
        await InitializeAsync(CreateRoom(photos), mode: "panorama");
        Assert.That(_sut.IsPanoramaSelected, Is.True);

        // Act
        await _sut.HandlePanoramaLoadFailedAsync();

        // Assert
        Assert.That(_sut.Photos[0].IsPanoramaFallback, Is.True);
        Assert.That(_sut.IsPanoramaFallback, Is.True);
        Assert.That(_sut.IsPanoramaSelected, Is.False);
        Assert.That(_sut.IsPanoramaLoading, Is.False);
        Assert.That(_toasts, Does.Contain(AppResources.GetString("Gallery_PanoramaFallbackToast")));
        _photoCache.Received(1).Invalidate("https://media.test/photo-0/original.jpg");

        // The fallback photo must stay swipeable to the next/previous photos (UC-04 A2).
        await _sut.NextAsync();
        Assert.That(_sut.SelectedIndex, Is.EqualTo(1));
        Assert.That(_sut.IsStandardSelected, Is.True);

        await _sut.NextAsync();
        Assert.That(_sut.SelectedIndex, Is.EqualTo(2));

        await _sut.PreviousAsync();
        Assert.That(_sut.SelectedIndex, Is.EqualTo(1));
    }

    [Test]
    public async Task ToggleMotionAsync_WhenSupported_StartsAndStopsSensorAndReportsReadings()
    {
        // Arrange
        var photos = new List<PhotoDto>
        {
            CreatePhoto("photo-0", PhotoKind.Panorama, 0),
            CreatePhoto("photo-1", PhotoKind.Standard, 1)
        };
        await InitializeAsync(CreateRoom(photos), mode: "panorama");
        int motionReadings = 0;
        _sut.MotionReading += _ => motionReadings++;

        // Act - enable
        await _sut.ToggleMotionAsync();

        // Assert
        Assert.That(_sut.IsMotionSupported, Is.True);
        Assert.That(_sut.IsMotionEnabled, Is.True);
        Assert.That(_motionService.StartCount, Is.EqualTo(1));
        Assert.That(_toasts, Does.Contain(AppResources.GetString("Gallery_MotionEnabledToast")));

        // The viewer ignores readings only when motion control is off
        _motionService.RaiseReading(new MotionAngles(15, 5));
        Assert.That(motionReadings, Is.EqualTo(1));

        // Act - disable
        int stopsBefore = _motionService.StopCount;
        await _sut.ToggleMotionAsync();

        // Assert
        Assert.That(_sut.IsMotionEnabled, Is.False);
        Assert.That(_motionService.StopCount, Is.GreaterThan(stopsBefore));
        Assert.That(_toasts, Does.Contain(AppResources.GetString("Gallery_MotionDisabledToast")));

        _motionService.RaiseReading(new MotionAngles(20, 5));
        Assert.That(motionReadings, Is.EqualTo(1));
    }

    [Test]
    public async Task SelectPhotoAsync_WhenLeavingPanorama_StopsMotion()
    {
        // Arrange
        var photos = new List<PhotoDto>
        {
            CreatePhoto("photo-0", PhotoKind.Panorama, 0),
            CreatePhoto("photo-1", PhotoKind.Standard, 1)
        };
        await InitializeAsync(CreateRoom(photos), mode: "panorama");
        await _sut.ToggleMotionAsync();
        Assert.That(_sut.IsMotionEnabled, Is.True);
        int stopsBefore = _motionService.StopCount;

        // Act
        await _sut.SelectPhotoAsync(_sut.Photos[1]);

        // Assert
        Assert.That(_sut.IsMotionEnabled, Is.False);
        Assert.That(_sut.IsPanoramaSelected, Is.False);
        Assert.That(_motionService.StopCount, Is.EqualTo(stopsBefore + 1));
    }

    [Test]
    public async Task ToggleMotionAsync_WhenDeviceUnsupported_ToastsAndDoesNotStartSensor()
    {
        // Arrange
        _motionService.IsSupported = false;
        var photos = new List<PhotoDto> { CreatePhoto("photo-0", PhotoKind.Panorama, 0) };
        await InitializeAsync(CreateRoom(photos), mode: "panorama");

        // Act
        await _sut.ToggleMotionAsync();

        // Assert
        Assert.That(_sut.IsMotionSupported, Is.False);
        Assert.That(_sut.IsMotionEnabled, Is.False);
        Assert.That(_motionService.StartCount, Is.Zero);
        Assert.That(_toasts, Does.Contain(AppResources.GetString("Gallery_MotionUnsupportedToast")));
    }

    [Test]
    public async Task Dispose_WhenMotionIsRunning_StopsSensorAndUnsubscribes()
    {
        // Arrange
        var photos = new List<PhotoDto> { CreatePhoto("photo-0", PhotoKind.Panorama, 0) };
        await InitializeAsync(CreateRoom(photos), mode: "panorama");
        await _sut.ToggleMotionAsync();
        Assert.That(_sut.IsMotionEnabled, Is.True);
        int stopsBefore = _motionService.StopCount;

        // Act
        _sut.Dispose();

        // Assert
        Assert.That(_motionService.StopCount, Is.GreaterThan(stopsBefore));

        // Disposing twice must be safe (the page also disposes on unload)
        Assert.DoesNotThrow(() => _sut.Dispose());
    }

    [Test]
    public async Task InitializeAsync_WhenRoomIdEmpty_SetsErrorWithoutCallingTheGateway()
    {
        // Arrange
        _sut.RoomId = string.Empty;

        // Act
        await _sut.InitializeAsync();

        // Assert
        Assert.That(_sut.HasError, Is.True);
        Assert.That(_sut.IsLoading, Is.False);
        Assert.That(_sut.ErrorMessage, Is.EqualTo(AppResources.GetString("Gallery_LoadErrorMessage")));
        await _roomGateway.DidNotReceive().GetRoomDetailAsync(Arg.Any<string>(), Arg.Any<string?>());
    }

    [Test]
    public async Task InitializeAsync_WhenRoomNotFound_SetsErrorState()
    {
        // Arrange
        _roomGateway.GetRoomDetailAsync(Arg.Any<string>(), Arg.Any<string?>())
            .ThrowsAsync(new ApiException("not found", HttpStatusCode.NotFound, "ROOM_NOT_FOUND"));

        // Act
        await _sut.InitializeAsync();

        // Assert
        Assert.That(_sut.HasError, Is.True);
        Assert.That(_sut.IsOffline, Is.False);
        Assert.That(_sut.IsLoading, Is.False);
        Assert.That(_sut.ErrorMessage, Is.EqualTo(AppResources.GetString("Error_ROOM_NOT_FOUND")));
    }

    [Test]
    public async Task InitializeAsync_WhenApiNetworkError_SetsOfflineState()
    {
        // Arrange
        _roomGateway.GetRoomDetailAsync(Arg.Any<string>(), Arg.Any<string?>())
            .ThrowsAsync(new ApiException("network down", (HttpStatusCode)0, ApiErrorCodes.NetworkError));

        // Act
        await _sut.InitializeAsync();

        // Assert
        Assert.That(_sut.IsOffline, Is.True);
        Assert.That(_sut.IsOfflineBlocking, Is.True);
        Assert.That(_sut.ShowEmptyState, Is.False);
        Assert.That(_sut.ShowOfflineBanner, Is.False);
        Assert.That(_sut.HasError, Is.False);
        Assert.That(_sut.IsLoading, Is.False);
        Assert.That(_sut.ErrorMessage, Is.EqualTo(AppResources.GetString("Gallery_LoadErrorMessage")));
    }

    [Test]
    public async Task InitializeAsync_WhenHttpRequestFails_SetsOfflineState()
    {
        // Arrange
        _roomGateway.GetRoomDetailAsync(Arg.Any<string>(), Arg.Any<string?>())
            .ThrowsAsync(new HttpRequestException("no connection"));

        // Act
        await _sut.InitializeAsync();

        // Assert
        Assert.That(_sut.IsOffline, Is.True);
        Assert.That(_sut.IsOfflineBlocking, Is.True);
        Assert.That(_sut.HasError, Is.False);
        Assert.That(_sut.IsLoading, Is.False);
    }

    [Test]
    public async Task RetryAsync_WhenOfflineAfterContentLoaded_KeepsCachedPhotosAndShowsBanner()
    {
        // Arrange
        var photos = new List<PhotoDto>
        {
            CreatePhoto("photo-0", PhotoKind.Standard, 0),
            CreatePhoto("photo-1", PhotoKind.Standard, 1)
        };
        await InitializeAsync(CreateRoom(photos));
        _roomGateway.GetRoomDetailAsync(Arg.Any<string>(), Arg.Any<string?>())
            .ThrowsAsync(new HttpRequestException("no connection"));

        // Act
        await _sut.RetryAsync();

        // Assert
        Assert.That(_sut.IsOffline, Is.True);
        Assert.That(_sut.HasContent, Is.True);
        Assert.That(_sut.Photos, Has.Count.EqualTo(2));
        Assert.That(_sut.IsOfflineBlocking, Is.False);
        Assert.That(_sut.ShowEmptyState, Is.False);
        Assert.That(_sut.ShowOfflineBanner, Is.True);
        Assert.That(_sut.HasError, Is.False);
    }

    [Test]
    public async Task InitializeAsync_WhenCultureChanges_ReformatsHeaderTitle()
    {
        // Arrange
        var photos = new List<PhotoDto>
        {
            CreatePhoto("photo-0", PhotoKind.Panorama, 0),
            CreatePhoto("photo-1", PhotoKind.Standard, 1)
        };
        await InitializeAsync(CreateRoom(photos), mode: "panorama");
        Assert.That(_sut.HeaderTitle, Is.EqualTo("360° view · 1 / 2"));

        // Act
        LocalizedStrings.Instance.SetCulture(new CultureInfo("vi-VN"));

        // Assert
        Assert.That(_sut.HeaderTitle, Is.EqualTo("Chế độ 360° · 1 / 2"));
    }

    [Test]
    public async Task NextAndPreviousAsync_WhenStandardPhotoSelected_ClampsAtBothEnds()
    {
        // Arrange
        var photos = Enumerable.Range(0, 3)
            .Select(sortOrder => CreatePhoto($"photo-{sortOrder}", PhotoKind.Standard, sortOrder))
            .ToList();
        await InitializeAsync(CreateRoom(photos));
        Assert.That(_sut.CanSwipe, Is.True);

        // Act & Assert - previous at first photo does nothing
        await _sut.PreviousAsync();
        Assert.That(_sut.SelectedIndex, Is.Zero);

        await _sut.NextAsync();
        await _sut.NextAsync();
        Assert.That(_sut.SelectedIndex, Is.EqualTo(2));

        await _sut.NextAsync();
        Assert.That(_sut.SelectedIndex, Is.EqualTo(2));
    }

    [Test]
    public async Task NextAsync_WhenPanoramaSelected_DoesNotChangePhoto()
    {
        // Arrange
        var photos = new List<PhotoDto>
        {
            CreatePhoto("photo-0", PhotoKind.Standard, 0),
            CreatePhoto("photo-1", PhotoKind.Panorama, 1)
        };
        await InitializeAsync(CreateRoom(photos));
        await _sut.SelectPhotoAsync(_sut.Photos[1]);
        Assert.That(_sut.IsPanoramaSelected, Is.True);
        Assert.That(_sut.CanSwipe, Is.False);

        // Act
        await _sut.NextAsync();
        await _sut.PreviousAsync();

        // Assert
        Assert.That(_sut.SelectedIndex, Is.EqualTo(1));
        Assert.That(_sut.IsPanoramaSelected, Is.True);
    }

    [Test]
    public void GalleryLocalizationKeys_ExistInBothCultures()
    {
        var keys = new[]
        {
            "Gallery_360HeaderFormat", "Gallery_CounterFormat", "Gallery_DragToLookAround",
            "Gallery_HelperCaption", "Gallery_Badge360", "Gallery_Close", "Gallery_CloseDescription",
            "Gallery_MotionToggle", "Gallery_MotionEnabledToast", "Gallery_MotionDisabledToast",
            "Gallery_MotionUnsupportedToast", "Gallery_PanoramaFallbackToast", "Gallery_EmptyTitle",
            "Gallery_EmptyMessage", "Gallery_Loading360",
            "Gallery_LoadErrorTitle", "Gallery_LoadErrorMessage", "Gallery_OfflineMessage",
            "Gallery_PanoramaDescription", "Gallery_StandardPhotoDescription"
        };

        foreach (var culture in new[] { new CultureInfo("en-US"), new CultureInfo("vi-VN") })
        {
            foreach (var key in keys)
            {
                var value = AppResources.GetString(key, culture);
                Assert.That(value, Is.Not.EqualTo($"[{key}]"), $"{key} is missing in {culture.Name}");
                Assert.That(value, Is.Not.Empty, $"{key} is empty in {culture.Name}");
            }
        }
    }

    private async Task InitializeAsync(RoomDetailDto room, int index = 1, string? mode = null)
    {
        _roomGateway.GetRoomDetailAsync(Arg.Any<string>(), Arg.Any<string?>()).Returns(room);
        _sut.Index = index;
        _sut.Mode = mode;
        await _sut.InitializeAsync();
    }

    private static PhotoDto CreatePhoto(string id, PhotoKind kind, int sortOrder) => new(
        Id: id,
        Kind: kind,
        ThumbUrl: $"https://media.test/{id}/thumb.jpg",
        MediumUrl: $"https://media.test/{id}/medium.jpg",
        OriginalUrl: $"https://media.test/{id}/original.jpg",
        Width: kind == PhotoKind.Panorama ? 2048 : 800,
        Height: kind == PhotoKind.Panorama ? 1024 : 600,
        SortOrder: sortOrder);

    private static RoomDetailDto CreateRoom(IReadOnlyList<PhotoDto> photos) => new(
        Id: "room-test-1",
        Title: "Private room near ICTU",
        Description: null,
        RoomType: RoomType.BoardingRoom,
        Status: ListingStatus.Available,
        IsVerified: true,
        MonthlyRentVnd: 2_000_000,
        DepositVnd: 2_000_000,
        AreaM2: 20,
        MaxOccupants: 2,
        Furnishing: Furnishing.Full,
        AvailableFrom: null,
        Address: new AddressDto("Ngõ 12", "Quyết Thắng", "TP. Thái Nguyên"),
        Location: new GeoPointDto(21.585, 105.808),
        DistanceKm: 1.0,
        Utilities: new UtilitiesView(
            ElectricityPriceVndPerKwh: 3500,
            WaterPriceVnd: 100000,
            WaterPriceUnit: WaterPriceUnit.PerPerson,
            InternetFeeVnd: 0,
            ParkingFeeVnd: 0,
            OtherFeesNote: null,
            EstimatedMonthlyTotalVnd: 2000000),
        Amenities: new List<Amenity>(),
        Safety: new SafetyDto(Score: 4, IsVerified: true, Features: new List<SafetyFeature>()),
        HouseRules: null,
        Photos: photos,
        Landlord: new LandlordContactDto(
            Id: "landlord-1",
            DisplayName: "Nguyễn Thị Hoa",
            IsVerified: true,
            MemberSinceUtc: new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            PhoneNumber: null,
            ZaloUrl: null),
        IsFavourite: false,
        PublishedAtUtc: null,
        LastUpdatedAtUtc: DateTime.UtcNow);

    private sealed class FakeDeviceMotionService : IDeviceMotionService
    {
        public bool IsSupported { get; set; } = true;

        public bool IsActive { get; private set; }

        public int StartCount { get; private set; }

        public int StopCount { get; private set; }

        public event Action<MotionAngles>? ReadingChanged;

        public void Start()
        {
            IsActive = true;
            StartCount++;
        }

        public void Stop()
        {
            IsActive = false;
            StopCount++;
        }

        public void RaiseReading(MotionAngles angles) => ReadingChanged?.Invoke(angles);
    }

    [Test]
    public async Task InitializeAsync_WhenNetworkOfflineAndCacheHasRoom_BuildsPhotosAndShowsOfflineBanner()
    {
        var cacheReader = Substitute.For<ICachedRoomReader>();
        var cached = CreateRoom([
            new PhotoDto("p1", PhotoKind.Standard, "thumb.jpg", "med.jpg", "orig.jpg", 800, 600, 0)
        ]);
        cacheReader.PeekRoomDetailAsync("room-test-1", "ictu", Arg.Any<CancellationToken>()).Returns(cached);

        _roomGateway.GetRoomDetailAsync("room-test-1", "ictu")
            .ThrowsAsync(new ApiException("offline", 0, ApiErrorCodes.NetworkError));

        using var sut = new RoomGalleryPageModel(_roomGateway, _photoCache, _motionService, cachedRoomReader: cacheReader)
        {
            RoomId = "room-test-1",
            CampusId = "ictu"
        };

        await sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsOffline, Is.True);
            Assert.That(sut.HasContent, Is.True);
            Assert.That(sut.ShowOfflineBanner, Is.True);
            Assert.That(sut.HasError, Is.False);
            Assert.That(sut.Photos, Has.Count.EqualTo(1));
        });
    }
}
