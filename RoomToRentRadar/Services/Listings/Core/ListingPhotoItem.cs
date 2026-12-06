using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Services.Listings.Core;

/// <summary>
/// One photo tile of the photos step: the local copy, its server upload state (photoId + time)
/// and the display flags the XAML binds to (BR-MED-01..03, UC-30).
/// </summary>
public sealed partial class ListingPhotoItem : ObservableObject
{
    public string LocalId { get; set; } = Guid.NewGuid().ToString("N");

    public string LocalFilePath { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    public DateTime? UploadedAtUtc { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(CanRetry))]
    [NotifyPropertyChangedFor(nameof(IsUploaded))]
    [NotifyPropertyChangedFor(nameof(UploadStatusKey))]
    public partial PhotoUploadStatus UploadStatus { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUploaded))]
    [NotifyPropertyChangedFor(nameof(UploadStatusKey))]
    public partial string? UploadedPhotoId { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPanorama))]
    [NotifyPropertyChangedFor(nameof(CanBeCover))]
    public partial PhotoKind Kind { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(ErrorText))]
    public partial string? ErrorKey { get; set; }

    [ObservableProperty]
    public partial bool IsCover { get; set; }

    /// <summary>True only when the server id exists (BR-MED-03); a failed tile never counts for submit.</summary>
    public bool IsUploaded =>
        UploadStatus == PhotoUploadStatus.Uploaded && !string.IsNullOrWhiteSpace(UploadedPhotoId);

    public bool HasError =>
        ErrorKey is not null || UploadStatus is PhotoUploadStatus.Failed or PhotoUploadStatus.Expired;

    public bool CanRetry => UploadStatus is PhotoUploadStatus.Failed or PhotoUploadStatus.Expired;

    public bool IsPanorama => Kind == PhotoKind.Panorama;

    public bool CanBeCover => Kind == PhotoKind.Standard;

    public string UploadStatusKey => UploadStatus switch
    {
        PhotoUploadStatus.Queued => "ListingEditor_Status_Queued",
        PhotoUploadStatus.Uploading => "ListingEditor_Status_Uploading",
        PhotoUploadStatus.Uploaded => "ListingEditor_Status_Uploaded",
        PhotoUploadStatus.Failed => "ListingEditor_Status_Failed",
        PhotoUploadStatus.Expired => "ListingEditor_Status_Expired",
        _ => string.Empty
    };

    public string ErrorText => ErrorKey is null ? string.Empty : AppResources.GetString(ErrorKey);

    /// <summary>US15 / BR-I18N-02: re-raises the localized texts after an in-app language switch.</summary>
    public void NotifyLocalizedTextChanged()
    {
        OnPropertyChanged(nameof(UploadStatusKey));
        OnPropertyChanged(nameof(ErrorText));
    }
}
