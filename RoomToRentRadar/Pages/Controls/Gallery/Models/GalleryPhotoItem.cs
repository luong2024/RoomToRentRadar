using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;

namespace RoomToRentRadar.Pages.Controls.Gallery.Models;

/// <summary>
/// One item of the full-screen photo gallery (SCR-ROOM-02/03, US03 AC1-AC2).
/// <see cref="IsPanoramaFallback"/> flattens a panorama to its still image after a viewer error (UC-04 A2).
/// </summary>
public sealed partial class GalleryPhotoItem : ObservableObject
{
    public GalleryPhotoItem(PhotoDto photo, int indexOneBased)
    {
        Photo = photo ?? throw new ArgumentNullException(nameof(photo));
        IndexOneBased = indexOneBased;
    }

    public PhotoDto Photo { get; }

    public int IndexOneBased { get; }

    public string ThumbUrl => Photo.ThumbUrl;

    public string MediumUrl => Photo.MediumUrl;

    public string OriginalUrl => Photo.OriginalUrl;

    public bool IsPanorama => Photo.Kind == PhotoKind.Panorama;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPanorama))]
    public partial bool IsPanoramaFallback { get; set; }

    public bool ShowPanorama => IsPanorama && !IsPanoramaFallback;
}
