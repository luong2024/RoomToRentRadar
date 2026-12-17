namespace RoomToRentRadar.Pages.Controls;

public sealed class CountedTab : Tab
{
    public static readonly BindableProperty CountProperty = BindableProperty.Create(
        nameof(Count), typeof(int), typeof(CountedTab), 0);

    public int Count
    {
        get => (int)GetValue(CountProperty);
        set => SetValue(CountProperty, value);
    }
}
