namespace RoomToRentRadar.Pages.Controls.MapPanels;

/// <summary>
/// Builds its content the first time it is shown, so that a tab visit does not pay for the room sheet and
/// the list when nobody opens them.
/// </summary>
public sealed class LazyView : ContentView
{
    public static readonly BindableProperty IsActiveProperty = BindableProperty.Create(
        nameof(IsActive), typeof(bool), typeof(LazyView), false,
        propertyChanged: (view, _, _) => ((LazyView)view).Apply());

    public static readonly BindableProperty ContentTemplateProperty = BindableProperty.Create(
        nameof(ContentTemplate), typeof(DataTemplate), typeof(LazyView), null,
        propertyChanged: (view, _, _) => ((LazyView)view).Apply());

    public LazyView() => IsVisible = false;

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public DataTemplate? ContentTemplate
    {
        get => (DataTemplate?)GetValue(ContentTemplateProperty);
        set => SetValue(ContentTemplateProperty, value);
    }

    private void Apply()
    {
        if (IsActive && Content is null && ContentTemplate?.CreateContent() is View view)
        {
            Content = view;
        }

        IsVisible = IsActive;
    }
}
