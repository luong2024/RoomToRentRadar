using System.Collections.ObjectModel;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Services.Api;

namespace RoomToRentRadar.Features.Rooms
{
    /// <summary>
    /// US04 / T04.2: photo gallery and 360° viewer of one room, opened with "room-gallery-360?roomId={id}[&amp;tab=360]".
    /// Data comes only from the backend Web API (no local SQLite):
    ///   - photos and 360° photo: ApiPhotoGalleryClient → GET /api/rooms/{id}/photos (T04.1)
    ///   - title and rent:        IRoomListingRepository.GetByIdAsync → GET /api/rooms/{id} (T03.1)
    /// AC1: every photo of the room is shown in the carousel and the thumbnail strip (8+ supported).
    /// AC2: the 360° photo opens in a Pannellum viewer (WebView) that can be dragged and zoomed.
    /// AC3: remote images use UriImageSource with a 7-day disk cache; the last gallery is drawn at once from the
    ///      client's memory cache and then refreshed; the carousel loads images as they scroll into view.
    /// AC4: a placeholder is shown when the room has no photo (and a message when it has no 360° photo).
    /// </summary>
    public partial class PhotoGallery360PageModel : ObservableObject, IQueryAttributable
    {
        public const string PhotosTab = "Photos";
        public const string PanoramaTab = "360";

        private static readonly TimeSpan ImageCacheValidity = TimeSpan.FromDays(7);

        private readonly ApiPhotoGalleryClient _gallery;
        private readonly IRoomListingRepository _rooms;
        private readonly ILogger<PhotoGallery360PageModel> _logger;

        public PhotoGallery360PageModel(
            ApiPhotoGalleryClient gallery,
            IRoomListingRepository rooms,
            ILogger<PhotoGallery360PageModel> logger)
        {
            _gallery = gallery;
            _rooms = rooms;
            _logger = logger;
        }

        public int RoomId { get; private set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsPhotosTabSelected))]
        [NotifyPropertyChangedFor(nameof(Is360TabSelected))]
        public partial string SelectedTab { get; set; } = PhotosTab;

        public bool IsPhotosTabSelected => SelectedTab == PhotosTab;
        public bool Is360TabSelected => SelectedTab == PanoramaTab;

        [ObservableProperty]
        public partial string RoomTitle { get; set; } = "Ảnh phòng trọ";

        [ObservableProperty]
        public partial string MonthlyRentFormatted { get; set; } = string.Empty;

        /// <summary>2D photos in display order (CarouselView + thumbnail strip).</summary>
        public ObservableCollection<ImageSource> Photos { get; } = [];

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CurrentPhotoCounter))]
        public partial int CurrentPhotoIndex { get; set; }

        public string CurrentPhotoCounter => Photos.Count > 0 ? $"{CurrentPhotoIndex + 1} / {Photos.Count}" : "0 / 0";

        /// <summary>AC4: true → show the "no photo" placeholder instead of the carousel.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasPhotos))]
        public partial bool IsEmptyPhotos { get; set; }

        public bool HasPhotos => !IsEmptyPhotos && Photos.Count > 0;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasPanorama360))]
        public partial string Panorama360Url { get; set; } = string.Empty;

        public bool HasPanorama360 => !string.IsNullOrWhiteSpace(Panorama360Url);

        /// <summary>HTML page for the WebView (Pannellum viewer or a "no 360° photo" message).</summary>
        [ObservableProperty]
        public partial string PanoramaHtmlContent { get; set; } = string.Empty;

        [ObservableProperty]
        public partial bool IsBusy { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasError))]
        public partial string ErrorMessage { get; set; } = string.Empty;

        public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

        public void ApplyQueryAttributes(IDictionary<string, object> query)
        {
            if (query.TryGetValue("tab", out var tab))
            {
                SelectTab(tab?.ToString() ?? PhotosTab);
            }

            if (query.TryGetValue("roomId", out var value) && int.TryParse(value?.ToString(), out var roomId) && roomId > 0)
            {
                RoomId = roomId;
                _ = LoadMediaAsync();
            }
        }

        [RelayCommand]
        public void SelectTab(string tab)
        {
            SelectedTab = string.Equals(tab, PanoramaTab, StringComparison.OrdinalIgnoreCase) ? PanoramaTab : PhotosTab;
        }

        /// <summary>Draws the cached gallery at once (if any), then refreshes it from the API.</summary>
        [RelayCommand]
        public async Task LoadMediaAsync()
        {
            if (IsBusy || RoomId <= 0)
            {
                return;
            }

            if (_gallery.GetCached(RoomId) is { } cached)
            {
                ShowGallery(cached);
            }

            try
            {
                IsBusy = true;
                ErrorMessage = string.Empty;

                var galleryTask = _gallery.GetGalleryAsync(RoomId);
                var roomTask = LoadRoomHeaderAsync(RoomId);

                var gallery = await galleryTask;
                await roomTask;

                if (gallery is null)
                {
                    ShowGallery(new RoomGalleryResult(RoomId, [], null, false, false));
                    ErrorMessage = "Không tìm thấy phòng trọ.";
                    return;
                }

                ShowGallery(gallery);
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "Could not load gallery of room {RoomId}.", RoomId);
                ErrorMessage = ex.StatusCode is null or >= HttpStatusCode.InternalServerError
                    ? "Không kết nối được máy chủ. Vui lòng thử lại."
                    : ex.Message;
                if (Photos.Count == 0)
                {
                    IsEmptyPhotos = true;
                }
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        public void NextPhoto()
        {
            if (Photos.Count == 0) return;
            CurrentPhotoIndex = CurrentPhotoIndex < Photos.Count - 1 ? CurrentPhotoIndex + 1 : 0;
        }

        [RelayCommand]
        public void PreviousPhoto()
        {
            if (Photos.Count == 0) return;
            CurrentPhotoIndex = CurrentPhotoIndex > 0 ? CurrentPhotoIndex - 1 : Photos.Count - 1;
        }

        [RelayCommand]
        public void SelectPhoto(int index)
        {
            if (index >= 0 && index < Photos.Count)
            {
                CurrentPhotoIndex = index;
            }
        }

        [RelayCommand]
        public async Task GoBackAsync()
        {
            try
            {
                await Shell.Current.GoToAsync("..");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not navigate back from the gallery.");
            }
        }

        private void ShowGallery(RoomGalleryResult gallery)
        {
            Photos.Clear();
            foreach (var photo in gallery.Photos)
            {
                Photos.Add(ToImageSource(photo));
            }

            CurrentPhotoIndex = 0;
            OnPropertyChanged(nameof(CurrentPhotoCounter));
            IsEmptyPhotos = Photos.Count == 0;
            OnPropertyChanged(nameof(HasPhotos));

            Panorama360Url = gallery.Panorama?.Source ?? string.Empty;
            PanoramaHtmlContent = GeneratePannellumHtml(Panorama360Url, RoomTitle);
        }

        /// <summary>Title and rent for the header; a failure here does not hide the photos.</summary>
        private async Task LoadRoomHeaderAsync(int roomId)
        {
            try
            {
                var room = await _rooms.GetByIdAsync(roomId);
                if (room is not null)
                {
                    RoomTitle = room.Title;
                    MonthlyRentFormatted = $"{room.MonthlyRent:N0} đ/tháng";
                }
            }
            catch (HttpRequestException ex)
            {
                _logger.LogInformation(ex, "Room header of {RoomId} not loaded; showing photos only.", roomId);
            }
        }

        /// <summary>AC3: remote photos are cached on disk; bundled image names load from the app package.</summary>
        private static ImageSource ToImageSource(GalleryPhoto photo) =>
            photo.IsRemote
                ? new UriImageSource
                {
                    Uri = new Uri(photo.Source),
                    CachingEnabled = true,
                    CacheValidity = ImageCacheValidity,
                }
                : ImageSource.FromFile(photo.Source);

        /// <summary>
        /// AC2: Pannellum equirectangular viewer (drag to look around, pinch/scroll to zoom).
        /// Values are JavaScript-encoded so a URL or title can never break out of the script.
        /// </summary>
        public static string GeneratePannellumHtml(string panoramaUrl, string title)
        {
            if (string.IsNullOrWhiteSpace(panoramaUrl))
            {
                return """
                    <!DOCTYPE html>
                    <html><head><meta charset='utf-8'/><meta name='viewport' content='width=device-width, initial-scale=1.0'/>
                    <style>body { background: #121214; color: #9E9E9E; display: flex; align-items: center; justify-content: center; height: 100vh; margin: 0; font-family: sans-serif; text-align: center; }</style></head>
                    <body><div><h3>Chưa có ảnh 360°</h3><p>Chủ trọ chưa cập nhật ảnh toàn cảnh 360° cho phòng này.</p></div></body></html>
                    """;
            }

            string url = System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(panoramaUrl);
            string safeTitle = System.Text.Encodings.Web.JavaScriptEncoder.Default.Encode(title ?? string.Empty);

            return $$"""
                <!DOCTYPE html>
                <html>
                <head>
                    <meta charset='utf-8'/>
                    <meta name='viewport' content='width=device-width, initial-scale=1.0, maximum-scale=1.0, user-scalable=no'/>
                    <link rel='stylesheet' href='https://cdn.jsdelivr.net/npm/pannellum@2.5.6/build/pannellum.css'/>
                    <script src='https://cdn.jsdelivr.net/npm/pannellum@2.5.6/build/pannellum.js'></script>
                    <style>
                        html, body, #panorama { width: 100%; height: 100%; margin: 0; padding: 0; background: #000; overflow: hidden; }
                        .pnlm-load-button { background-color: rgba(13, 71, 161, 0.8) !important; }
                    </style>
                </head>
                <body>
                    <div id='panorama'></div>
                    <script>
                        pannellum.viewer('panorama', {
                            type: 'equirectangular',
                            panorama: '{{url}}',
                            autoLoad: true,
                            autoRotate: -2,
                            compass: true,
                            showControls: true,
                            title: '{{safeTitle}}',
                            author: 'ICTU Radar 360°'
                        });
                    </script>
                </body>
                </html>
                """;
        }
    }
}
