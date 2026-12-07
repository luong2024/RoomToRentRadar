using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Pages.Controls.Gallery.Models;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Media.Core;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// Presentation PageModel for SCR-ROOM-02 (Photo Gallery) and SCR-ROOM-03 (360° Panorama Viewer).
/// Implements US03 AC1-AC4, UC-04 (Main/A1/A2), BR-MED-01, BR-MED-04, BR-MED-05 and ADR-008.
/// </summary>
#if !UNIT_TESTS
[QueryProperty(nameof(RoomId), "roomId")]
[QueryProperty(nameof(CampusId), "campusId")]
[QueryProperty(nameof(Index), "index")]
[QueryProperty(nameof(Mode), "mode")]
#endif
public partial class RoomGalleryPageModel : ObservableObject, IDisposable
{
    private readonly IRoomGateway _roomGateway;
    private readonly IPhotoContentCache _photoCache;
    private readonly IDeviceMotionService _motionService;
    private readonly ICachedRoomReader? _cachedRoomReader;
#if DEBUG
    private readonly IDebugGalleryRoomSource? _debugRoomSource;
#endif
    private readonly PropertyChangedEventHandler _cultureChangedHandler;
    private readonly Action<MotionAngles> _motionReadingHandler;
    private CancellationTokenSource? _panoramaCts;
    private bool _disposed;

    public RoomGalleryPageModel(
        IRoomGateway roomGateway,
        IPhotoContentCache photoCache,
        IDeviceMotionService motionService,
        ICachedRoomReader? cachedRoomReader = null
#if DEBUG
        , IDebugGalleryRoomSource? debugRoomSource = null
#endif
        )
    {
        _roomGateway = roomGateway ?? throw new ArgumentNullException(nameof(roomGateway));
        _photoCache = photoCache ?? throw new ArgumentNullException(nameof(photoCache));
        _motionService = motionService ?? throw new ArgumentNullException(nameof(motionService));
        _cachedRoomReader = cachedRoomReader;
#if DEBUG
        _debugRoomSource = debugRoomSource;
#endif

        _cultureChangedHandler = (_, _) => OnPropertyChanged(nameof(HeaderTitle));
        LocalizedStrings.Instance.PropertyChanged += _cultureChangedHandler;

        _motionReadingHandler = OnMotionReading;
        _motionService.ReadingChanged += _motionReadingHandler;
    }

    #region Query Properties

    [ObservableProperty]
    public partial string RoomId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? CampusId { get; set; }

    [ObservableProperty]
    public partial int Index { get; set; } = 1;

    [ObservableProperty]
    public partial string? Mode { get; set; }

    #endregion

    #region Gallery State

    public ObservableCollection<GalleryPhotoItem> Photos { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPanoramaSelected))]
    [NotifyPropertyChangedFor(nameof(IsStandardSelected))]
    [NotifyPropertyChangedFor(nameof(IsPanoramaFallback))]
    [NotifyPropertyChangedFor(nameof(HeaderTitle))]
    [NotifyPropertyChangedFor(nameof(CanSwipe))]
    public partial GalleryPhotoItem? SelectedItem { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderTitle))]
    public partial int SelectedIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSwipe))]
    public partial bool IsLoading { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSwipe))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOfflineBlocking))]
    [NotifyPropertyChangedFor(nameof(CanSwipe))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    [NotifyPropertyChangedFor(nameof(ShowOfflineBanner))]
    public partial bool IsOffline { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState))]
    public partial bool IsEmpty { get; set; }

    public bool HasContent => Photos.Count > 0;

    public bool IsPanoramaSelected => SelectedItem?.ShowPanorama == true;

    public bool IsStandardSelected => SelectedItem != null && !IsPanoramaSelected;

    public bool IsPanoramaFallback => SelectedItem is { IsPanorama: true, IsPanoramaFallback: true };

    public bool IsOfflineBlocking => IsOffline && !HasContent;

    public bool ShowEmptyState => IsEmpty && !HasError && !IsOffline;

    public bool ShowOfflineBanner => IsOffline && HasContent;

    public bool CanSwipe => IsStandardSelected && !IsLoading && !HasError && !IsOfflineBlocking;

    public string HeaderTitle => Photos.Count == 0
        ? string.Empty
        : string.Format(
            CultureInfo.CurrentCulture,
            AppResources.GetString(IsPanoramaSelected ? "Gallery_360HeaderFormat" : "Gallery_CounterFormat"),
            SelectedIndex + 1,
            Photos.Count);

    #endregion

    #region Panorama & Motion State

    [ObservableProperty]
    public partial string? PanoramaCachePath { get; set; }

    [ObservableProperty]
    public partial string? PanoramaContentType { get; set; }

    [ObservableProperty]
    public partial bool IsPanoramaLoading { get; set; }

    [ObservableProperty]
    public partial bool IsMotionEnabled { get; set; }

    public bool IsMotionSupported => _motionService.IsSupported;

    /// <summary>Raised only while motion control is on and a 360° photo is on screen (ADR-008).</summary>
    public event Action<MotionAngles>? MotionReading;

    #endregion

    #region Test Overrides

    public Func<string, Task>? NavigateOverride { get; set; }

    public Func<string, Task>? ToastOverride { get; set; }

    #endregion

    #region Initialization

    [RelayCommand]
    public async Task InitializeAsync()
    {
        if (_disposed)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(RoomId))
        {
            IsLoading = false;
            HasError = true;
            ErrorMessage = AppResources.GetString("Gallery_LoadErrorMessage");
            return;
        }

        StopMotion();
        IsLoading = true;
        HasError = false;
        IsOffline = false;
        ErrorMessage = string.Empty;

        try
        {
            RoomDetailDto? room = null;
#if DEBUG
            if (_debugRoomSource != null)
            {
                room = await _debugRoomSource.TryGetRoomAsync(RoomId);
            }
#endif

            room ??= await _roomGateway.GetRoomDetailAsync(RoomId, CampusId);

            if (_disposed)
            {
                return;
            }

            BuildPhotos(room.Photos);
            await SelectPhotoAsync(ResolveInitialPhoto());
        }
        catch (ApiException apiEx) when (apiEx.IsNetworkError)
        {
            await HandleOfflineWithCacheFallbackAsync();
        }
        catch (HttpRequestException)
        {
            await HandleOfflineWithCacheFallbackAsync();
        }
        catch (Exception ex)
        {
            HasError = true;
            ErrorMessage = ErrorMessageMapper.Map(ex, null);
        }
        finally
        {
            if (!_disposed)
            {
                IsLoading = false;
                NotifySelectionState();
            }
        }
    }

    [RelayCommand]
    public Task RetryAsync() => InitializeAsync();

    private void BuildPhotos(IReadOnlyList<PhotoDto> photos)
    {
        Photos.Clear();
        SelectedItem = null;
        SelectedIndex = 0;
        PanoramaCachePath = null;
        PanoramaContentType = null;
        IsPanoramaLoading = false;

        var ordered = photos
            .OrderBy(photo => photo.SortOrder)
            .ThenBy(photo => photo.Id, StringComparer.Ordinal)
            .ToList();

        for (int i = 0; i < ordered.Count; i++)
        {
            Photos.Add(new GalleryPhotoItem(ordered[i], i + 1));
        }

        IsEmpty = Photos.Count == 0;
    }

    private GalleryPhotoItem? ResolveInitialPhoto()
    {
        if (Photos.Count == 0)
        {
            return null;
        }

        if (string.Equals(Mode, "panorama", StringComparison.OrdinalIgnoreCase))
        {
            var panorama = Photos.FirstOrDefault(photo => photo.IsPanorama);
            if (panorama != null)
            {
                return panorama;
            }
        }

        return Photos[Math.Clamp(Index - 1, 0, Photos.Count - 1)];
    }

    private async Task HandleOfflineWithCacheFallbackAsync()
    {
        if (_cachedRoomReader is not null)
        {
            var cached = await _cachedRoomReader.PeekRoomDetailAsync(RoomId, CampusId);
            if (cached is not null && !_disposed)
            {
                BuildPhotos(cached.Photos);
                await SelectPhotoAsync(ResolveInitialPhoto());
            }
        }

        HandleOffline();
    }

    private void HandleOffline()
    {
        IsOffline = true;
        ErrorMessage = AppResources.GetString("Gallery_LoadErrorMessage");
        IsEmpty = Photos.Count == 0;
    }

    #endregion

    #region Selection

    public async Task SelectPhotoAsync(GalleryPhotoItem? item)
    {
        if (_disposed || item == null)
        {
            return;
        }

        if (SelectedItem?.IsPanorama == true && !ReferenceEquals(SelectedItem, item))
        {
            StopMotion();
        }

        foreach (var photo in Photos)
        {
            photo.IsSelected = ReferenceEquals(photo, item);
        }

        SelectedItem = item;
        SelectedIndex = Math.Max(0, Photos.IndexOf(item));

        if (item.IsPanorama)
        {
            item.IsPanoramaFallback = false;
        }

        if (item.ShowPanorama)
        {
            await LoadPanoramaAsync(item);
        }
        else
        {
            CancelPanoramaLoad();
            PanoramaCachePath = null;
            PanoramaContentType = null;
            IsPanoramaLoading = false;
        }

        NotifySelectionState();
    }

    private async Task LoadPanoramaAsync(GalleryPhotoItem item)
    {
        CancelPanoramaLoad();
        _panoramaCts = new CancellationTokenSource();
        var token = _panoramaCts.Token;

        IsPanoramaLoading = true;
        PanoramaCachePath = null;
        PanoramaContentType = null;

        try
        {
            var result = await _photoCache.GetAsync(item.OriginalUrl, token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            // The viewer owns the loading state from here on: it clears IsLoading (TwoWay) when
            // Pannellum reports 'loaded' or 'error', and index.html guarantees one of the two.
            PanoramaCachePath = result.FilePath;
            PanoramaContentType = result.ContentType;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer selection superseded this load.
        }
        catch
        {
            if (!token.IsCancellationRequested)
            {
                item.IsPanoramaFallback = true;
                IsPanoramaLoading = false;
                await ShowToastAsync("Gallery_PanoramaFallbackToast");
            }
        }
    }

    /// <summary>The 360° WebView failed to render: fall back to the flat photo (UC-04 A2).</summary>
    [RelayCommand]
    public async Task HandlePanoramaLoadFailedAsync()
    {
        if (_disposed || SelectedItem is not { IsPanorama: true } panorama)
        {
            return;
        }

        // A decodable-looking file can still be corrupt; drop it so the next visit re-downloads.
        _photoCache.Invalidate(panorama.OriginalUrl);
        panorama.IsPanoramaFallback = true;
        StopMotion();
        IsPanoramaLoading = false;
        NotifySelectionState();
        await ShowToastAsync("Gallery_PanoramaFallbackToast");
    }

    #endregion

    #region Navigation Commands

    [RelayCommand]
    public async Task GoBackAsync()
    {
        if (NavigateOverride != null)
        {
            await NavigateOverride("..");
            return;
        }

#if !UNIT_TESTS
        if (Shell.Current != null)
        {
            await Shell.Current.GoToAsync("..");
        }
#endif
    }

    [RelayCommand]
    public Task NextAsync() => MoveAsync(1);

    [RelayCommand]
    public Task PreviousAsync() => MoveAsync(-1);

    private async Task MoveAsync(int delta)
    {
        if (!CanSwipe || Photos.Count == 0)
        {
            return;
        }

        int target = Math.Clamp(SelectedIndex + delta, 0, Photos.Count - 1);
        if (target == SelectedIndex)
        {
            return;
        }

        await SelectPhotoAsync(Photos[target]);
    }

    #endregion

    #region Motion

    [RelayCommand]
    public async Task ToggleMotionAsync()
    {
        if (_disposed || !IsPanoramaSelected)
        {
            return;
        }

        if (!_motionService.IsSupported)
        {
            await ShowToastAsync("Gallery_MotionUnsupportedToast");
            return;
        }

        if (IsMotionEnabled)
        {
            StopMotion();
            await ShowToastAsync("Gallery_MotionDisabledToast");
            return;
        }

        try
        {
            _motionService.Start();
        }
        catch
        {
            await ShowToastAsync("Gallery_MotionUnsupportedToast");
            return;
        }

        if (!_motionService.IsActive)
        {
            await ShowToastAsync("Gallery_MotionUnsupportedToast");
            return;
        }

        IsMotionEnabled = true;
        await ShowToastAsync("Gallery_MotionEnabledToast");
    }

    public void StopMotion()
    {
        try
        {
            _motionService.Stop();
        }
        catch
        {
            // The sensor may already be released by the OS; stopping is best effort.
        }

        IsMotionEnabled = false;
    }

    private void OnMotionReading(MotionAngles angles)
    {
        if (IsMotionEnabled && IsPanoramaSelected)
        {
            MotionReading?.Invoke(angles);
        }
    }

    #endregion

    private void CancelPanoramaLoad()
    {
        _panoramaCts?.Cancel();
        _panoramaCts?.Dispose();
        _panoramaCts = null;
    }

    private void NotifySelectionState()
    {
        OnPropertyChanged(nameof(HasContent));
        OnPropertyChanged(nameof(IsPanoramaSelected));
        OnPropertyChanged(nameof(IsStandardSelected));
        OnPropertyChanged(nameof(IsPanoramaFallback));
        OnPropertyChanged(nameof(IsOfflineBlocking));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowOfflineBanner));
        OnPropertyChanged(nameof(CanSwipe));
        OnPropertyChanged(nameof(HeaderTitle));
    }

    private async Task ShowToastAsync(string resourceKey)
    {
        if (_disposed)
        {
            return;
        }

        var message = AppResources.GetString(resourceKey);
        if (ToastOverride != null)
        {
            await ToastOverride(message);
            return;
        }

#if !UNIT_TESTS
        if (Shell.Current != null)
        {
            await AppShell.DisplayToastAsync(message);
        }
#endif
    }

    #region IDisposable

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopMotion();
        _motionService.ReadingChanged -= _motionReadingHandler;
        LocalizedStrings.Instance.PropertyChanged -= _cultureChangedHandler;
        CancelPanoramaLoad();
        MotionReading = null;
    }

    #endregion
}
