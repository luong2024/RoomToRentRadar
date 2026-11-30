using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Media;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Shared.Listings;

namespace RoomToRentRadar.ViewModels;

public partial class ListingPhotoManagerViewModel(
    IPhotosApiClient photosApiClient,
    IListingPhotoPicker photoPicker,
    INavigationService navigation) : ObservableObject, IQueryAttributable
{
    private Guid? _listingId;

    public ObservableCollection<GalleryPhotoItem> Photos { get; } = [];

    public PhotoLightboxViewModel Lightbox { get; } = new();

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PickPhotosCommand), nameof(PickPanoramaCommand))]
    public partial bool IsUploading { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    public bool HasPhotos => Photos.Count > 0;

    public bool IsEmpty => !IsLoading && Photos.Count == 0;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);

    public bool CanUpload => !IsUploading && Photos.Count < ListingPhotoRules.MaxPhotosPerListing;

    public string PhotoCountText => $"{Photos.Count}/{ListingPhotoRules.MaxPhotosPerListing} ảnh";

    public string UploadHintText =>
        $"Ảnh JPG hoặc PNG, tối đa {ListingPhotoRules.MaxFileBytes / (1024 * 1024)} MB mỗi ảnh. " +
        $"Mỗi lần chọn tối đa {ListingPhotoRules.MaxNewPhotosPerPick} ảnh, " +
        $"mỗi tin tối đa {ListingPhotoRules.MaxPhotosPerListing} ảnh.";

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        _listingId = query.TryGetValue("id", out var value)
            && Guid.TryParse(value?.ToString(), out var id)
                ? id
                : null;

        if (_listingId is null)
        {
            ErrorMessage = "Không xác định được tin đăng cần quản lý ảnh.";
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (_listingId is not { } listingId || IsLoading)
            return;

        IsLoading = true;
        ErrorMessage = string.Empty;

        try
        {
            var result = await photosApiClient.GetPhotosAsync(listingId, cancellationToken);
            Photos.Clear();

            switch (result.Outcome)
            {
                case ListingPhotosFetchOutcome.NotFound:
                    ErrorMessage = "Không tìm thấy tin đăng này.";
                    break;

                case ListingPhotosFetchOutcome.Unavailable:
                    ErrorMessage = "Tin đăng hiện không còn khả dụng.";
                    break;

                default:
                    foreach (var photo in result.Photos)
                    {
                        Photos.Add(new GalleryPhotoItem(photo));
                    }

                    break;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            ErrorMessage = "Chưa tải được thư viện ảnh. Kiểm tra kết nối mạng rồi thử lại.";
        }
        finally
        {
            IsLoading = false;
            RefreshPhotoState();
        }
    }

    [RelayCommand(CanExecute = nameof(CanUpload), AllowConcurrentExecutions = false)]
    private Task PickPhotosAsync(CancellationToken cancellationToken)
        => PickAndUploadAsync(ListingPhotoKind.Photo, cancellationToken);

    [RelayCommand(CanExecute = nameof(CanUpload), AllowConcurrentExecutions = false)]
    private Task PickPanoramaAsync(CancellationToken cancellationToken)
        => PickAndUploadAsync(ListingPhotoKind.Panorama, cancellationToken);

    [RelayCommand]
    private void OpenPhoto(GalleryPhotoItem? photo)
    {
        if (Photos.Count == 0)
            return;

        var index = photo is null ? 0 : Photos.IndexOf(photo);
        Lightbox.OpenCommand.Execute(index < 0 ? 0 : index);
    }

    [RelayCommand]
    private Task GoBackAsync() => navigation.GoBackAsync();

    private async Task PickAndUploadAsync(
        ListingPhotoKind kind,
        CancellationToken cancellationToken)
    {
        if (_listingId is not { } listingId || !CanUpload)
            return;

        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;

        ListingPhotoPickResult picked;
        try
        {
            picked = await photoPicker.PickAsync(Photos.Count, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            ErrorMessage = "Không thể chọn ảnh. Kiểm tra quyền truy cập và thử lại.";
            return;
        }

        try
        {
            if (picked.Photos.Count == 0)
            {
                if (!string.IsNullOrEmpty(picked.Error))
                {
                    ErrorMessage = picked.Error;
                }

                return;
            }

            IsUploading = true;

            var files = picked.Photos
                .Select(photo => new ListingPhotoUpload(
                    photo.FileName,
                    photo.ContentType,
                    () => Task.FromResult<Stream>(File.OpenRead(photo.Path))))
                .ToList();

            var result = await photosApiClient.UploadPhotosAsync(
                listingId,
                files,
                kind,
                cancellationToken);

            if (result.Outcome != ListingPhotosUploadOutcome.Uploaded)
            {
                ErrorMessage = DescribeUploadFailure(result.Outcome);
                return;
            }

            foreach (var photo in result.Photos)
            {
                Photos.Add(new GalleryPhotoItem(photo));
            }

            StatusMessage = kind == ListingPhotoKind.Panorama
                ? $"Đã tải lên {result.Photos.Count} ảnh 360°."
                : $"Đã tải lên {result.Photos.Count} ảnh.";

            if (!string.IsNullOrEmpty(picked.Error))
            {
                StatusMessage += $" {picked.Error}";
            }

            RefreshPhotoState();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            ErrorMessage = "Tải ảnh thất bại. Vui lòng thử lại.";
        }
        finally
        {
            foreach (var photo in picked.Photos)
            {
                TemporaryFile.TryDelete(photo.Path);
            }

            IsUploading = false;
        }
    }

    private void RefreshPhotoState()
    {
        Lightbox.SetPhotos(Photos.ToList());
        OnPropertyChanged(nameof(HasPhotos));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(HasStatus));
        OnPropertyChanged(nameof(CanUpload));
        OnPropertyChanged(nameof(PhotoCountText));
        PickPhotosCommand.NotifyCanExecuteChanged();
        PickPanoramaCommand.NotifyCanExecuteChanged();
    }

    private static string DescribeUploadFailure(ListingPhotosUploadOutcome outcome) => outcome switch
    {
        ListingPhotosUploadOutcome.Unauthorized => "Phiên đăng nhập đã hết hạn. Đăng nhập lại để tải ảnh.",
        ListingPhotosUploadOutcome.Forbidden => "Chỉ tài khoản chủ phòng mới được tải ảnh lên.",
        ListingPhotosUploadOutcome.ListingNotFound => "Không tìm thấy tin đăng hoặc bạn không phải chủ tin.",
        ListingPhotosUploadOutcome.ListingUnavailable => "Tin đăng hiện không còn khả dụng.",
        ListingPhotosUploadOutcome.InvalidPhoto => "Ảnh không hợp lệ. Chỉ nhận ảnh JPG hoặc PNG nguyên khung hình.",
        ListingPhotosUploadOutcome.PhotoLimitExceeded =>
            $"Tin đăng đã đạt tối đa {ListingPhotoRules.MaxPhotosPerListing} ảnh.",
        ListingPhotosUploadOutcome.PhotoTooLarge => "Mỗi ảnh chỉ được tối đa 10 MB.",
        ListingPhotosUploadOutcome.UnsupportedType => "Chỉ hỗ trợ ảnh JPG hoặc PNG.",
        _ => "Tải ảnh thất bại. Vui lòng thử lại."
    };

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatus));
}
