using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.Models.Contracts;
using RoomToRentRadar.Services;
using RoomToRentRadar.Utilities;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// ViewModel màn Chi tiết phòng trọ &amp; phòng tương tự khi hết phòng (US02 / T02.2).
/// </summary>
public class RoomDetailViewModel : ObservableObject
{
    public const double IctuLatitude = 21.5850;
    public const double IctuLongitude = 105.8066;

    private readonly IRoomDetailService _roomDetailService;
    private readonly IAppNavigationService? _navigationService;

    private bool _isAvailable = true, _isAuthenticated, _isBusy, _isFromLiveApi, _hasError, _isVerified = true;
    private string _errorMessage = string.Empty, _roomId = "room-2026-001", _campusId = "ictu-main";
    private string _title = string.Empty, _description = string.Empty, _roomType = string.Empty, _address = string.Empty;
    private decimal _rent, _deposit;
    private double _area, _securityScore = 4.5;
    private int _distanceMeters = 400;
    private string _landlordName = string.Empty, _rawLandlordPhone = "0987654321", _maskedOrApiLandlordPhone = string.Empty;
    private DateTimeOffset _updatedAt = DateTimeOffset.UtcNow;
    private string _unavailableMessage = RoomDetailDisplayHelper.DefaultUnavailableMessage;
    private string _heroImageUrl = RoomPhotoFallbackProvider.ResolveRoomPhotoUrl("room-2026-001", null, 900, 600);
    private HouseRulesDetailModel _houseRules = new();
    private string? _panoramaUrl;
    private int _loadVersion;

    public RoomDetailViewModel(
        IRoomDetailService roomDetailService,
        IAppNavigationService? navigationService = null,
        CommuteViewModel? commute = null)
    {
        ArgumentNullException.ThrowIfNull(roomDetailService);
        _roomDetailService = roomDetailService;
        _navigationService = navigationService;
        Commute = commute;

        ContactOrSignInCommand = new AsyncRelayCommand(ContactOrSignInAsync);
        ToggleAvailabilityPreviewCommand = new AsyncRelayCommand(ToggleAvailabilityPreviewAsync);
        SelectSimilarRoomCommand = new AsyncRelayCommand<SimilarRoomItemDto>(SelectSimilarRoomAsync);
        RetryLoadCommand = new AsyncRelayCommand(() => LoadRoomDetailAsync(RoomId));
        SelectPhotoCommand = new RelayCommand<RoomPhotoItem>(SelectPhoto);

        _ = LoadRoomDetailAsync("room-2026-001");
    }

    public string HeroImageUrl { get => _heroImageUrl; set => SetProperty(ref _heroImageUrl, value); }
    public CommuteViewModel? Commute { get; }

    public string? PanoramaUrl
    {
        get => _panoramaUrl;
        private set
        {
            if (SetProperty(ref _panoramaUrl, value))
                OnPropertyChanged(nameof(HasPanorama));
        }
    }

    public bool HasPanorama => !string.IsNullOrWhiteSpace(PanoramaUrl);
    public bool IsUnavailable => !IsAvailable;
    public string AvailabilityBadgeText => IsAvailable ? "Đang còn trống" : "Đã cho thuê";
    public string AvailabilityToggleButtonText => IsAvailable ? "Thử chế độ: Hết phòng" : "Thử chế độ: Còn trống";
    public string AuthStatusBadgeText => IsAuthenticated ? "Đã xác thực sinh viên ICTU" : "Chưa đăng nhập • Đang ẩn SĐT";
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public bool HasError { get => _hasError; private set => SetProperty(ref _hasError, value); }
    public string ErrorMessage { get => _errorMessage; private set => SetProperty(ref _errorMessage, value); }
    public string RoomId { get => _roomId; set => SetProperty(ref _roomId, value); }
    public string CampusId { get => _campusId; set => SetProperty(ref _campusId, value); }
    public string Title { get => _title; set => SetProperty(ref _title, value); }
    public string Description { get => _description; set => SetProperty(ref _description, value); }
    public string RoomType { get => _roomType; set => SetProperty(ref _roomType, value); }
    public string Address { get => _address; set => SetProperty(ref _address, value); }
    public bool IsVerified { get => _isVerified; set => SetProperty(ref _isVerified, value); }
    public string UnavailableMessage { get => _unavailableMessage; set => SetProperty(ref _unavailableMessage, value); }
    public HouseRulesDetailModel HouseRules { get => _houseRules; set => SetProperty(ref _houseRules, value); }

    public bool IsAvailable
    {
        get => _isAvailable;
        set
        {
            if (!SetProperty(ref _isAvailable, value)) return;
            OnPropertyChanged(nameof(IsUnavailable));
            OnPropertyChanged(nameof(AvailabilityBadgeText));
            OnPropertyChanged(nameof(AvailabilityToggleButtonText));
        }
    }

    public bool IsAuthenticated
    {
        get => _isAuthenticated;
        set
        {
            if (!SetProperty(ref _isAuthenticated, value)) return;
            OnPropertyChanged(nameof(LandlordContactButtonText));
            OnPropertyChanged(nameof(DisplayedLandlordPhone));
            OnPropertyChanged(nameof(AuthStatusBadgeText));
        }
    }

    public bool IsFromLiveApi { get => _isFromLiveApi; private set { if (SetProperty(ref _isFromLiveApi, value)) OnPropertyChanged(nameof(DataSourceBadgeText)); } }
    public string DataSourceBadgeText => IsFromLiveApi ? "API T02.1 trực tuyến" : "Dữ liệu mẫu Offline";

    public decimal Rent { get => _rent; set { if (SetProperty(ref _rent, value)) OnPropertyChanged(nameof(FormattedRent)); } }
    public decimal Deposit { get => _deposit; set { if (SetProperty(ref _deposit, value)) OnPropertyChanged(nameof(FormattedDeposit)); } }
    public double Area { get => _area; set { if (SetProperty(ref _area, value)) OnPropertyChanged(nameof(FormattedArea)); } }
    public double SecurityScore { get => _securityScore; set { if (SetProperty(ref _securityScore, value)) OnPropertyChanged(nameof(FormattedSecurityScore)); } }
    public DateTimeOffset UpdatedAt { get => _updatedAt; set { if (SetProperty(ref _updatedAt, value)) OnPropertyChanged(nameof(FormattedUpdatedAt)); } }

    public int DistanceMeters
    {
        get => _distanceMeters;
        set
        {
            if (!SetProperty(ref _distanceMeters, value)) return;
            OnPropertyChanged(nameof(FormattedDistance));
            OnPropertyChanged(nameof(CommuteEstimateText));
        }
    }

    public string LandlordName
    {
        get => _landlordName;
        set
        {
            if (!SetProperty(ref _landlordName, value)) return;
            OnPropertyChanged(nameof(LandlordContactButtonText));
            OnPropertyChanged(nameof(LandlordInitials));
        }
    }

    public string RawLandlordPhone
    {
        get => _rawLandlordPhone;
        set
        {
            if (!SetProperty(ref _rawLandlordPhone, value)) return;
            OnPropertyChanged(nameof(LandlordContactButtonText));
            OnPropertyChanged(nameof(DisplayedLandlordPhone));
        }
    }

    public ObservableCollection<string> Amenities { get; } = [];
    public ObservableCollection<AmenityChipItem> AmenityChips { get; } = [];
    public ObservableCollection<RoomPhotoItem> RoomPhotos { get; } = [];
    public ObservableCollection<SimilarRoomItemDto> SimilarRooms { get; } = [];

    public string FormattedRent => RoomDetailMapper.FormatCurrency(Rent);
    public string FormattedDeposit => RoomDetailMapper.FormatCurrency(Deposit);
    public string FormattedArea => $"{Area:0.#} m²";
    public string FormattedDistance => RoomDetailMapper.FormatDistance(DistanceMeters);
    public string CommuteEstimateText => RoomDetailMapper.FormatCommuteEstimate(DistanceMeters);
    public string FormattedSecurityScore => $"{SecurityScore:0.0} An ninh";
    public string FormattedUpdatedAt => $"Cập nhật: {UpdatedAt:dd/MM/yyyy HH:mm}";
    public string LandlordInitials => RoomDetailMapper.FormatInitials(LandlordName);

    public string DisplayedLandlordPhone => IsAuthenticated
        ? RawLandlordPhone
        : (!string.IsNullOrWhiteSpace(_maskedOrApiLandlordPhone) ? _maskedOrApiLandlordPhone : RoomDetailDisplayHelper.MaskPhone(RawLandlordPhone));

    public string LandlordContactButtonText => IsAuthenticated
        ? $"Gọi ngay • {RawLandlordPhone}"
        : "Đăng nhập để xem SĐT chủ trọ";

    public IAsyncRelayCommand ContactOrSignInCommand { get; }
    public IAsyncRelayCommand ToggleAvailabilityPreviewCommand { get; }
    public IAsyncRelayCommand<SimilarRoomItemDto> SelectSimilarRoomCommand { get; }
    public IAsyncRelayCommand RetryLoadCommand { get; }
    public IRelayCommand<RoomPhotoItem> SelectPhotoCommand { get; }

    public async Task ApplyNavigationParametersAsync(IDictionary<string, object> query)
    {
        var targetRoomId = query.TryGetValue("id", out var idObj) && idObj is string idStr && !string.IsNullOrWhiteSpace(idStr)
            ? idStr
            : RoomId;

        if (TryParseBoolQuery(query, "isAuthenticated", out var parsedAuth)) IsAuthenticated = parsedAuth;
        bool? forceAvailable = TryParseBoolQuery(query, "isAvailable", out var parsedAvail) ? parsedAvail : null;

        await LoadRoomDetailAsync(targetRoomId, forceAvailable);
    }

    public async Task LoadRoomDetailAsync(
        string roomId,
        bool? forceAvailable = null,
        CancellationToken cancellationToken = default)
    {
        var targetRoomId = string.IsNullOrWhiteSpace(roomId) ? "room-2026-001" : roomId.Trim();
        var loadVersion = ++_loadVersion;

        try
        {
            IsBusy = true;
            HasError = false;
            ErrorMessage = string.Empty;

            var fetchResult = await _roomDetailService.GetRoomDetailAsync(targetRoomId, IsAuthenticated, cancellationToken);
            if (loadVersion != _loadVersion)
                return;

            IsFromLiveApi = fetchResult.IsFromLiveApi;

            if (fetchResult.Detail is null)
            {
                HasError = true;
                ErrorMessage = $"Không tìm thấy thông tin chi tiết cho phòng '{targetRoomId}'.";
                SimilarRooms.Clear();
                return;
            }

            var detail = fetchResult.Detail;
            ApplyDetailContract(detail, forceAvailable);

            if (Commute is not null)
            {
                var coordinates = detail.Location?.Coordinates;
                double? latitude = coordinates is { Length: >= 2 } ? coordinates[1] : null;
                double? longitude = coordinates is { Length: >= 2 } ? coordinates[0] : null;
                await Commute.LoadForListingAsync(detail.Id, latitude, longitude, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Ignore valid cancellation
        }
        catch (Exception) when (loadVersion != _loadVersion)
        {
            // The newer request owns the page state.
        }
        catch (Exception ex)
        {
            HasError = true;
            ErrorMessage = $"Không thể tải chi tiết phòng trọ: {ex.Message}";
        }
        finally
        {
            if (loadVersion == _loadVersion)
                IsBusy = false;
        }
    }

    public static int CalculateDistanceMeters(double lat1, double lng1, double lat2, double lng2) =>
        RoomDetailMapper.CalculateDistanceMeters(lat1, lng1, lat2, lng2);

    private void ApplyDetailContract(ListingDetailContract dto, bool? forceAvailable)
    {
        RoomId = dto.Id;
        CampusId = dto.CampusId;
        Title = dto.Title;
        Description = dto.Description;
        Rent = dto.Rent;
        Deposit = dto.Deposit;
        Area = dto.Area;
        RoomType = dto.RoomType;
        Address = dto.Address;
        IsVerified = dto.IsVerified;
        SecurityScore = dto.SecurityScore > 0 ? dto.SecurityScore : 4.5;
        UpdatedAt = dto.UpdatedAt;
        DistanceMeters = RoomDetailMapper.ResolveDistanceMeters(dto, IctuLatitude, IctuLongitude);

        var effectiveAvailable = forceAvailable ?? dto.IsAvailable;
        IsAvailable = effectiveAvailable;
        UnavailableMessage = !string.IsNullOrWhiteSpace(dto.UnavailableMessage)
            ? dto.UnavailableMessage
            : (!effectiveAvailable ? RoomDetailDisplayHelper.DefaultUnavailableMessage : UnavailableMessage);

        HouseRules = RoomDetailMapper.MapHouseRules(dto.HouseRules);
        ApplyLandlordInfo(dto.Landlord);

        Amenities.Clear();
        AmenityChips.Clear();
        foreach (var chip in RoomDetailMapper.MapAmenityChips(dto.Amenities))
        {
            Amenities.Add(chip.Name);
            AmenityChips.Add(chip);
        }

        var (heroUrl, gallery) = RoomDetailMapper.BuildRoomPhotos(dto.Id, dto.Photos);
        HeroImageUrl = heroUrl;
        PanoramaUrl = dto.Photos.FirstOrDefault(photo => photo.Is360 && !string.IsNullOrWhiteSpace(photo.Url))?.Url;
        RoomPhotos.Clear();
        foreach (var photo in gallery) RoomPhotos.Add(photo);

        SimilarRooms.Clear();
        if (!effectiveAvailable && dto.SimilarRooms.Count > 0)
        {
            foreach (var sim in RoomDetailMapper.MapSimilarRooms(dto.SimilarRooms)) SimilarRooms.Add(sim);
        }
    }

    private void ApplyLandlordInfo(LandlordContract? landlord)
    {
        if (landlord is null) return;
        LandlordName = landlord.Name;

        if (!string.IsNullOrWhiteSpace(landlord.Phone) && !landlord.Phone.Contains('*'))
        {
            RawLandlordPhone = landlord.Phone;
            _maskedOrApiLandlordPhone = RoomDetailDisplayHelper.MaskPhone(landlord.Phone);
            return;
        }

        _maskedOrApiLandlordPhone = landlord.Phone;
        OnPropertyChanged(nameof(DisplayedLandlordPhone));
        OnPropertyChanged(nameof(LandlordContactButtonText));
    }

    private static bool TryParseBoolQuery(IDictionary<string, object> query, string key, out bool result)
    {
        result = false;
        if (!query.TryGetValue(key, out var raw)) return false;
        if (raw is bool b) { result = b; return true; }
        return bool.TryParse(raw?.ToString(), out result);
    }

    private void SelectPhoto(RoomPhotoItem? photo)
    {
        if (photo is null) return;
        HeroImageUrl = photo.ImageUrl;
        foreach (var item in RoomPhotos) item.IsSelected = ReferenceEquals(item, photo);
    }

    private async Task ContactOrSignInAsync()
    {
        if (!IsAuthenticated)
        {
            IsAuthenticated = true;
            var fetchResult = await _roomDetailService.GetRoomDetailAsync(RoomId, isAuthenticated: true);
            if (fetchResult.Detail?.Landlord is { } landlord && !string.IsNullOrWhiteSpace(landlord.Phone) && !landlord.Phone.Contains('*'))
            {
                RawLandlordPhone = landlord.Phone;
            }

            if (_navigationService is not null)
            {
                await _navigationService.ShowAlertAsync(
                    "Xác thực tài khoản thành công",
                    $"Đã mở khóa thông tin liên hệ!\nChủ trọ: {LandlordName}\nSố điện thoại: {RawLandlordPhone}",
                    "Tuyệt vời");
            }
            return;
        }

        if (_navigationService is not null)
        {
            await _navigationService.ShowAlertAsync("Kết nối Chủ trọ", $"Đang gọi cho {LandlordName} qua số {RawLandlordPhone}...", "Đóng");
        }
    }

    private async Task ToggleAvailabilityPreviewAsync() =>
        await LoadRoomDetailAsync(!IsAvailable ? "room-2026-001" : "room-2026-004");

    private async Task SelectSimilarRoomAsync(SimilarRoomItemDto? selectedRoom)
    {
        if (selectedRoom is not null) await LoadRoomDetailAsync(selectedRoom.Id);
    }
}
