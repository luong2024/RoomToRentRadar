using System.Globalization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Abstractions.Auth;
using RoomToRentRadar.Services.Api;

namespace RoomToRentRadar.Features.Map;

public sealed partial class MapPublishPageModel(
    IAuthService auth, ApiMapPublishClient client, ILogger<MapPublishPageModel> logger) : ObservableObject
{
    private const int MaxPhotos = 20;
    private IReadOnlyList<FileResult> _photos = [];
    private Guid _requestId;
    private int _id;
    private string? _version;
    private int _existingPhotoCount;
    private double _latitude;
    private double _longitude;
    private bool _positionConfirmed;

    public bool CanPublish => auth.CurrentUser?.Role is Constants.UserRoles.Landlord or Constants.UserRoles.Admin;
    public ObservableCollection<string> RoomTypes { get; } = ["Phòng khép kín", "Chung cư mini", "Ở ghép", "Nhà nguyên căn"];

    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _address = string.Empty;
    [ObservableProperty] private string _ward = string.Empty;
    [ObservableProperty] private string _rent = string.Empty;
    [ObservableProperty] private string _deposit = string.Empty;
    [ObservableProperty] private string _area = string.Empty;
    [ObservableProperty] private string _roomType = "Phòng khép kín";
    [ObservableProperty] private string _description = string.Empty;
    [ObservableProperty] private string _amenities = string.Empty;
    [ObservableProperty] private string _electricity = string.Empty;
    [ObservableProperty] private string _water = string.Empty;
    [ObservableProperty] private bool _sharedLandlord;
    [ObservableProperty] private bool _roomShare;
    [ObservableProperty] private bool _transfer;
    [ObservableProperty] private bool _broker;
    [ObservableProperty] private bool _pets;
    [ObservableProperty] private string _coordinates = string.Empty;
    [ObservableProperty] private HtmlWebViewSource? _positionMap;
    [ObservableProperty] private string _heading = "Đăng phòng từ bản đồ";
    [ObservableProperty] private string _photoStatus = string.Empty;
    [ObservableProperty] private string _notice = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    private bool _busy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    private bool _submitted;

    public bool CanEdit => !Busy && !Submitted;

    public void Prepare(double latitude, double longitude)
    {
        _requestId = Guid.NewGuid();
        _id = 0;
        _version = null;
        _existingPhotoCount = 0;
        Heading = "Đăng phòng từ bản đồ";
        Title = Address = Ward = Rent = Deposit = Area = Description = Amenities = Electricity = Water = Notice = string.Empty;
        RoomType = RoomTypes[0];
        SharedLandlord = RoomShare = Transfer = Broker = Pets = Submitted = false;
        _photos = [];
        PhotoStatus = $"Chọn 3–{MaxPhotos} ảnh JPG hoặc PNG, mỗi ảnh tối đa 10 MB.";
        _positionConfirmed = false;
        Coordinates = "Tìm địa chỉ hoặc xác nhận vị trí ghim.";
        PositionMap = PublishLocationMap.Create(latitude, longitude);
    }

    public void PrepareEdit(ManagedMapRoom room)
    {
        Prepare(room.Latitude, room.Longitude);
        if ((room.Latitude != 0 || room.Longitude != 0) &&
            room.Latitude is >= -90 and <= 90 && room.Longitude is >= -180 and <= 180)
            SetPosition(room.Latitude, room.Longitude, null);
        _id = room.Id;
        _version = room.Version;
        _existingPhotoCount = room.Photos.Length;
        Heading = $"Chỉnh sửa tin #{room.Id}";
        Title = room.Title;
        Address = room.Address;
        Ward = room.Ward;
        Rent = room.MonthlyRent.ToString(CultureInfo.InvariantCulture);
        Deposit = room.Deposit.ToString(CultureInfo.InvariantCulture);
        Area = room.Area.ToString("0.##", CultureInfo.InvariantCulture);
        if (!RoomTypes.Contains(room.RoomType)) RoomTypes.Add(room.RoomType);
        RoomType = room.RoomType;
        Description = room.Description;
        Electricity = room.Electricity;
        Water = room.Water;
        var amenities = room.Amenities.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        SharedLandlord = amenities.Remove("Chung chủ");
        RoomShare = amenities.Remove("Ở ghép");
        Transfer = amenities.Remove("Pass lại");
        Broker = amenities.Remove("Qua trung gian");
        Pets = amenities.Remove("Được nuôi thú cưng");
        Amenities = string.Join(", ", amenities);
        PhotoStatus = $"Đang giữ {_existingPhotoCount} ảnh. Chọn ảnh mới nếu muốn thay.";
        if (!string.IsNullOrWhiteSpace(room.ModerationNote)) Notice = room.ModerationNote;
    }

    public void SetPosition(double latitude, double longitude, string? address)
    {
        _latitude = latitude;
        _longitude = longitude;
        _positionConfirmed = true;
        Coordinates = string.Create(CultureInfo.InvariantCulture, $"Vị trí đã chọn: {latitude:F5}, {longitude:F5}");
        if (!string.IsNullOrWhiteSpace(address))
            Address = address.Length > 300 ? address[..300] : address;
    }

    [RelayCommand]
    private async Task PickPhotosAsync()
    {
        if (!CanEdit) return;
        try
        {
            Busy = true;
            var selection = await FilePicker.Default.PickMultipleAsync(new PickOptions
            {
                PickerTitle = "Chọn ảnh phòng",
                FileTypes = FilePickerFileType.Images
            });
            var chosen = selection?.Take(MaxPhotos + 1).ToArray() ?? [];
            if (chosen.Length == 0) return;
            if (chosen.Length is < 3 or > MaxPhotos)
            {
                Notice = $"Hãy chọn từ 3 đến {MaxPhotos} ảnh.";
                return;
            }
            foreach (var photo in chosen)
            {
                var extension = Path.GetExtension(photo.FileName).ToLowerInvariant();
                if (extension is not (".jpg" or ".jpeg" or ".png"))
                {
                    Notice = "Chỉ nhận ảnh JPG hoặc PNG.";
                    return;
                }
                await using var stream = await photo.OpenReadAsync();
                if (stream.CanSeek && stream.Length > 10L * 1024 * 1024)
                {
                    Notice = "Mỗi ảnh tối đa 10 MB.";
                    return;
                }
            }
            _photos = chosen;
            PhotoStatus = $"Đã chọn {_photos.Count} ảnh.";
            Notice = string.Empty;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not select listing photos.");
            Notice = "Chưa mở được ảnh. Hãy thử lại.";
        }
        finally { Busy = false; }
    }

    [RelayCommand]
    private async Task SubmitAsync()
    {
        if (!CanEdit || !CanPublish) return;
        if (Title.Trim().Length < 5 || string.IsNullOrWhiteSpace(Address) ||
            !TryNumber(Rent, out var rent) || rent is < 100_000 or > 100_000_000 ||
            !TryNumber(Deposit, out var deposit) || deposit is < 0 or > 100_000_000 ||
            !TryNumber(Area, out var area) || area is < 5 or > 500)
        {
            Notice = "Nhập tiêu đề, địa chỉ, giá thuê, tiền cọc và diện tích hợp lệ.";
            return;
        }
        if (!_positionConfirmed)
        {
            Notice = "Hãy tìm địa chỉ hoặc xác nhận vị trí ghim trước khi gửi.";
            return;
        }
        if (_photos.Count == 0 && _existingPhotoCount < 3)
        {
            Notice = "Cần ít nhất 3 ảnh phòng trước khi gửi.";
            return;
        }

        var labels = new List<string>();
        if (SharedLandlord) labels.Add("Chung chủ");
        if (RoomShare) labels.Add("Ở ghép");
        if (Transfer) labels.Add("Pass lại");
        if (Broker) labels.Add("Qua trung gian");
        if (Pets) labels.Add("Được nuôi thú cưng");
        var draft = new MapRoomDraft(_id, _version, _requestId, Title.Trim(), Address.Trim(), Ward.Trim(), rent, deposit, (double)area,
            RoomType, Description.Trim(), Amenities.Trim(), Electricity.Trim(), Water.Trim(), _latitude, _longitude, labels.ToArray());
        try
        {
            Busy = true;
            Notice = string.Empty;
            var published = await client.PublishAsync(draft, _photos);
            Submitted = true;
            Notice = $"Tin #{published.Id} đã được gửi và đang chờ duyệt.";
        }
        catch (HttpRequestException ex) when (ex.StatusCode is not null)
        {
            Notice = ex.Message;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not publish a listing from the map.");
            Notice = "Chưa nhận được xác nhận. Bạn có thể thử gửi lại tin này.";
        }
        finally { Busy = false; }
    }

    private static bool TryNumber(string text, out decimal value) =>
        decimal.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
}
