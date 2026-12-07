using CommunityToolkit.Mvvm.ComponentModel;

namespace RoomToRentRadar.Models
{
    public partial class ActiveFilterTag : ObservableObject
    {
        [ObservableProperty]
        private string key = string.Empty;

        [ObservableProperty]
        private string label = string.Empty;

        [ObservableProperty]
        private string? payload;

        public ActiveFilterTag() { }

        public ActiveFilterTag(string key, string label, string? payload = null)
        {
            Key = key;
            Label = label;
            Payload = payload;
        }
    }
}