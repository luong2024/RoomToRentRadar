using System.Windows.Input;

namespace RoomToRentRadar.Pages.Controls
{
    /// <summary>
    /// T07.2 (Lâm Minh Hiếu — US07 AC1): reusable heart button.
    /// A tap flips <see cref="IsFavorite"/> at once (instant feedback) and then runs <see cref="ToggleCommand"/>.
    /// <see cref="IsFavorite"/> binds TwoWay by default, so with <c>IsFavorite="{Binding IsFavorite}"</c> on a room the
    /// command can read the wanted state from <c>room.IsFavorite</c> (true = add, false = remove).
    /// If the server call fails, the page model sets the state back (e.g. by re-binding the item).
    /// </summary>
    public partial class FavoriteHeartButton : ContentView
    {
        public static readonly BindableProperty IsFavoriteProperty =
            BindableProperty.Create(
                nameof(IsFavorite),
                typeof(bool),
                typeof(FavoriteHeartButton),
                false,
                BindingMode.TwoWay,
                propertyChanged: OnIsFavoriteChanged);

        public static readonly BindableProperty ToggleCommandProperty =
            BindableProperty.Create(
                nameof(ToggleCommand),
                typeof(ICommand),
                typeof(FavoriteHeartButton));

        public static readonly BindableProperty CommandParameterProperty =
            BindableProperty.Create(
                nameof(CommandParameter),
                typeof(object),
                typeof(FavoriteHeartButton));

        private bool _isAnimating;

        public bool IsFavorite
        {
            get => (bool)GetValue(IsFavoriteProperty);
            set => SetValue(IsFavoriteProperty, value);
        }

        public ICommand? ToggleCommand
        {
            get => (ICommand?)GetValue(ToggleCommandProperty);
            set => SetValue(ToggleCommandProperty, value);
        }

        public object? CommandParameter
        {
            get => GetValue(CommandParameterProperty);
            set => SetValue(CommandParameterProperty, value);
        }

        public FavoriteHeartButton()
        {
            InitializeComponent();
            UpdateVisual(IsFavorite);
        }

        private static void OnIsFavoriteChanged(BindableObject bindable, object oldValue, object newValue)
        {
            if (bindable is FavoriteHeartButton button && newValue is bool isFav)
            {
                button.UpdateVisual(isFav);
            }
        }

        /// <summary>Re-reads the bound value, e.g. after the item was re-bound because saving failed.</summary>
        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            UpdateVisual(IsFavorite);
        }

        private void UpdateVisual(bool isFavorite)
        {
            // The glyph font has no filled heart, so "favorite" = red heart on a pink circle with a red ring.
            var dark = Application.Current?.RequestedTheme == AppTheme.Dark;
            HeartGlyph.TextColor = isFavorite ? Color.FromArgb("#E53935") : Color.FromArgb("#757575");
            HeartContainer.Stroke = isFavorite
                ? Color.FromArgb("#E53935")
                : Color.FromArgb(dark ? "#424242" : "#E0E0E0");
            HeartContainer.BackgroundColor = isFavorite
                ? Color.FromArgb("#FFEBEE")
                : Color.FromArgb(dark ? "#CC1E1E1E" : "#EEFFFFFF");
            SemanticProperties.SetDescription(HeartContainer, isFavorite ? "Bỏ khỏi yêu thích" : "Thêm vào yêu thích");
        }

        private async void OnHeartTapped(object? sender, TappedEventArgs e)
        {
            var param = CommandParameter ?? BindingContext;
            if (_isAnimating || ToggleCommand?.CanExecute(param) != true)
            {
                return;
            }

            _isAnimating = true;
            try
            {
                // AC1: change first, so the heart reacts at once; the command then saves it on the server.
                IsFavorite = !IsFavorite;
                ToggleCommand.Execute(param);

                await HeartContainer.ScaleToAsync(1.18, 90, Easing.CubicOut);
                await HeartContainer.ScaleToAsync(1.0, 90, Easing.CubicIn);
            }
            finally
            {
                _isAnimating = false;
            }
        }
    }
}
