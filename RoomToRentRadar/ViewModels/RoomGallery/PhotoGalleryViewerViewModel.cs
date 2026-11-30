using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RoomGallery;

namespace RoomToRentRadar.ViewModels.RoomGallery;

/// <summary>
/// Full-screen photo gallery lightbox ViewModel (AC1, AC3).
/// </summary>
public partial class PhotoGalleryViewerViewModel : ObservableObject, IQueryAttributable
{
    private readonly INavigationService _navigationService;

    public ObservableCollection<RoomPhotoModel> Photos { get; } = [];

    [ObservableProperty]
    public partial string RoomTitle { get; set; } = "Room gallery";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CounterText))]
    public partial int CurrentIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentCaption))]
    [NotifyPropertyChangedFor(nameof(HasCaption))]
    [NotifyPropertyChangedFor(nameof(IsCurrentPhoto360))]
    public partial RoomPhotoModel? CurrentPhoto { get; set; }

    public string CounterText => Photos.Count == 0 ? "0 / 0" : $"{CurrentIndex + 1} / {Photos.Count}";
    public string CurrentCaption => CurrentPhoto?.Caption ?? string.Empty;
    public bool HasCaption => !string.IsNullOrWhiteSpace(CurrentCaption);
    public bool IsCurrentPhoto360 => CurrentPhoto?.Is360 == true;

    public PhotoGalleryViewerViewModel(INavigationService navigationService)
    {
        ArgumentNullException.ThrowIfNull(navigationService);
        _navigationService = navigationService;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        Photos.Clear();

        if (query.TryGetValue(RoomGalleryViewModel.RoomTitleQueryKey, out var titleObj) &&
            titleObj is string title &&
            !string.IsNullOrWhiteSpace(title))
        {
            RoomTitle = title;
        }

        if (query.TryGetValue(RoomGalleryViewModel.PhotosQueryKey, out var photosObj) &&
            photosObj is IEnumerable<RoomPhotoModel> incomingPhotos)
        {
            foreach (var photo in incomingPhotos)
            {
                Photos.Add(photo);
            }
        }

        var startIndex = 0;
        if (query.TryGetValue(RoomGalleryViewModel.StartIndexQueryKey, out var idxObj) && idxObj is int idx)
        {
            startIndex = idx;
        }

        CurrentIndex = Photos.Count == 0 ? 0 : Math.Clamp(startIndex, 0, Photos.Count - 1);
        SyncCurrentPhoto();
        OnPropertyChanged(nameof(CounterText));
    }

    partial void OnCurrentIndexChanged(int value) => SyncCurrentPhoto();

    [RelayCommand]
    public async Task Open360ViewerAsync()
    {
        if (CurrentPhoto is not { Is360: true })
        {
            return;
        }

        var panoramas = Photos.Where(p => p.Is360).ToList();
        var startIndex = Math.Max(0, panoramas.IndexOf(CurrentPhoto));

        var parameters = new Dictionary<string, object>
        {
            [RoomGalleryViewModel.PhotosQueryKey] = panoramas,
            [RoomGalleryViewModel.StartIndexQueryKey] = startIndex,
            [RoomGalleryViewModel.RoomTitleQueryKey] = RoomTitle
        };

        await _navigationService.GoToAsync(AppRoutes.PanoramaViewer, parameters);
    }

    [RelayCommand]
    public Task CloseAsync() => _navigationService.GoToAsync("..");

    private void SyncCurrentPhoto()
    {
        if (Photos.Count == 0)
        {
            CurrentPhoto = null;
            return;
        }

        var clamped = Math.Clamp(CurrentIndex, 0, Photos.Count - 1);
        CurrentPhoto = Photos[clamped];
    }
}
