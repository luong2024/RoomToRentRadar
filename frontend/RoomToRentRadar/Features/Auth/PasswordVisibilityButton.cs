using System.ComponentModel;
using Fonts;

namespace RoomToRentRadar.Features.Auth;

public sealed class PasswordVisibilityButton : ImageButton
{
    public static readonly BindableProperty PasswordEntryProperty = BindableProperty.Create(
        nameof(PasswordEntry), typeof(Entry), typeof(PasswordVisibilityButton),
        propertyChanged: (bindable, oldValue, newValue) =>
            ((PasswordVisibilityButton)bindable).UpdateEntry(oldValue as Entry, newValue as Entry));

    public Entry? PasswordEntry
    {
        get => (Entry?)GetValue(PasswordEntryProperty);
        set => SetValue(PasswordEntryProperty, value);
    }

    public PasswordVisibilityButton()
    {
        BackgroundColor = Colors.Transparent;
        WidthRequest = HeightRequest = 44;
        Padding = 10;
        Clicked += (_, _) =>
        {
            if (PasswordEntry is { } entry) entry.IsPassword = !entry.IsPassword;
        };
        Loaded += (_, _) =>
        {
            AuthCopy.Current.PropertyChanged += RefreshLanguage;
            RefreshIcon();
        };
        Unloaded += (_, _) => AuthCopy.Current.PropertyChanged -= RefreshLanguage;
    }

    public void Mask()
    {
        if (PasswordEntry is { } entry) entry.IsPassword = true;
    }

    private void UpdateEntry(Entry? previous, Entry? next)
    {
        if (previous is not null) previous.PropertyChanged -= OnEntryChanged;
        if (next is not null) next.PropertyChanged += OnEntryChanged;
        RefreshIcon();
    }

    private void OnEntryChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Entry.IsPassword)) RefreshIcon();
    }

    private void RefreshLanguage(object? sender, PropertyChangedEventArgs args) => RefreshIcon();

    private void RefreshIcon()
    {
        var masked = PasswordEntry?.IsPassword != false;
        Source = new FontImageSource
        {
            FontFamily = FluentUI.FontFamily,
            Glyph = masked ? FluentUI.eye_24_regular : FluentUI.eye_off_24_regular,
            Color = Color.FromArgb("#993300"),
            Size = 22
        };
        var description = masked ? AuthCopy.Current.ShowPassword : AuthCopy.Current.HidePassword;
        SemanticProperties.SetDescription(this, description);
        ToolTipProperties.SetText(this, description);
    }
}
