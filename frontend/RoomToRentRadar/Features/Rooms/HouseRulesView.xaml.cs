namespace RoomToRentRadar.Features.Rooms
{
    /// <summary>US12 / T12.2: the expandable house rules section of the room detail screen.</summary>
    public partial class HouseRulesView : ContentView
    {
        public static readonly BindableProperty RoomProperty = BindableProperty.Create(
            nameof(Room),
            typeof(RoomListing),
            typeof(HouseRulesView),
            defaultValue: null,
            propertyChanged: (bindable, _, newValue) => ((HouseRulesView)bindable)._model.Update(newValue as RoomListing));

        private readonly HouseRulesCardModel _model = new();

        public HouseRulesView()
        {
            InitializeComponent();
            Card.BindingContext = _model;
        }

        /// <summary>The room whose house rules are shown.</summary>
        public RoomListing? Room
        {
            get => (RoomListing?)GetValue(RoomProperty);
            set => SetValue(RoomProperty, value);
        }
    }
}
