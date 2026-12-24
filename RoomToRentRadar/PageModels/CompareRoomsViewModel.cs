using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services;
using RoomToRentRadar.Utilities;

namespace RoomToRentRadar.PageModels;

/// <summary>
/// ViewModel cho màn hình so sánh tối đa 2 phòng trọ cạnh nhau + Đánh giá trực quan &amp; AI A vs B (US10/T10.1, US14/T14.2 &amp; US19/T19.2).
/// </summary>
public partial class CompareRoomsViewModel : ObservableObject
{
    public const int MaxCompareRooms = 2;

    private readonly IListingsService _listingsService;
    private readonly ICompareAiService _compareAiService;
    private bool _isPickerOpen, _isBusy, _hasError, _isAnalyzingAi;
    private string _errorMessage = string.Empty, _bestValueSummaryText = string.Empty;
    private string _statusMessage = "Chọn tối đa 2 phòng quanh ICTU để so sánh cạnh nhau.";
    private RoomComparisonAiVerdict? _aiVerdict;

    public CompareRoomsViewModel(
        IListingsService listingsService,
        ICompareAiService? compareAiService = null)
    {
        ArgumentNullException.ThrowIfNull(listingsService);
        _listingsService = listingsService;
        _compareAiService = compareAiService ?? new MockCompareAiService();

        LoadAvailableRoomsCommand = new AsyncRelayCommand(LoadAvailableRoomsAsync);
        ToggleRoomPickerCommand = new RelayCommand(() => IsPickerOpen = !IsPickerOpen);
        AddRoomCommand = new RelayCommand<RoomComparisonItemModel>(AddRoom);
        RemoveRoomCommand = new RelayCommand<RoomComparisonItemModel>(RemoveRoom);
        ClearComparisonCommand = new RelayCommand(ClearComparison);
        ShareComparisonImageCommand = new AsyncRelayCommand(ShareComparisonImageAsync);
        RefreshAiVerdictCommand = new AsyncRelayCommand(RefreshAiVerdictAsync);
    }

    public event Func<Task<bool>>? ShareComparisonImageRequested;

    public ObservableCollection<RoomComparisonItemModel> ComparedRooms { get; } = [];
    public ObservableCollection<RoomComparisonItemModel> AvailableRooms { get; } = [];
    public ObservableCollection<ComparisonAttributeRowModel> ComparisonRows { get; } = [];

    public IAsyncRelayCommand LoadAvailableRoomsCommand { get; }
    public IRelayCommand ToggleRoomPickerCommand { get; }
    public IRelayCommand<RoomComparisonItemModel> AddRoomCommand { get; }
    public IRelayCommand<RoomComparisonItemModel> RemoveRoomCommand { get; }
    public IRelayCommand ClearComparisonCommand { get; }
    public IAsyncRelayCommand ShareComparisonImageCommand { get; }
    public IAsyncRelayCommand RefreshAiVerdictCommand { get; }

    public RoomComparisonItemModel? Slot1 => ComparedRooms.Count >= 1 ? ComparedRooms[0] : null;
    public RoomComparisonItemModel? Slot2 => ComparedRooms.Count >= 2 ? ComparedRooms[1] : null;
    public RoomComparisonItemModel? Slot3 => ComparedRooms.Count >= 3 ? ComparedRooms[2] : null;

    public RoomComparisonItemModel? SelectedSlotARoom
    {
        get => Slot1;
        set { if (value is not null && !ReferenceEquals(value, Slot1)) ReplaceSlot(0, value); }
    }

    public RoomComparisonItemModel? SelectedSlotBRoom
    {
        get => Slot2;
        set { if (value is not null && !ReferenceEquals(value, Slot2)) ReplaceSlot(1, value); }
    }

    public bool HasSlot1 => Slot1 is not null;
    public bool HasSlot2 => Slot2 is not null;
    public bool HasSlot3 => Slot3 is not null;
    public bool HasComparedRooms => ComparedRooms.Count > 0;
    public bool HasNoComparedRooms => ComparedRooms.Count == 0;
    public bool CanAddMoreRooms => ComparedRooms.Count < MaxCompareRooms;
    public bool HasBestValueSummary => ComparedRooms.Count >= 2 && !string.IsNullOrEmpty(BestValueSummaryText);
    public string CompareCountText => $"Đang so sánh {ComparedRooms.Count}/{MaxCompareRooms} phòng";

    public bool HasAiVerdict => ComparedRooms.Count >= 2 && _aiVerdict is not null;
    public bool IsAnalyzingAi { get => _isAnalyzingAi; private set => SetProperty(ref _isAnalyzingAi, value); }
    public string ScoreSummaryAText => _aiVerdict is null ? "A: -" : $"A: {_aiVerdict.ScoreA.OverallScore:0.0}";
    public string ScoreSummaryBText => _aiVerdict is null ? "B: -" : $"B: {_aiVerdict.ScoreB.OverallScore:0.0}";
    public string CostScorePairText => _aiVerdict is null ? "-" : $"{_aiVerdict.ScoreA.CostScore:0.0} vs {_aiVerdict.ScoreB.CostScore:0.0} /10";
    public string DistanceScorePairText => _aiVerdict is null ? "-" : $"{_aiVerdict.ScoreA.DistanceScore:0.0} vs {_aiVerdict.ScoreB.DistanceScore:0.0} /10";
    public string SpaceScorePairText => _aiVerdict is null ? "-" : $"{_aiVerdict.ScoreA.SpaceScore:0.0} vs {_aiVerdict.ScoreB.SpaceScore:0.0} /10";
    public double CostProgressA => _aiVerdict is null ? 0 : _aiVerdict.ScoreA.CostScore / 10.0;
    public double CostProgressB => _aiVerdict is null ? 0 : _aiVerdict.ScoreB.CostScore / 10.0;
    public double DistanceProgressA => _aiVerdict is null ? 0 : _aiVerdict.ScoreA.DistanceScore / 10.0;
    public double DistanceProgressB => _aiVerdict is null ? 0 : _aiVerdict.ScoreB.DistanceScore / 10.0;
    public double SpaceProgressA => _aiVerdict is null ? 0 : _aiVerdict.ScoreA.SpaceScore / 10.0;
    public double SpaceProgressB => _aiVerdict is null ? 0 : _aiVerdict.ScoreB.SpaceScore / 10.0;
    public string AiOverallSuggestion => _aiVerdict?.OverallSuggestion ?? string.Empty;
    public string AiCostBullet => _aiVerdict?.CostBullet ?? string.Empty;
    public string AiDistanceBullet => _aiVerdict?.DistanceBullet ?? string.Empty;
    public string AiSpaceBullet => _aiVerdict?.SpaceBullet ?? string.Empty;
    public string AiSourceNote => _aiVerdict?.SourceNote ?? string.Empty;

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
        finally { IsBusy = false; }
    }

    private void ReplaceSlot(int slotIndex, RoomComparisonItemModel replacement)
    {
        var existingAtTarget = ComparedRooms.FirstOrDefault(r => string.Equals(r.Id, replacement.Id, StringComparison.OrdinalIgnoreCase));
        if (existingAtTarget is not null && ComparedRooms.Count >= 2 && slotIndex < ComparedRooms.Count)
        {
            var otherIndex = ComparedRooms.IndexOf(existingAtTarget);
            if (otherIndex != slotIndex)
            {
                var prev = ComparedRooms[slotIndex];
                ComparedRooms[slotIndex] = existingAtTarget;
                ComparedRooms[otherIndex] = prev;
                RebuildComparisonMatrix();
                StatusMessage = $"Đã đổi vị trí \"{replacement.ShortTitle}\".";
            }
            return;
        }

        if (slotIndex < ComparedRooms.Count)
        {
            var old = ComparedRooms[slotIndex];
            ResetRoomFlags(old);
            var inAvailableOld = AvailableRooms.FirstOrDefault(a => string.Equals(a.Id, old.Id, StringComparison.OrdinalIgnoreCase));
            if (inAvailableOld is not null) inAvailableOld.IsInComparison = false;
            ComparedRooms[slotIndex] = replacement;
        }
        else if (ComparedRooms.Count < MaxCompareRooms)
        {
            ComparedRooms.Add(replacement);
        }

        replacement.IsInComparison = true;
        RebuildComparisonMatrix();
        StatusMessage = $"Đã chọn \"{replacement.ShortTitle}\" cho phòng {(slotIndex == 0 ? "A" : "B")}.";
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
            StatusMessage = $"Chỉ được so sánh tối đa {MaxCompareRooms} phòng cùng lúc. Hãy xóa bớt 1 phòng trước khi thêm.";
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

    private async Task RefreshAiVerdictAsync()
    {
        if (IsAnalyzingAi || Slot1 is null || Slot2 is null) return;
        try
        {
            IsAnalyzingAi = true;
            _aiVerdict = await _compareAiService.GenerateVerdictAsync(Slot1, Slot2);
            NotifyAiProperties();
            StatusMessage = "Đã cập nhật gợi ý so sánh AI theo tiêu chí hiện tại.";
        }
        finally { IsAnalyzingAi = false; }
    }

    private async Task ShareComparisonImageAsync()
    {
        var roomCount = ComparedRooms.Count;
        if (roomCount < 2)
        {
            StatusMessage = "Cần chọn ít nhất 2 phòng để xuất ảnh so sánh.";
            return;
        }

        var shareImage = ShareComparisonImageRequested;
        if (shareImage is null || !await shareImage())
        {
            StatusMessage = "Không thể chia sẻ ảnh so sánh. Vui lòng thử lại.";
            return;
        }

        StatusMessage = $"Ảnh bảng so sánh {roomCount} phòng đã sẵn sàng để chia sẻ.";
    }

    private void RebuildComparisonMatrix()
    {
        ComparisonRows.Clear();
        var rows = RoomComparisonMatrixBuilder.ApplyHighlightsAndBuildRows(ComparedRooms, out var summary);
        foreach (var row in rows)
        {
            ComparisonRows.Add(row);
        }
        BestValueSummaryText = summary;
        _aiVerdict = Slot1 is not null && Slot2 is not null
            ? RoomComparisonScoreHelper.BuildDeterministicVerdict(Slot1, Slot2)
            : null;
        NotifySlotAndSummaryProperties();
        NotifyAiProperties();
    }

    private void NotifySlotAndSummaryProperties()
    {
        OnPropertyChanged(nameof(Slot1));
        OnPropertyChanged(nameof(Slot2));
        OnPropertyChanged(nameof(Slot3));
        OnPropertyChanged(nameof(SelectedSlotARoom));
        OnPropertyChanged(nameof(SelectedSlotBRoom));
        OnPropertyChanged(nameof(HasSlot1));
        OnPropertyChanged(nameof(HasSlot2));
        OnPropertyChanged(nameof(HasSlot3));
        OnPropertyChanged(nameof(HasComparedRooms));
        OnPropertyChanged(nameof(HasNoComparedRooms));
        OnPropertyChanged(nameof(CanAddMoreRooms));
        OnPropertyChanged(nameof(HasBestValueSummary));
        OnPropertyChanged(nameof(CompareCountText));
    }

    private void NotifyAiProperties()
    {
        OnPropertyChanged(nameof(HasAiVerdict));
        OnPropertyChanged(nameof(ScoreSummaryAText));
        OnPropertyChanged(nameof(ScoreSummaryBText));
        OnPropertyChanged(nameof(CostScorePairText));
        OnPropertyChanged(nameof(DistanceScorePairText));
        OnPropertyChanged(nameof(SpaceScorePairText));
        OnPropertyChanged(nameof(CostProgressA));
        OnPropertyChanged(nameof(CostProgressB));
        OnPropertyChanged(nameof(DistanceProgressA));
        OnPropertyChanged(nameof(DistanceProgressB));
        OnPropertyChanged(nameof(SpaceProgressA));
        OnPropertyChanged(nameof(SpaceProgressB));
        OnPropertyChanged(nameof(AiOverallSuggestion));
        OnPropertyChanged(nameof(AiCostBullet));
        OnPropertyChanged(nameof(AiDistanceBullet));
        OnPropertyChanged(nameof(AiSpaceBullet));
        OnPropertyChanged(nameof(AiSourceNote));
    }
}
