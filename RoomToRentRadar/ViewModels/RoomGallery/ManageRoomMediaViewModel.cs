using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Models.RoomGallery;
using RoomToRentRadar.Services.RoomGallery;

namespace RoomToRentRadar.ViewModels.RoomGallery;

public partial class ManageRoomMediaViewModel : ObservableObject
#if ANDROID || IOS || MACCATALYST || WINDOWS
    , IQueryAttributable
#endif
{
    public const long MaxPhotoSizeBytes = 10 * 1024 * 1024;

    private readonly IRoomMediaManagementService _mediaService;
    private readonly IRoomMediaFilePicker _filePicker;
    private readonly Func<string, IDictionary<string, object>?, Task>? _navigateAsync;
    private readonly Func<Task>? _closeAsync;

    public ObservableCollection<RoomPhotoModel> PanoramaPhotos { get; } = [];

    [ObservableProperty]
    public partial string RoomId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RoomTitle { get; set; } = "360° Room Photos";

    [ObservableProperty]
    public partial string PanoramaCaption { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasStatus { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    public bool CanInteract => !IsBusy;
    public bool HasPanoramaPhotos => PanoramaPhotos.Count > 0;
    public bool HasNoPanoramaPhotos => PanoramaPhotos.Count == 0;
    public string PanoramaCountText => $"{PanoramaPhotos.Count} 360° photo(s)";

    public ManageRoomMediaViewModel(
        IRoomMediaManagementService mediaService,
        IRoomMediaFilePicker filePicker,
        Func<string, IDictionary<string, object>?, Task>? navigateAsync = null,
        Func<Task>? closeAsync = null)
    {
        _mediaService = mediaService ?? throw new ArgumentNullException(nameof(mediaService));
        _filePicker = filePicker ?? throw new ArgumentNullException(nameof(filePicker));
        _navigateAsync = navigateAsync;
        _closeAsync = closeAsync;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("roomId", out var roomIdObj) && roomIdObj is string roomId && !string.IsNullOrWhiteSpace(roomId))
        {
            RoomId = Uri.UnescapeDataString(roomId.Trim());
        }

        if (query.TryGetValue("title", out var titleObj) && titleObj is string title && !string.IsNullOrWhiteSpace(title))
        {
            RoomTitle = Uri.UnescapeDataString(title.Trim());
        }

        if (!string.IsNullOrWhiteSpace(RoomId))
        {
            _ = LoadAsync();
        }
    }

    [RelayCommand]
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(RoomId) || IsBusy)
        {
            return;
        }

        try
        {
            IsBusy = true;
            ClearMessages();

            var result = await _mediaService.GetManagedGalleryAsync(RoomId, cancellationToken);
            if (!result.IsSuccess || result.Data is null)
            {
                SetError(result.ErrorMessage ?? "Could not load room media.");
                return;
            }

            ApplyGallery(result.Data);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task Upload360PhotoAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(RoomId) || IsBusy)
        {
            return;
        }

        ClearMessages();

        PickedRoomMediaFile? picked;
        try
        {
            picked = await _filePicker.PickPanoramaImageAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            SetError($"Could not open file picker: {ex.Message}");
            return;
        }

        if (picked is null)
        {
            return;
        }

        var ext = Path.GetExtension(picked.FileName ?? string.Empty).ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png"))
        {
            SetError("Please select a JPG or PNG equirectangular 360° image.");
            return;
        }

        if (picked.SizeBytes > MaxPhotoSizeBytes)
        {
            SetError("360° photo must be 10 MB or smaller.");
            return;
        }

        try
        {
            IsBusy = true;
            await using var stream = await picked.OpenReadStreamAsync();
            var result = await _mediaService.UploadPhotoAsync(
                RoomId,
                stream,
                picked.FileName ?? "panorama.jpg",
                picked.ContentType,
                is360: true,
                caption: string.IsNullOrWhiteSpace(PanoramaCaption) ? null : PanoramaCaption.Trim(),
                cancellationToken);

            if (!result.IsSuccess || result.Data is null)
            {
                SetError(result.ErrorMessage ?? "Could not upload 360° photo.");
                return;
            }

            PanoramaPhotos.Add(result.Data);
            NotifyPanoramaCollectionChanged();
            PanoramaCaption = string.Empty;
            SetStatus("360° photo uploaded successfully!");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            SetError($"Could not upload 360° photo: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task DeletePanoramaPhotoAsync(RoomPhotoModel? photo)
    {
        if (photo is null || string.IsNullOrWhiteSpace(RoomId) || IsBusy)
        {
            return;
        }

        try
        {
            IsBusy = true;
            ClearMessages();

            var result = await _mediaService.DeletePhotoAsync(RoomId, photo.Id);
            if (!result.IsSuccess)
            {
                SetError(result.ErrorMessage ?? "Could not delete 360° photo.");
                return;
            }

            PanoramaPhotos.Remove(photo);
            NotifyPanoramaCollectionChanged();
            SetStatus("360° photo deleted.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task PreviewPanoramaAsync(RoomPhotoModel? photo)
    {
        if (photo is null || string.IsNullOrWhiteSpace(photo.Url))
        {
            return;
        }

        var parameters = new Dictionary<string, object>
        {
            [RoomGalleryViewModel.PhotosQueryKey] = PanoramaPhotos.ToList(),
            [RoomGalleryViewModel.StartIndexQueryKey] = Math.Max(0, PanoramaPhotos.IndexOf(photo)),
            [RoomGalleryViewModel.RoomTitleQueryKey] = RoomTitle
        };

        await NavigateAsync(AppRoutes.PanoramaViewer, parameters);
    }

    [RelayCommand]
    public async Task GoBackAsync()
    {
        if (_closeAsync is not null)
        {
            await _closeAsync();
            return;
        }

        if (Shell.Current is not null)
        {
            await Shell.Current.GoToAsync("..");
        }
    }

    private void ApplyGallery(RoomGalleryModel gallery)
    {
        PanoramaPhotos.Clear();
        foreach (var photo in gallery.Photos.Where(p => p.Is360))
        {
            PanoramaPhotos.Add(photo);
        }

        NotifyPanoramaCollectionChanged();
    }

    private void NotifyPanoramaCollectionChanged()
    {
        OnPropertyChanged(nameof(HasPanoramaPhotos));
        OnPropertyChanged(nameof(HasNoPanoramaPhotos));
        OnPropertyChanged(nameof(PanoramaCountText));
    }

    private async Task NavigateAsync(string route, IDictionary<string, object> parameters)
    {
        if (_navigateAsync is not null)
        {
            await _navigateAsync(route, parameters);
            return;
        }

        if (Shell.Current is not null)
        {
            await Shell.Current.GoToAsync(route, parameters);
        }
    }

    private void ClearMessages()
    {
        HasError = false;
        ErrorMessage = string.Empty;
        HasStatus = false;
        StatusMessage = string.Empty;
    }

    private void SetError(string message)
    {
        HasStatus = false;
        StatusMessage = string.Empty;
        HasError = true;
        ErrorMessage = message;
    }

    private void SetStatus(string message)
    {
        HasError = false;
        ErrorMessage = string.Empty;
        HasStatus = true;
        StatusMessage = message;
    }
}
