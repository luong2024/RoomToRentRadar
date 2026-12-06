using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.ErrorHandling;
using RoomToRentRadar.Services.Interactions;
using RoomToRentRadar.Services.Navigation;
using RoomToRentRadar.Services.Storage;
using RoomToRentRadar.ViewModels;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Shared.Listings;

namespace RoomToRentRadar.ViewModels;

public enum RoomDetailState
{
    Initial,
    Loading,
    Content,
    Unavailable,
    NotFound,
    Error
}

public partial class RoomDetailViewModel : ObservableObject, IQueryAttributable
{
    public const string ListingIdQueryKey = "id";

    private const int SimilarRoomsLimit = 4;

    private static readonly IReadOnlyDictionary<AmenityCode, string> AmenityLabelsByCode =
        new Dictionary<AmenityCode, string>
        {
            [AmenityCode.Wifi] = "Wi-Fi",
            [AmenityCode.AirConditioner] = "Air conditioning",
            [AmenityCode.Parking] = "Parking",
            [AmenityCode.WashingMachine] = "Washing machine",
            [AmenityCode.Refrigerator] = "Refrigerator",
            [AmenityCode.Kitchen] = "Kitchen",
            [AmenityCode.PrivateBathroom] = "Private bathroom",
            [AmenityCode.Balcony] = "Balcony",
            [AmenityCode.Elevator] = "Elevator",
            [AmenityCode.Security] = "Security",
            [AmenityCode.Gym] = "Gym",
            [AmenityCode.Pool] = "Pool",
            [AmenityCode.PetAllowed] = "Pets allowed"
        };

    private static readonly IReadOnlyDictionary<AmenityCode, string> VietnameseAmenityLabelsByCode =
        new Dictionary<AmenityCode, string>
        {
            [AmenityCode.Wifi] = "Wi-Fi tốc độ cao",
            [AmenityCode.AirConditioner] = "Điều hòa",
            [AmenityCode.Parking] = "Chỗ để xe",
            [AmenityCode.WashingMachine] = "Máy giặt",
            [AmenityCode.Refrigerator] = "Tủ lạnh",
            [AmenityCode.Kitchen] = "Khu vực bếp",
            [AmenityCode.PrivateBathroom] = "WC riêng",
            [AmenityCode.Balcony] = "Ban công",
            [AmenityCode.Elevator] = "Thang máy",
            [AmenityCode.Security] = "An ninh 24/7",
            [AmenityCode.Gym] = "Phòng gym",
            [AmenityCode.Pool] = "Hồ bơi",
            [AmenityCode.PetAllowed] = "Cho nuôi thú cưng"
        };

    private readonly IListingsApiClient _apiClient;
    private readonly IPhotosApiClient _photosApiClient;
    private readonly IErrorHandler _errorHandler;
    private readonly INavigationService _navigationService;
    private readonly IFavouritesService _favouritesService;
    private readonly IUndoService _undoService;
    private readonly AuthService _authService;
    private readonly SynchronizationContext? _uiContext;

    private Guid? _listingId;
    private bool _authSubscribed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoadingVisible))]
    [NotifyPropertyChangedFor(nameof(IsContentVisible))]
    [NotifyPropertyChangedFor(nameof(IsUnavailableVisible))]
    [NotifyPropertyChangedFor(nameof(IsNotFoundVisible))]
    [NotifyPropertyChangedFor(nameof(IsErrorVisible))]
    [NotifyPropertyChangedFor(nameof(IsSignInPromptVisible))]
    [NotifyPropertyChangedFor(nameof(IsPhoneUnavailableVisible))]
    [NotifyPropertyChangedFor(nameof(IsReserveVisible))]
    public partial RoomDetailState State { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReserveVisible))]
    public partial ListingDetailDto? Listing { get; set; }

    [ObservableProperty]
    public partial string PostedOnText { get; set; }

    [ObservableProperty]
    public partial string UpdatedOnText { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; }

    [ObservableProperty]
    public partial string RoomTypeText { get; set; }

    [ObservableProperty]
    public partial string StatusDisplayText { get; set; }

    [ObservableProperty]
    public partial string RoomTypeDisplayText { get; set; }

    [ObservableProperty]
    public partial string BedroomsText { get; set; }

    [ObservableProperty]
    public partial string PhotoSource { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGalleryEmpty))]
    public partial bool IsGalleryLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGalleryEmpty))]
    public partial bool HasGalleryError { get; set; }

    [ObservableProperty]
    public partial GalleryPhotoItem? CoverPhoto { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<GalleryPhotoItem> PreviewThumbs { get; set; }

    [ObservableProperty]
    public partial string GalleryCountText { get; set; }

    [ObservableProperty]
    public partial string ViewAllText { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> AmenityDisplayLabels { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAmenities))]
    public partial IReadOnlyList<string> AmenityLabels { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRules))]
    public partial IReadOnlyList<string> Rules { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHouseRules))]
    [NotifyPropertyChangedFor(nameof(HouseRulesVersionText))]
    public partial HouseRulesDto? HouseRules { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPhoneVisible))]
    [NotifyPropertyChangedFor(nameof(IsSignInPromptVisible))]
    [NotifyPropertyChangedFor(nameof(IsPhoneUnavailableVisible))]
    public partial string LandlordPhone { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignInPromptVisible))]
    [NotifyPropertyChangedFor(nameof(IsPhoneUnavailableVisible))]
    public partial bool IsSignedIn { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSimilarRooms))]
    [NotifyPropertyChangedFor(nameof(HasSimilarStatusMessage))]
    public partial bool IsSimilarLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSimilarStatusMessage))]
    public partial string SimilarStatusMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavouriteGlyph))]
    [NotifyPropertyChangedFor(nameof(FavouriteIconSource))]
    public partial bool IsFavourite { get; set; }

    [ObservableProperty]
    public partial string PriceDisplayText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DepositDisplayText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AreaDisplayText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SecurityDisplayText { get; set; } = string.Empty;

    public RoomDetailViewModel(
        IListingsApiClient apiClient,
        IPhotosApiClient photosApiClient,
        IErrorHandler errorHandler,
        INavigationService navigationService,
        IFavouritesService favouritesService,
        IUndoService undoService,
        AuthService authService,
        RoomReportViewModel reportViewModel)
    {
        _apiClient = apiClient;
        _photosApiClient = photosApiClient;
        _errorHandler = errorHandler;
        _navigationService = navigationService;
        _favouritesService = favouritesService;
        _undoService = undoService;
        _authService = authService;
        Report = reportViewModel;
        Report.PropertyChanged += OnReportPropertyChanged;
        _uiContext = SynchronizationContext.Current;
        _authService.SessionChanged += OnSessionChanged;
        _authSubscribed = true;
        IsSignedIn = _authService.IsSignedIn;
        PostedOnText = string.Empty;
        UpdatedOnText = string.Empty;
        StatusText = string.Empty;
        RoomTypeText = string.Empty;
        StatusDisplayText = string.Empty;
        RoomTypeDisplayText = string.Empty;
        PhotoSource = "room_1.png";
        PreviewThumbs = [];
        GalleryCountText = string.Empty;
        ViewAllText = "Xem tất cả ảnh";
        AmenityLabels = [];
        AmenityDisplayLabels = [];
        Rules = [];
        HouseRules = null;
        LandlordPhone = string.Empty;
        SimilarStatusMessage = string.Empty;
    }

    public ObservableCollection<ListingSummaryDto> SimilarRooms { get; } = [];

    public ObservableCollection<GalleryPhotoItem> Photos { get; } = [];

    public PhotoLightboxViewModel Lightbox { get; } = new();

    public RoomReportViewModel Report { get; }

    public bool IsTabBarVisible => !Report.IsOpen;

    public string FavouriteGlyph => IsFavourite ? "♥" : "♡";

    public string FavouriteIconSource => IsFavourite ? "heart_filled.png" : "heart_outline.png";

    public bool HasDescription => !string.IsNullOrWhiteSpace(Listing?.Description);

    private void OnReportPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RoomReportViewModel.IsOpen))
            OnPropertyChanged(nameof(IsTabBarVisible));
    }

    public void AttachAuthSession()
    {
        if (!_authSubscribed)
        {
            _authService.SessionChanged += OnSessionChanged;
            _authSubscribed = true;
        }

        SyncContactAuthState();
    }

    public void DetachAuthSession()
    {
        if (!_authSubscribed)
            return;

        _authService.SessionChanged -= OnSessionChanged;
        _authSubscribed = false;
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (_uiContext is not null && SynchronizationContext.Current != _uiContext)
        {
            _uiContext.Post(_ => SyncContactAuthState(), null);
            return;
        }

        SyncContactAuthState();
    }

    private void SyncContactAuthState()
    {
        IsSignedIn = _authService.IsSignedIn;
        OnPropertyChanged(nameof(IsReportVisible));

        if (State != RoomDetailState.Content || _listingId is not { })
            return;

        if (IsSignedIn)
        {
            // A sign-in can happen while this page sits under the login page;
            // re-fetch so the phone unlocks without re-opening the room.
            _ = RefreshContactAsync(CancellationToken.None);
        }
        else
        {
            LandlordPhone = string.Empty;
        }
    }

    public bool IsLoadingVisible => State is RoomDetailState.Initial or RoomDetailState.Loading;

    public bool IsContentVisible => State == RoomDetailState.Content;

    public bool IsUnavailableVisible => State == RoomDetailState.Unavailable;

    public bool IsNotFoundVisible => State == RoomDetailState.NotFound;

    public bool IsErrorVisible => State == RoomDetailState.Error;

    public bool HasAmenities => AmenityLabels.Count > 0;

    public bool HasRules => Rules.Count > 0;

    public bool HasHouseRules => HouseRules is not null;

    public string HouseRulesVersionText => HouseRules is { } rules
        ? $"Phiên bản {rules.Version} · cập nhật {rules.UpdatedAt.ToLocalTime():dd/MM/yyyy HH:mm}"
        : string.Empty;

    public bool IsPhoneVisible => !string.IsNullOrEmpty(LandlordPhone);

    public bool IsSignInPromptVisible => IsContentVisible && !IsPhoneVisible && !IsSignedIn;

    public bool IsPhoneUnavailableVisible => IsContentVisible && !IsPhoneVisible && IsSignedIn;

    public bool IsReserveVisible => IsContentVisible && Listing is { Deposit: > 0 };

    public bool IsReportVisible => _authService.CurrentRole == AppUserRole.Student;

    public bool HasSimilarRooms => SimilarRooms.Count > 0;

    public bool HasPhotos => Photos.Count > 0;

    public bool IsGalleryEmpty => !IsGalleryLoading && !HasGalleryError && !HasPhotos;

    public bool HasPreviewThumbs => PreviewThumbs.Count > 0;

    public bool HasSimilarStatusMessage => !string.IsNullOrEmpty(SimilarStatusMessage) && !HasSimilarRooms;

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue(ListingIdQueryKey, out var value)
            && Guid.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out var listingId))
        {
            _listingId = listingId;

            // Shell applies query attributes before OnAppearing, but the order is not
            // guaranteed; start the load here and let OnAppearing act as a fallback.
            if (State == RoomDetailState.Initial)
                LoadCommand.Execute(null);

            return;
        }

        _listingId = null;
        State = RoomDetailState.NotFound;
    }

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (_listingId is not { } listingId || State == RoomDetailState.Loading)
            return;

        State = RoomDetailState.Loading;

        try
        {
            var result = await _apiClient.GetListingDetailAsync(listingId, cancellationToken);

            switch (result.Outcome)
            {
                case ListingDetailFetchOutcome.NotFound:
                    State = RoomDetailState.NotFound;
                    break;

                case ListingDetailFetchOutcome.Unavailable:
                    State = RoomDetailState.Unavailable;
                    await LoadSimilarRoomsAsync(listingId, cancellationToken);
                    break;

                default:
                    var detail = result.Detail
                        ?? throw new InvalidOperationException("The listing detail response was empty.");
                    ShowDetail(detail);
                    State = RoomDetailState.Content;
                    await RefreshFavouriteStateAsync(listingId, cancellationToken);
                    await RefreshContactAsync(cancellationToken);
                    await LoadGalleryAsync(listingId, cancellationToken);
                    break;
            }
        }
        catch (Exception ex)
        {
            State = RoomDetailState.Error;
            _errorHandler.HandleError(ex);
        }
    }

    [RelayCommand]
    private async Task RefreshContactAsync(CancellationToken cancellationToken)
    {
        if (State != RoomDetailState.Content || _listingId is not { } listingId)
            return;

        try
        {
            var result = await _apiClient.GetListingContactAsync(listingId, cancellationToken);
            LandlordPhone = result.Outcome == ListingContactFetchOutcome.Found
                ? result.Contact?.LandlordPhone ?? string.Empty
                : string.Empty;
        }
        catch (Exception)
        {
            // The contact card falls back to the sign-in prompt; the details stay usable.
            LandlordPhone = string.Empty;
        }
    }

    [RelayCommand]
    private void OpenReport()
    {
        if (Listing is { } listing)
            Report.Open(listing.Id, listing.Title);
    }

    [RelayCommand]
    private async Task OpenChatAsync()
    {
        if (Listing is not { } listing)
            return;

        try
        {
            await _navigationService.GoToListingChatAsync(listing.Id);
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
    }

    [RelayCommand]
    private async Task ShowLoginAsync()
    {
        try
        {
            await _navigationService.GoToLoginAsync();
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ReserveAsync(CancellationToken cancellationToken)
    {
        if (Listing is not { } listing)
            return;

        try
        {
            if (!await _authService.IsSignedInAsync(cancellationToken))
            {
                await _navigationService.GoToLoginAsync();
                return;
            }

            await _navigationService.GoToCheckoutAsync(listing.Id);
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ToggleFavouriteAsync(CancellationToken cancellationToken)
    {
        if (_listingId is not { } listingId)
            return;

        try
        {
            if (IsFavourite)
            {
                var removed = await _favouritesService.RemoveAsync(listingId, cancellationToken);
                IsFavourite = false;

                if (removed is not null)
                {
                    await _undoService.OfferRemovalUndoAsync(removed, cancellationToken);
                    IsFavourite = _favouritesService.IsFavourite(listingId);
                }
            }
            else
            {
                await _favouritesService.AddAsync(listingId, cancellationToken);
                IsFavourite = true;
            }
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task RefreshFavouriteAsync(CancellationToken cancellationToken)
    {
        // The session can change while this page sits in the back stack, e.g. after
        // signing in from the contact card; the report orb follows the new role.
        OnPropertyChanged(nameof(IsReportVisible));

        // Returning to a cached detail page must reflect changes made under the
        // same account elsewhere, e.g. after signing in or on another device.
        if (_listingId is not { } listingId || State != RoomDetailState.Content)
            return;

        await RefreshFavouriteStateAsync(listingId, cancellationToken);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task OpenSimilarRoomAsync(ListingSummaryDto listing)
    {
        try
        {
            await _navigationService.GoToRoomDetailAsync(listing.Id);
        }
        catch (Exception ex)
        {
            _errorHandler.HandleError(ex);
        }
    }

    [RelayCommand]
    private Task GoBackAsync() => _navigationService.GoBackAsync();

    [RelayCommand]
    private async Task RetryGalleryAsync(CancellationToken cancellationToken)
    {
        if (State != RoomDetailState.Content || _listingId is not { } listingId)
            return;

        await LoadGalleryAsync(listingId, cancellationToken);
    }

    [RelayCommand]
    private void OpenGallery(GalleryPhotoItem? photo) => Lightbox.OpenPhoto(photo);

    private async Task LoadGalleryAsync(Guid listingId, CancellationToken cancellationToken)
    {
        IsGalleryLoading = true;
        HasGalleryError = false;

        try
        {
            var result = await _photosApiClient.GetPhotosAsync(listingId, cancellationToken);
            Photos.Clear();

            if (result.Outcome == ListingPhotosFetchOutcome.Found)
            {
                foreach (var photo in result.Photos)
                {
                    Photos.Add(new GalleryPhotoItem(photo));
                }
            }

            ApplyGalleryState();
        }
        catch (Exception)
        {
            // The gallery is optional on the detail page: keep the listing usable
            // and offer a retry instead of failing the whole screen.
            Photos.Clear();
            HasGalleryError = true;
            ApplyGalleryState();
        }
        finally
        {
            IsGalleryLoading = false;
            OnPropertyChanged(nameof(IsGalleryEmpty));
        }
    }

    private void ApplyGalleryState()
    {
        Lightbox.SetPhotos(Photos.ToList());
        CoverPhoto = Photos.Count > 0 ? Photos[0] : null;

        if (CoverPhoto is not null)
        {
            // The gallery and the hero image share one fetch of the photos endpoint.
            PhotoSource = CoverPhoto.FullUrl;
        }

        PreviewThumbs = Photos.Skip(1).Take(4).ToList();
        GalleryCountText = Photos.Count == 1 ? "1 ảnh" : $"{Photos.Count} ảnh";
        ViewAllText = Photos.Count == 0 ? "Xem tất cả ảnh" : $"Xem tất cả {Photos.Count} ảnh";
        OnPropertyChanged(nameof(HasPhotos));
        OnPropertyChanged(nameof(HasPreviewThumbs));
        OnPropertyChanged(nameof(IsGalleryEmpty));
    }

    private void ShowDetail(ListingDetailDto detail)
    {
        Listing = detail;
        PostedOnText = FormatDate(detail.CreatedAt);
        UpdatedOnText = FormatDate(detail.UpdatedAt);
        StatusText = detail.Status switch
        {
            ListingStatus.Draft => "Draft",
            ListingStatus.Published => "Available",
            ListingStatus.Hidden => "Hidden",
            ListingStatus.Removed => "Removed",
            _ => detail.Status.ToString()
        };
        RoomTypeText = detail.RoomType switch
        {
            RoomType.Studio => "Studio",
            RoomType.House => "House",
            RoomType.SharedRoom => "Shared room",
            RoomType.SingleRoom => "Single room",
            _ => "Apartment"
        };
        AmenityLabels = detail.Amenities
            .Select(code => AmenityLabelsByCode.TryGetValue(code, out var label) ? label : code.ToString())
            .ToList();
        StatusDisplayText = detail.Status switch
        {
            ListingStatus.Draft => "Bản nháp",
            ListingStatus.Published => "●  Còn trống",
            ListingStatus.Hidden => "Đã ẩn",
            ListingStatus.Removed => "Đã gỡ",
            _ => "●  Còn trống"
        };
        RoomTypeDisplayText = detail.RoomType switch
        {
            RoomType.Studio => "Phòng Studio",
            RoomType.House => "Nhà nguyên căn",
            RoomType.SharedRoom => "Ở ghép",
            RoomType.SingleRoom => "Phòng đơn",
            _ => "Căn hộ"
        };
        BedroomsText = detail.Bedrooms > 0 ? $"{detail.Bedrooms} PN" : "Studio";
        PhotoSource = $"room_{detail.Id.ToByteArray()[0] % 3 + 1}.png";
        var vi = CultureInfo.GetCultureInfo("vi-VN");
        PriceDisplayText = $"{detail.Price.ToString("N0", vi)} đ";
        DepositDisplayText = detail.Deposit > 0 ? $"{detail.Deposit.ToString("N0", vi)} đ" : "Thỏa thuận";
        AreaDisplayText = $"{detail.AreaM2.ToString("0.#", vi)} m²";
        var sec = RoomSecurityScore.Calculate(detail.Amenities);
        SecurityDisplayText = $"{sec.Score}/100 · {sec.Band}";
        OnPropertyChanged(nameof(HasDescription));
        AmenityDisplayLabels = detail.Amenities
            .Select(code => VietnameseAmenityLabelsByCode.TryGetValue(code, out var label) ? label : code.ToString())
            .ToList();
        Rules = detail.Rules.ToList();
        HouseRules = detail.HouseRules;
        LandlordPhone = string.Empty;
    }

    private async Task RefreshFavouriteStateAsync(Guid listingId, CancellationToken cancellationToken)
    {
        try
        {
            await _favouritesService.RefreshAsync(cancellationToken);
            IsFavourite = _favouritesService.IsFavourite(listingId);
        }
        catch (Exception)
        {
            // The heart falls back to its empty state; the details stay usable.
            IsFavourite = false;
        }
    }

    private async Task LoadSimilarRoomsAsync(Guid listingId, CancellationToken cancellationToken)
    {
        SimilarRooms.Clear();
        SimilarStatusMessage = string.Empty;
        IsSimilarLoading = true;

        try
        {
            var rooms = await _apiClient.GetSimilarListingsAsync(
                listingId,
                SimilarRoomsLimit,
                cancellationToken);

            foreach (var room in rooms)
            {
                SimilarRooms.Add(room);
            }

            SimilarStatusMessage = SimilarRooms.Count == 0
                ? "No similar rooms are available right now."
                : string.Empty;
        }
        catch (Exception)
        {
            SimilarStatusMessage = "Could not load similar rooms.";
        }
        finally
        {
            IsSimilarLoading = false;
            OnPropertyChanged(nameof(HasSimilarRooms));
            OnPropertyChanged(nameof(HasSimilarStatusMessage));
        }
    }

    private static string FormatDate(DateTime value)
        => value.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}
