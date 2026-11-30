using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RoomGallery;
using RoomToRentRadar.Services.RoomGallery;

namespace RoomToRentRadar.ViewModels.RoomGallery;

/// <summary>
/// Dedicated SRP ViewModel managing the photo gallery section inside RoomDetailPage:
/// loading via ETag-cached API, thumbnail selection, counter, placeholder state (AC4),
/// and navigation to the fullscreen lightbox (AC1) and interactive 360° viewer (AC2).
/// </summary>
public partial class RoomGalleryViewModel : ObservableObject
{
    public const string PhotosQueryKey = "Photos";
    public const string StartIndexQueryKey = "StartIndex";
    public const string RoomTitleQueryKey = "RoomTitle";

    private readonly IRoomGalleryService? _galleryService;
    private readonly INavigationService _navigationService;
    private long _loadVersion;
    private string _roomTitle = string.Empty;

    public ObservableCollection<RoomPhotoModel> Photos { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PhotoCounterText))]
    public partial int SelectedIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSelectedPhoto360))]
    public partial RoomPhotoModel? SelectedPhoto { get; set; }

    [ObservableProperty]
    public partial string EmptyMessage { get; set; } = "No photos available for this room";

    public bool HasPhotos => Photos.Count > 0;
    public bool ShowPlaceholder => !IsLoading && Photos.Count == 0;
    public bool HasMultiplePhotos => Photos.Count > 1;
    public bool Has360Photos => Photos.Any(p => p.Is360);
    public bool IsSelectedPhoto360 => SelectedPhoto?.Is360 == true;
    public string PhotoCounterText => Photos.Count == 0 ? string.Empty : $"{SelectedIndex + 1} / {Photos.Count}";

    public RoomGalleryViewModel(
        INavigationService navigationService,
        IRoomGalleryService? galleryService = null)
    {
        ArgumentNullException.ThrowIfNull(navigationService);
        _navigationService = navigationService;
        _galleryService = galleryService;
    }

    partial void OnSelectedIndexChanged(int value)
    {
        if (Photos.Count == 0)
        {
            SelectedPhoto = null;
            return;
        }

        var clamped = Math.Clamp(value, 0, Photos.Count - 1);
        for (var i = 0; i < Photos.Count; i++)
        {
            Photos[i].IsSelected = i == clamped;
        }

        SelectedPhoto = Photos[clamped];
    }

    public void Reset()
    {
        Interlocked.Increment(ref _loadVersion);
        Photos.Clear();
        SelectedIndex = 0;
        SelectedPhoto = null;
        IsLoading = false;
        EmptyMessage = "No photos available for this room";
        NotifyCollectionStateChanged();
    }

    public async Task LoadAsync(
        string roomId,
        bool isRoomAvailable,
        IReadOnlyList<string>? fallbackImageUrls = null,
        string? roomTitle = null,
        CancellationToken cancellationToken = default)
    {
        var requestVersion = Interlocked.Increment(ref _loadVersion);
        _roomTitle = roomTitle ?? string.Empty;

        if (!isRoomAvailable)
        {
            Photos.Clear();
            SelectedIndex = 0;
            SelectedPhoto = null;
            IsLoading = false;
            EmptyMessage = "Photos are hidden while this room is unavailable";
            NotifyCollectionStateChanged();
            return;
        }

        IsLoading = true;
        EmptyMessage = "No photos available for this room";

        try
        {
            IReadOnlyList<RoomPhotoModel> resolvedPhotos = [];
            var allowFallback = _galleryService is null || string.IsNullOrWhiteSpace(roomId);

            if (!allowFallback)
            {
                try
                {
                    var gallery = await _galleryService!.GetGalleryAsync(roomId, cancellationToken: cancellationToken);
                    resolvedPhotos = gallery.Photos;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // Fall back to RoomDetail ImageUrls only when the gallery endpoint fails or times out.
                    allowFallback = true;
                }
            }

            if (allowFallback && fallbackImageUrls is { Count: > 0 })
            {
                resolvedPhotos = fallbackImageUrls
                    .Where(url => !string.IsNullOrWhiteSpace(url))
                    .Select((url, idx) => new RoomPhotoModel
                    {
                        Id = $"fallback-{idx}",
                        RoomId = roomId,
                        Url = url.Trim(),
                        ThumbnailUrl = url.Trim(),
                        Is360 = false,
                        IsCover = idx == 0,
                        DisplayOrder = idx
                    })
                    .ToList();
            }

            if (cancellationToken.IsCancellationRequested || requestVersion != Volatile.Read(ref _loadVersion))
            {
                return;
            }

            Photos.Clear();
            foreach (var photo in resolvedPhotos)
            {
                Photos.Add(photo);
            }

            if (Photos.Count > 0)
            {
                SelectedIndex = 0;
                Photos[0].IsSelected = true;
                SelectedPhoto = Photos[0];
            }
            else
            {
                SelectedIndex = 0;
                SelectedPhoto = null;
            }
        }
        finally
        {
            if (requestVersion == Volatile.Read(ref _loadVersion))
            {
                IsLoading = false;
                NotifyCollectionStateChanged();
            }
        }
    }

    [RelayCommand]
    public void SelectPhoto(RoomPhotoModel? photo)
    {
        if (photo is null)
        {
            return;
        }

        var index = Photos.IndexOf(photo);
        if (index >= 0)
        {
            SelectedIndex = index;
        }
    }

    [RelayCommand]
    public async Task OpenFullScreenAsync(RoomPhotoModel? photo = null)
    {
        if (Photos.Count == 0)
        {
            return;
        }

        var startIndex = photo is not null ? Math.Max(0, Photos.IndexOf(photo)) : Math.Clamp(SelectedIndex, 0, Photos.Count - 1);
        var parameters = new Dictionary<string, object>
        {
            [PhotosQueryKey] = Photos.ToList(),
            [StartIndexQueryKey] = startIndex,
            [RoomTitleQueryKey] = _roomTitle
        };

        await NavigateAsync(AppRoutes.PhotoViewer, parameters);
    }

    [RelayCommand]
    public async Task Open360ViewerAsync(RoomPhotoModel? photo = null)
    {
        var panoramas = Photos.Where(p => p.Is360).ToList();
        if (panoramas.Count == 0)
        {
            return;
        }

        var target = photo is { Is360: true }
            ? photo
            : SelectedPhoto is { Is360: true }
                ? SelectedPhoto
                : panoramas[0];

        var startIndex = Math.Max(0, panoramas.IndexOf(target));
        var parameters = new Dictionary<string, object>
        {
            [PhotosQueryKey] = panoramas,
            [StartIndexQueryKey] = startIndex,
            [RoomTitleQueryKey] = _roomTitle
        };

        await NavigateAsync(AppRoutes.PanoramaViewer, parameters);
    }

    private Task NavigateAsync(string route, IDictionary<string, object> parameters) =>
        _navigationService.GoToAsync(route, parameters);

    private void NotifyCollectionStateChanged()
    {
        OnPropertyChanged(nameof(HasPhotos));
        OnPropertyChanged(nameof(ShowPlaceholder));
        OnPropertyChanged(nameof(HasMultiplePhotos));
        OnPropertyChanged(nameof(Has360Photos));
        OnPropertyChanged(nameof(IsSelectedPhoto360));
        OnPropertyChanged(nameof(PhotoCounterText));
    }
}
