namespace RoomToRentRadar.Pages.Controls
{
    public partial class TravelTimeCardView : ContentView
    {
        public static readonly BindableProperty RoomProperty = BindableProperty.Create(
            nameof(Room),
            typeof(RoomListing),
            typeof(TravelTimeCardView),
            defaultValue: null,
            propertyChanged: (bindable, _, newValue) =>
                ((TravelTimeCardView)bindable).Card.BindingContext = TravelTimeCardModel.From(newValue as RoomListing));

        public TravelTimeCardView()
        {
            InitializeComponent();
            Card.BindingContext = TravelTimeCardModel.From(null);
        }

        /// <summary>The room whose distance and travel time to ICTU are shown.</summary>
        public RoomListing? Room
        {
            get => (RoomListing?)GetValue(RoomProperty);
            set => SetValue(RoomProperty, value);
        }
    }
}
