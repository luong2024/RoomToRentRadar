using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services;

namespace RoomToRentRadar.Features.Comparison
{
    /// <summary>
    /// T11.1 (Lâm Minh Hiếu — US11):
    /// ViewModel for side-by-side comparison of up to 3 rooms.
    /// </summary>
    public sealed partial class RoomComparePageModel : ObservableObject
    {
        private readonly ComparisonBasketService _basket;
        private readonly IRoomListingRepository _roomRepo;

        public ObservableCollection<RoomListing> SelectedRooms { get; } = [];
        public ObservableCollection<ComparisonMetricRow> MetricRows { get; } = [];
        public ObservableCollection<RoomListing> AvailableToAdd { get; } = [];

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private bool _hasRooms;

        [ObservableProperty]
        private string _statusMessage = "Chọn tối đa 3 phòng để so sánh";

        [ObservableProperty]
        private RoomListing? _room1;

        [ObservableProperty]
        private bool _hasRoom1;

        [ObservableProperty]
        private RoomListing? _room2;

        [ObservableProperty]
        private bool _hasRoom2;

        [ObservableProperty]
        private RoomListing? _room3;

        [ObservableProperty]
        private bool _hasRoom3;

        public RoomComparePageModel(ComparisonBasketService basket, IRoomListingRepository roomRepo)
        {
            _basket = basket;
            _roomRepo = roomRepo;
        }

        [RelayCommand]
        public async Task LoadAsync()
        {
            if (IsBusy) return;
            IsBusy = true;

            try
            {
                var verified = await _roomRepo.ListVerifiedRoomsAsync(0, 20, "DistanceAsc");
                AvailableToAdd.Clear();
                foreach (var r in verified)
                {
                    AvailableToAdd.Add(r);
                }

                // Pre-populate up to 2 rooms when the user opens the screen directly so the matrix is immediately useful.
                if (_basket.SelectedRooms.Count == 0 && verified.Count >= 2)
                {
                    _basket.TryAddRoom(verified[0], out _);
                    _basket.TryAddRoom(verified[1], out _);
                }

                RefreshMatrix();
            }
            catch (Exception ex)
            {
                StatusMessage = $"Không tải được dữ liệu phòng: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        [RelayCommand]
        public void AddRoom(RoomListing? room)
        {
            if (room is null) return;
            _basket.TryAddRoom(room, out var message);
            StatusMessage = message;
            RefreshMatrix();
        }

        [RelayCommand]
        public void RemoveRoom(int roomId)
        {
            _basket.RemoveRoom(roomId);
            StatusMessage = $"Đang so sánh {_basket.SelectedRooms.Count}/{ComparisonBasketService.MaxComparisonRooms} phòng";
            RefreshMatrix();
        }

        [RelayCommand]
        public void ClearAll()
        {
            _basket.Clear();
            StatusMessage = "Đã xóa danh sách so sánh.";
            RefreshMatrix();
        }

        private void RefreshMatrix()
        {
            SelectedRooms.Clear();
            foreach (var r in _basket.SelectedRooms)
            {
                SelectedRooms.Add(r);
            }

            Room1 = SelectedRooms.ElementAtOrDefault(0);
            HasRoom1 = Room1 is not null;
            Room2 = SelectedRooms.ElementAtOrDefault(1);
            HasRoom2 = Room2 is not null;
            Room3 = SelectedRooms.ElementAtOrDefault(2);
            HasRoom3 = Room3 is not null;
            HasRooms = SelectedRooms.Count > 0;

            MetricRows.Clear();
            foreach (var row in ComparisonMetricRow.BuildMatrix(_basket.SelectedRooms))
            {
                MetricRows.Add(row);
            }

            if (SelectedRooms.Count > 0)
            {
                StatusMessage = $"Đang so sánh {SelectedRooms.Count}/{ComparisonBasketService.MaxComparisonRooms} phòng";
            }
        }
    }
}
