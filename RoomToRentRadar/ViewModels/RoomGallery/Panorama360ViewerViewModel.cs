using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models.RoomGallery;
using RoomToRentRadar.Services.RoomGallery;

namespace RoomToRentRadar.ViewModels.RoomGallery;

/// <summary>
/// Interactive 360° panorama viewer ViewModel (AC2).
/// Delegates HTML5/WebGL document construction to PanoramaViewerHtmlBuilder (SRP).
/// </summary>
public partial class Panorama360ViewerViewModel : ObservableObject, IQueryAttributable
{
    private readonly Func<string, Task>? _navigateBackAsync;

    public ObservableCollection<RoomPhotoModel> PanoramaPhotos { get; } = [];

    [ObservableProperty]
    public partial string RoomTitle { get; set; } = "360° Room View";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CounterText))]
    [NotifyPropertyChangedFor(nameof(CanGoPrevious))]
    [NotifyPropertyChangedFor(nameof(CanGoNext))]
    public partial int CurrentIndex { get; set; }

    [ObservableProperty]
    public partial string ViewerHtml { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsViewerVisible))]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    public bool IsViewerVisible => !HasError;

    public bool HasMultiplePanoramas => PanoramaPhotos.Count > 1;
    public bool CanGoPrevious => CurrentIndex > 0;
    public bool CanGoNext => CurrentIndex < PanoramaPhotos.Count - 1;
    public string CounterText => PanoramaPhotos.Count == 0 ? "0 / 0" : $"360° ({CurrentIndex + 1} / {PanoramaPhotos.Count})";

    public Panorama360ViewerViewModel(Func<string, Task>? navigateBackAsync = null)
    {
        _navigateBackAsync = navigateBackAsync;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        PanoramaPhotos.Clear();

        if (query.TryGetValue(RoomGalleryViewModel.RoomTitleQueryKey, out var titleObj) &&
            titleObj is string title &&
            !string.IsNullOrWhiteSpace(title))
        {
            RoomTitle = title;
        }

        if (query.TryGetValue(RoomGalleryViewModel.PhotosQueryKey, out var photosObj) &&
            photosObj is IEnumerable<RoomPhotoModel> incoming)
        {
            foreach (var photo in incoming.Where(p => p.Is360))
            {
                PanoramaPhotos.Add(photo);
            }
        }

        var startIndex = 0;
        if (query.TryGetValue(RoomGalleryViewModel.StartIndexQueryKey, out var idxObj) && idxObj is int idx)
        {
            startIndex = idx;
        }

        CurrentIndex = PanoramaPhotos.Count == 0 ? 0 : Math.Clamp(startIndex, 0, PanoramaPhotos.Count - 1);
        OnPropertyChanged(nameof(HasMultiplePanoramas));
        OnPropertyChanged(nameof(CounterText));
        OnPropertyChanged(nameof(CanGoPrevious));
        OnPropertyChanged(nameof(CanGoNext));
        LoadCurrentPanorama();
    }

    [RelayCommand]
    public void PreviousPanorama()
    {
        if (!CanGoPrevious)
        {
            return;
        }

        CurrentIndex--;
        LoadCurrentPanorama();
    }

    [RelayCommand]
    public void NextPanorama()
    {
        if (!CanGoNext)
        {
            return;
        }

        CurrentIndex++;
        LoadCurrentPanorama();
    }

    [RelayCommand]
    public void RetryLoad() => LoadCurrentPanorama();

    [RelayCommand]
    public async Task CloseAsync()
    {
        if (_navigateBackAsync is not null)
        {
            await _navigateBackAsync("..");
            return;
        }

        if (Shell.Current is not null)
        {
            await Shell.Current.GoToAsync("..");
        }
    }

    public void LoadCurrentPanorama()
    {
        if (PanoramaPhotos.Count == 0)
        {
            HasError = true;
            ErrorMessage = "No 360° panorama photo is available for this room.";
            ViewerHtml = string.Empty;
            return;
        }

        var current = PanoramaPhotos[Math.Clamp(CurrentIndex, 0, PanoramaPhotos.Count - 1)];
        if (!PanoramaViewerHtmlBuilder.IsValidImageUrl(current.Url))
        {
            HasError = true;
            ErrorMessage = "The 360° panorama URL is invalid or unsupported.";
            ViewerHtml = string.Empty;
            return;
        }

        HasError = false;
        ErrorMessage = string.Empty;
        ViewerHtml = PanoramaViewerHtmlBuilder.Build(current.Url, current.Caption);
    }
}
