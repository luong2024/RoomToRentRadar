using System.Windows.Input;

namespace RoomToRentRadar.Pages.Controls
{
    /// <summary>
    /// T07.2 (Lâm Minh Hiếu — US07 AC1):
    /// Reusable heart button with instant visual feedback and bounce animation.
    /// </summary>
    public partial class FavoriteHeartButton : ContentView
    {
        public static readonly BindableProperty IsFavoriteProperty =
            BindableProperty.Create(
                nameof(IsFavorite),
                typeof(bool),
                typeof(FavoriteHeartButton),
                false,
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

        private void UpdateVisual(bool isFavorite)
        {
            HeartGlyph.TextColor = isFavorite ? Color.FromArgb("#E53935") : Color.FromArgb("#757575");
            HeartContainer.Stroke = isFavorite ? Color.FromArgb("#FFCDD2") : Color.FromArgb("#E0E0E0");
        }

        private async void OnHeartTapped(object? sender, TappedEventArgs e)
        {
            await HeartContainer.ScaleToAsync(1.18, 90, Easing.CubicOut);
            await HeartContainer.ScaleToAsync(1.0, 90, Easing.CubicIn);

            var param = CommandParameter ?? BindingContext;
            if (ToggleCommand?.CanExecute(param) == true)
            {
                ToggleCommand.Execute(param);
            }
        }
    }
}
