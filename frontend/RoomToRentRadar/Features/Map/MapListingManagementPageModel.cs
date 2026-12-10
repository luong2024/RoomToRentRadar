using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Abstractions.Auth;
using RoomToRentRadar.Services.Api;

namespace RoomToRentRadar.Features.Map;

public sealed partial class MapListingManagementPageModel(
    IAuthService auth, ApiMapPublishClient client, ILogger<MapListingManagementPageModel> logger) : ObservableObject
{
    private const int PageSize = 40;
    private int _pageIndex;
    private int _photoIndex;
    private int _photoLoadVersion;

    public bool CanModerate => auth.CurrentUser?.Role == Constants.UserRoles.Admin;
    public bool CanOpen => CanModerate || auth.CurrentUser?.Role == Constants.UserRoles.Landlord;

    [ObservableProperty] private IReadOnlyList<ManagedMapRoom> _rooms = [];
    [ObservableProperty] private string _notice = string.Empty;
    [ObservableProperty] private ImageSource? _photo;
    [ObservableProperty] private string _photoPosition = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInteract))]
    private bool _busy;

    public bool CanInteract => !Busy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Heading))]
    [NotifyPropertyChangedFor(nameof(ShowModerationActions))]
    [NotifyPropertyChangedFor(nameof(ShowOwnerActions))]
    [NotifyPropertyChangedFor(nameof(ShowMarkRented))]
    private bool _moderation;

    public string Heading => Moderation ? "Hàng chờ duyệt tin" : "Tin đăng của tôi";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowList))]
    [NotifyPropertyChangedFor(nameof(ShowDetail))]
    [NotifyPropertyChangedFor(nameof(ShowModerationActions))]
    [NotifyPropertyChangedFor(nameof(ShowOwnerActions))]
    [NotifyPropertyChangedFor(nameof(ShowMarkRented))]
    private ManagedMapRoom? _selectedRoom;

    public bool ShowList => SelectedRoom is null;
    public bool ShowDetail => SelectedRoom is not null;
    public bool ShowModerationActions => ShowDetail && Moderation;
    public bool ShowOwnerActions => ShowDetail && !Moderation;
    public bool ShowMarkRented => ShowOwnerActions && SelectedRoom?.Status == "Available";

    [ObservableProperty] private bool _hasNextPage;
    [ObservableProperty] private bool _hasPreviousPage;

    public void Reset()
    {
        _pageIndex = 0;
        Moderation = CanModerate;
        Notice = string.Empty;
        Rooms = [];
        OnPropertyChanged(nameof(CanModerate));
        CloseDetail();
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        if (Busy || !CanOpen) return;
        await LoadPageAsync();
    }

    [RelayCommand]
    private async Task ShowMineAsync()
    {
        if (Busy) return;
        Moderation = false;
        _pageIndex = 0;
        await LoadPageAsync();
    }

    [RelayCommand]
    private async Task ShowQueueAsync()
    {
        if (Busy || !CanModerate) return;
        Moderation = true;
        _pageIndex = 0;
        await LoadPageAsync();
    }

    [RelayCommand]
    private async Task NextPageAsync()
    {
        if (!Busy && HasNextPage)
        {
            _pageIndex++;
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    private async Task PreviousPageAsync()
    {
        if (!Busy && HasPreviousPage)
        {
            _pageIndex--;
            await LoadPageAsync();
        }
    }

    [RelayCommand]
    public void CloseDetail()
    {
        Interlocked.Increment(ref _photoLoadVersion);
        SelectedRoom = null;
        Photo = null;
        PhotoPosition = string.Empty;
    }

    public async Task OpenAsync(ManagedMapRoom room)
    {
        if (Busy) return;
        SelectedRoom = room;
        _photoIndex = 0;
        Notice = string.Empty;
        await LoadPhotoAsync();
    }

    [RelayCommand]
    private async Task MovePhotoAsync(string? direction)
    {
        if (SelectedRoom is not { Photos.Length: > 0 } room) return;
        _photoIndex = Math.Clamp(_photoIndex + (direction == "next" ? 1 : -1), 0, room.Photos.Length - 1);
        await LoadPhotoAsync();
    }

    [RelayCommand]
    private async Task ChangeStatusAsync(string status)
    {
        if (Busy || SelectedRoom is not { } room) return;
        var shell = Shell.Current;
        var note = string.Empty;
        if (status is "Rejected" or "ChangesRequested")
        {
            var reason = await shell.DisplayPromptAsync("Phản hồi cho người đăng", "Nhập lý do hoặc phần cần chỉnh sửa.",
                "Gửi", "Hủy", maxLength: 1000);
            if (reason is null) return;
            if (string.IsNullOrWhiteSpace(reason))
            {
                Notice = "Vui lòng nhập nội dung phản hồi.";
                return;
            }
            note = reason.Trim();
        }
        else if (!await shell.DisplayAlertAsync("Đổi trạng thái tin",
                     status switch
                     {
                         "Available" => "Duyệt tin và hiển thị công khai trên bản đồ?",
                         "Rented" => "Xác nhận phòng này đã được cho thuê?",
                         _ => "Tạm ngưng hiển thị tin đăng này?"
                     }, "Xác nhận", "Hủy"))
        {
            return;
        }

        try
        {
            Busy = true;
            await client.ChangeStatusAsync(room, status, note);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not update listing {RoomId}.", room.Id);
            Notice = ex is HttpRequestException { StatusCode: not null } ? ex.Message : "Chưa cập nhật được tin. Hãy thử lại.";
            return;
        }
        finally { Busy = false; }

        await LoadPageAsync();
        Notice = $"Đã cập nhật tin #{room.Id}.";
    }

    private async Task LoadPageAsync()
    {
        CloseDetail();
        try
        {
            Busy = true;
            Notice = string.Empty;
            Rooms = await client.GetManagedRoomsAsync(Moderation, _pageIndex);
            HasNextPage = Rooms.Count >= PageSize;
            HasPreviousPage = _pageIndex > 0;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not load the listing workspace.");
            Rooms = [];
            HasNextPage = HasPreviousPage = false;
            Notice = "Chưa tải được danh sách tin.";
        }
        finally { Busy = false; }
    }

    private async Task LoadPhotoAsync()
    {
        var version = Interlocked.Increment(ref _photoLoadVersion);
        Photo = null;
        if (SelectedRoom is not { Photos.Length: > 0 } room)
        {
            PhotoPosition = "Tin chưa có ảnh.";
            return;
        }

        PhotoPosition = $"Ảnh {_photoIndex + 1}/{room.Photos.Length}";
        try
        {
            var photo = await client.GetPhotoAsync(room.Id, room.Photos[_photoIndex]);
            if (version == _photoLoadVersion) Photo = photo;
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not get listing photo.");
            if (version == _photoLoadVersion) PhotoPosition += " · Chưa tải được ảnh";
        }
    }
}
