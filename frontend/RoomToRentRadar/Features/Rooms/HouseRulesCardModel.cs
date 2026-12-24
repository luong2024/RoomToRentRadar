using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RoomToRentRadar.Features.Rooms
{
    /// <summary>One line of the house rules: a label and the rule itself.</summary>
    public sealed record HouseRuleItem(string Label, string Value);

    /// <summary>
    /// US12 / T12.2: what <see cref="HouseRulesView"/> shows. The four rules come from the room detail
    /// (API of T03.1; the landlord's updates of T12.1 are stored there), so reopening the screen shows the newest.
    /// The expanded state survives <see cref="Update"/> because the detail screen reloads the room each time it appears.
    /// </summary>
    public sealed partial class HouseRulesCardModel : ObservableObject
    {
        public const string MissingRule = "Chưa cập nhật";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ChevronText), nameof(ToggleHint))]
        public partial bool IsExpanded { get; set; } = true;

        [ObservableProperty]
        public partial IReadOnlyList<HouseRuleItem> Items { get; set; } = [];

        [ObservableProperty]
        public partial string VersionText { get; set; } = string.Empty;

        public string ChevronText => IsExpanded ? "▲" : "▼";

        public string ToggleHint => IsExpanded ? "Chạm để thu gọn nội quy" : "Chạm để mở rộng nội quy";

        [RelayCommand]
        private void Toggle() => IsExpanded = !IsExpanded;

        /// <summary>AC1: the four rules, in this order. A rule the landlord left empty reads "Chưa cập nhật".</summary>
        public void Update(RoomListing? room)
        {
            if (room is null)
            {
                Items = [];
                VersionText = string.Empty;
                return;
            }

            Items =
            [
                new("Giờ giữ yên lặng", Or(room.QuietHours)),
                new("Khách đến chơi", Or(room.GuestPolicy)),
                new("Nấu ăn", Or(room.CookingRules)),
                new("Gửi xe", Or(room.ParkingRules)),
            ];
            VersionText = $"Phiên bản nội quy: {Math.Max(1, room.RulesVersion)}";
        }

        private static string Or(string? rule) => string.IsNullOrWhiteSpace(rule) ? MissingRule : rule.Trim();
    }
}
