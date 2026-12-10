using System.Windows.Input;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Pages.Controls
{
    /// <summary>
    /// US06 / T06.2: room preview card for the campus map (AC2), opening the room detail on tap (AC3).
    /// The hosting page binds <see cref="Room"/>, <see cref="OpenCommand"/> (receives the room) and
    /// <see cref="CloseCommand"/>; the card itself knows no PageModel, so it can be reused on other screens.
    /// </summary>
    public partial class MapPinPreviewCard : ContentView
    {
        public static readonly BindableProperty RoomProperty =
            BindableProperty.Create(nameof(Room), typeof(RoomListing), typeof(MapPinPreviewCard));

        public static readonly BindableProperty OpenCommandProperty =
            BindableProperty.Create(nameof(OpenCommand), typeof(ICommand), typeof(MapPinPreviewCard));

        public static readonly BindableProperty CloseCommandProperty =
            BindableProperty.Create(nameof(CloseCommand), typeof(ICommand), typeof(MapPinPreviewCard));

        public static readonly BindableProperty ReviewCommandProperty =
            BindableProperty.Create(nameof(ReviewCommand), typeof(ICommand), typeof(MapPinPreviewCard));

        public static readonly BindableProperty RentLabelProperty =
            BindableProperty.Create(nameof(RentLabel), typeof(string), typeof(MapPinPreviewCard), string.Empty);

        public string RentLabel
        {
            get => (string)GetValue(RentLabelProperty);
            set => SetValue(RentLabelProperty, value);
        }

        public static readonly BindableProperty RatingLabelProperty =
            BindableProperty.Create(nameof(RatingLabel), typeof(string), typeof(MapPinPreviewCard), string.Empty);
        public static readonly BindableProperty TagsTextProperty =
            BindableProperty.Create(nameof(TagsText), typeof(string), typeof(MapPinPreviewCard), string.Empty);
        public static readonly BindableProperty LatestCommentProperty =
            BindableProperty.Create(nameof(LatestComment), typeof(string), typeof(MapPinPreviewCard), string.Empty);
        public static readonly BindableProperty UtilitiesTextProperty =
            BindableProperty.Create(nameof(UtilitiesText), typeof(string), typeof(MapPinPreviewCard), string.Empty);

        public MapPinPreviewCard()
        {
            InitializeComponent();
            // The card's own bindings read this control's properties, whatever the page's BindingContext is.
            CardRoot.BindingContext = this;
        }

        /// <summary>The room to show; the card shows nothing useful while it is null.</summary>
        public RoomListing? Room
        {
            get => (RoomListing?)GetValue(RoomProperty);
            set => SetValue(RoomProperty, value);
        }

        /// <summary>Runs with <see cref="Room"/> as parameter when the card or "Xem chi tiết" is tapped.</summary>
        public ICommand? OpenCommand
        {
            get => (ICommand?)GetValue(OpenCommandProperty);
            set => SetValue(OpenCommandProperty, value);
        }

        /// <summary>Runs when "✕" is tapped.</summary>
        public ICommand? CloseCommand
        {
            get => (ICommand?)GetValue(CloseCommandProperty);
            set => SetValue(CloseCommandProperty, value);
        }

        public ICommand? ReviewCommand
        {
            get => (ICommand?)GetValue(ReviewCommandProperty);
            set => SetValue(ReviewCommandProperty, value);
        }

        public string RatingLabel
        {
            get => (string)GetValue(RatingLabelProperty);
            set => SetValue(RatingLabelProperty, value);
        }

        public event EventHandler? DirectionsRequested;

        public string TagsText
        {
            get => (string)GetValue(TagsTextProperty);
            set => SetValue(TagsTextProperty, value);
        }

        public string LatestComment
        {
            get => (string)GetValue(LatestCommentProperty);
            set => SetValue(LatestCommentProperty, value);
        }

        public string UtilitiesText
        {
            get => (string)GetValue(UtilitiesTextProperty);
            set => SetValue(UtilitiesTextProperty, value);
        }

        private void OnDirectionsClicked(object? sender, EventArgs e) =>
            DirectionsRequested?.Invoke(this, EventArgs.Empty);
    }
}
