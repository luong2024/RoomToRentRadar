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

    private bool _suspended;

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

    /// <summary>
    /// Takes the content down while it can still be detached. The app keeps a page it has left, but not
    /// that page's platform views, so content still bound to the page model would crash on its next change.
    /// </summary>
    public void Suspend()
    {
        _suspended = true;
        IsVisible = false;
        if (Content is { } view)
        {
            // Lets go of the page model first, while the views can still be updated.
            view.BindingContext = null;
            Content = null;
            view.DisconnectHandlers();
        }
    }

    /// <summary>Builds the content again if it should be shown.</summary>
    public void Resume()
    {
        _suspended = false;
        Apply();
    }

    private void Apply()
    {
        if (_suspended)
        {
            return;
        }

        if (IsActive && Content is null && ContentTemplate?.CreateContent() is View view)
        {
            Content = view;
        }

        IsVisible = IsActive;
    }
}
