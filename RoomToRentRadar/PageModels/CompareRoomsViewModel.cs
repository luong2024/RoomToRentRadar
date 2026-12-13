using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// ViewModel cho màn hình so sánh tối đa 3 phòng trọ cạnh nhau (US10 / T10.1).
/// </summary>
public partial class CompareRoomsViewModel : ObservableObject
{
    public const int MaxCompareRooms = 3;

    private readonly IListingsService _listingsService;
    private bool _isPickerOpen, _isBusy, _hasError;
    private string _errorMessage = string.Empty, _bestValueSummaryText = string.Empty;
    private string _statusMessage = "Chọn tối đa 3 phòng quanh ICTU để so sánh cạnh nhau.";

    public CompareRoomsViewModel(IListingsService listingsService)
    {
        ArgumentNullException.ThrowIfNull(listingsService);
        _listingsService = listingsService;

        LoadAvailableRoomsCommand = new AsyncRelayCommand(LoadAvailableRoomsAsync);
        ToggleRoomPickerCommand = new RelayCommand(() => IsPickerOpen = !IsPickerOpen);
        AddRoomCommand = new RelayCommand<RoomComparisonItemModel>(AddRoom);
        RemoveRoomCommand = new RelayCommand<RoomComparisonItemModel>(RemoveRoom);
        ClearComparisonCommand = new RelayCommand(ClearComparison);
        ShareComparisonImageCommand = new AsyncRelayCommand(ShareComparisonImageAsync);
    }

    public event Func<Task>? ShareComparisonImageRequested;

    public ObservableCollection<RoomComparisonItemModel> ComparedRooms { get; } = [];
    public ObservableCollection<RoomComparisonItemModel> AvailableRooms { get; } = [];
    public ObservableCollection<ComparisonAttributeRowModel> ComparisonRows { get; } = [];

    public IAsyncRelayCommand LoadAvailableRoomsCommand { get; }
    public IRelayCommand ToggleRoomPickerCommand { get; }
    public IRelayCommand<RoomComparisonItemModel> AddRoomCommand { get; }
    public IRelayCommand<RoomComparisonItemModel> RemoveRoomCommand { get; }
    public IRelayCommand ClearComparisonCommand { get; }
    public IAsyncRelayCommand ShareComparisonImageCommand { get; }

    public RoomComparisonItemModel? Slot1 => ComparedRooms.Count >= 1 ? ComparedRooms[0] : null;
    public RoomComparisonItemModel? Slot2 => ComparedRooms.Count >= 2 ? ComparedRooms[1] : null;
    public RoomComparisonItemModel? Slot3 => ComparedRooms.Count >= 3 ? ComparedRooms[2] : null;

    public bool HasSlot1 => Slot1 is not null;
    public bool HasSlot2 => Slot2 is not null;
    public bool HasSlot3 => Slot3 is not null;
    public bool HasComparedRooms => ComparedRooms.Count > 0;
    public bool HasNoComparedRooms => ComparedRooms.Count == 0;
    public bool CanAddMoreRooms => ComparedRooms.Count < MaxCompareRooms;
    public bool HasBestValueSummary => ComparedRooms.Count >= 2 && !string.IsNullOrEmpty(BestValueSummaryText);
    public string CompareCountText => $"Đang so sánh {ComparedRooms.Count}/{MaxCompareRooms} phòng";

    public bool IsPickerOpen { get => _isPickerOpen; set => SetProperty(ref _isPickerOpen, value); }
    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
    public bool HasError { get => _hasError; private set => SetProperty(ref _hasError, value); }
    public string ErrorMessage { get => _errorMessage; private set => SetProperty(ref _errorMessage, value); }
    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }
    public string BestValueSummaryText { get => _bestValueSummaryText; private set { if (SetProperty(ref _bestValueSummaryText, value)) OnPropertyChanged(nameof(HasBestValueSummary)); } }

    public async Task LoadAvailableRoomsAsync()
    {
        if (IsBusy) return;

        try
        {
            IsBusy = true;
            HasError = false;
            ErrorMessage = string.Empty;

            AvailableRooms.Clear();
            var runningIndex = 0;
            const int maxPages = 10;
            for (var pageIndex = 1; pageIndex <= maxPages; pageIndex++)
            {
                var page = await _listingsService.GetListingsAsync("ictu-main", pageIndex, 50, "distance");
                foreach (var item in page.Items)
                {
                    var mapped = RoomComparisonItemModel.FromListingItem(item, runningIndex++);
                    mapped.IsInComparison = ComparedRooms.Any(c => string.Equals(c.Id, mapped.Id, StringComparison.OrdinalIgnoreCase));
                    AvailableRooms.Add(mapped);
                }

                if (!page.HasNextPage || page.Items.Count == 0)
                {
                    break;
                }
            }

            if (ComparedRooms.Count == 0 && AvailableRooms.Count > 0)
            {
                foreach (var seed in AvailableRooms.Take(2)) AddRoomInternal(seed);
                RebuildComparisonMatrix();
            }
            else
            {
                NotifySlotAndSummaryProperties();
            }

            StatusMessage = AvailableRooms.Count > 0
                ? $"Đã tải {AvailableRooms.Count} phòng quanh ICTU để đối chiếu."
                : "Chưa có phòng nào khả dụng để so sánh.";
        }
        catch (Exception ex)
        {
            HasError = true;
            ErrorMessage = $"Không thể tải danh sách phòng để so sánh: {ex.Message}";
            StatusMessage = "Lỗi tải dữ liệu phòng so sánh.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void AddRoom(RoomComparisonItemModel? room)
    {
        if (room is null) return;
        if (ComparedRooms.Any(r => string.Equals(r.Id, room.Id, StringComparison.OrdinalIgnoreCase)))
        {
            StatusMessage = "Phòng này đã có trong bảng so sánh.";
            return;
        }

        if (ComparedRooms.Count >= MaxCompareRooms)
        {
            StatusMessage = "Chỉ được so sánh tối đa 3 phòng cùng lúc. Hãy xóa bớt 1 phòng trước khi thêm.";
            return;
        }

        AddRoomInternal(room);
        RebuildComparisonMatrix();
        StatusMessage = $"Đã thêm \"{room.ShortTitle}\" ({ComparedRooms.Count}/{MaxCompareRooms} phòng).";
        if (ComparedRooms.Count >= MaxCompareRooms) IsPickerOpen = false;
    }

    private void AddRoomInternal(RoomComparisonItemModel room)
    {
        ComparedRooms.Add(room);
        room.IsInComparison = true;
        var inAvailable = AvailableRooms.FirstOrDefault(a => string.Equals(a.Id, room.Id, StringComparison.OrdinalIgnoreCase));
        if (inAvailable is not null) inAvailable.IsInComparison = true;
    }

    private void RemoveRoom(RoomComparisonItemModel? room)
    {
        if (room is null) return;
        var existing = ComparedRooms.FirstOrDefault(r => string.Equals(r.Id, room.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is null) return;

        ComparedRooms.Remove(existing);
        ResetRoomFlags(existing);

        var inAvailable = AvailableRooms.FirstOrDefault(a => string.Equals(a.Id, room.Id, StringComparison.OrdinalIgnoreCase));
        if (inAvailable is not null) inAvailable.IsInComparison = false;

        RebuildComparisonMatrix();
        StatusMessage = ComparedRooms.Count > 0
            ? $"Đã bỏ \"{existing.ShortTitle}\" khỏi bảng so sánh."
            : "Đã xóa hết phòng. Chọn phòng mới để so sánh.";
    }

    private void ClearComparison()
    {
        foreach (var room in ComparedRooms) ResetRoomFlags(room);
        foreach (var available in AvailableRooms) available.IsInComparison = false;

        ComparedRooms.Clear();
        RebuildComparisonMatrix();
        StatusMessage = "Đã xóa danh sách so sánh. Bấm \"Thêm phòng so sánh\" để chọn lại.";
    }

    private static void ResetRoomFlags(RoomComparisonItemModel room)
    {
        room.IsInComparison = false;
        room.IsBestRent = false;
        room.IsLargestArea = false;
        room.IsClosestToIctu = false;
        room.IsHighestSecurity = false;
    }

    private async Task ShareComparisonImageAsync()
    {
        if (ComparedRooms.Count < 2)
        {
            StatusMessage = "Cần chọn ít nhất 2 phòng để xuất ảnh so sánh.";
            return;
        }

        if (ShareComparisonImageRequested is not null) await ShareComparisonImageRequested.Invoke();
        StatusMessage = $"Sẵn sàng chia sẻ bảng so sánh {ComparedRooms.Count} phòng.";
    }

    private void RebuildComparisonMatrix()
    {
        ComparisonRows.Clear();
        var rows = RoomComparisonMatrixBuilder.ApplyHighlightsAndBuildRows(ComparedRooms, out var summary);
        foreach (var row in rows) ComparisonRows.Add(row);

        BestValueSummaryText = summary;
        NotifySlotAndSummaryProperties();
    }

    private void NotifySlotAndSummaryProperties()
    {
        OnPropertyChanged(nameof(Slot1));
        OnPropertyChanged(nameof(Slot2));
        OnPropertyChanged(nameof(Slot3));
        OnPropertyChanged(nameof(HasSlot1));
        OnPropertyChanged(nameof(HasSlot2));
        OnPropertyChanged(nameof(HasSlot3));
        OnPropertyChanged(nameof(HasComparedRooms));
        OnPropertyChanged(nameof(HasNoComparedRooms));
        OnPropertyChanged(nameof(CanAddMoreRooms));
        OnPropertyChanged(nameof(HasBestValueSummary));
        OnPropertyChanged(nameof(CompareCountText));
    }
}
