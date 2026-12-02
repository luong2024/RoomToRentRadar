using System.Windows.Input;

namespace RoomToRentRadar.Views.RoomListings;

public partial class RoomCardView : ContentView
{
    public static readonly BindableProperty FavoriteCommandProperty = BindableProperty.Create(
        nameof(FavoriteCommand), typeof(ICommand), typeof(RoomCardView));

    public ICommand? FavoriteCommand
    {
        get => (ICommand?)GetValue(FavoriteCommandProperty);
        set => SetValue(FavoriteCommandProperty, value);
    }

    public RoomCardView()
    {
        InitializeComponent();
    }
}
