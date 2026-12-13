using Fonts;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Pages.Controls.Inputs;

public partial class ValidatedEntry : ContentView
{
    public static readonly BindableProperty LabelTextProperty =
        BindableProperty.Create(nameof(LabelText), typeof(string), typeof(ValidatedEntry), string.Empty,
            propertyChanged: (b, o, n) => ((ValidatedEntry)b).UpdateHasLabel());

    public static readonly BindableProperty PlaceholderProperty =
        BindableProperty.Create(nameof(Placeholder), typeof(string), typeof(ValidatedEntry), string.Empty);

    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(ValidatedEntry), string.Empty,
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly BindableProperty IsPasswordProperty =
        BindableProperty.Create(nameof(IsPassword), typeof(bool), typeof(ValidatedEntry), false,
            propertyChanged: (b, o, n) => ((ValidatedEntry)b).UpdatePasswordMaskingState());

    public static readonly BindableProperty IsPasswordVisibleProperty =
        BindableProperty.Create(nameof(IsPasswordVisible), typeof(bool), typeof(ValidatedEntry), false,
            propertyChanged: (b, o, n) => ((ValidatedEntry)b).UpdatePasswordMaskingState());

    public static readonly BindableProperty IsPasswordMaskedProperty =
        BindableProperty.Create(nameof(IsPasswordMasked), typeof(bool), typeof(ValidatedEntry), false);

    public static readonly BindableProperty PasswordToggleGlyphProperty =
        BindableProperty.Create(nameof(PasswordToggleGlyph), typeof(string), typeof(ValidatedEntry), FluentUI.eye_20_regular);

    public static readonly BindableProperty PasswordToggleAccessibilityLabelProperty =
        BindableProperty.Create(nameof(PasswordToggleAccessibilityLabel), typeof(string), typeof(ValidatedEntry), string.Empty);

    public static readonly BindableProperty KeyboardProperty =
        BindableProperty.Create(nameof(Keyboard), typeof(Keyboard), typeof(ValidatedEntry), Keyboard.Default);

    public static readonly BindableProperty ReturnTypeProperty =
        BindableProperty.Create(nameof(ReturnType), typeof(ReturnType), typeof(ValidatedEntry), ReturnType.Default);

    public static readonly BindableProperty ErrorMessageProperty =
        BindableProperty.Create(nameof(ErrorMessage), typeof(string), typeof(ValidatedEntry), string.Empty,
            propertyChanged: (b, o, n) => ((ValidatedEntry)b).UpdateErrorState());

    public static readonly BindableProperty HasErrorProperty =
        BindableProperty.Create(nameof(HasError), typeof(bool), typeof(ValidatedEntry), false,
            propertyChanged: (b, o, n) => ((ValidatedEntry)b).UpdateBorderStyle());

    public static readonly BindableProperty HasLabelProperty =
        BindableProperty.Create(nameof(HasLabel), typeof(bool), typeof(ValidatedEntry), false);

    private bool _isFocused;

    public string LabelText
    {
        get => (string)GetValue(LabelTextProperty);
        set => SetValue(LabelTextProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public bool IsPassword
    {
        get => (bool)GetValue(IsPasswordProperty);
        set => SetValue(IsPasswordProperty, value);
    }

    public bool IsPasswordVisible
    {
        get => (bool)GetValue(IsPasswordVisibleProperty);
        set => SetValue(IsPasswordVisibleProperty, value);
    }

    public bool IsPasswordMasked
    {
        get => (bool)GetValue(IsPasswordMaskedProperty);
        private set => SetValue(IsPasswordMaskedProperty, value);
    }

    public string PasswordToggleGlyph
    {
        get => (string)GetValue(PasswordToggleGlyphProperty);
        private set => SetValue(PasswordToggleGlyphProperty, value);
    }

    public string PasswordToggleAccessibilityLabel
    {
        get => (string)GetValue(PasswordToggleAccessibilityLabelProperty);
        private set => SetValue(PasswordToggleAccessibilityLabelProperty, value);
    }

    public Keyboard Keyboard
    {
        get => (Keyboard)GetValue(KeyboardProperty);
        set => SetValue(KeyboardProperty, value);
    }

    public ReturnType ReturnType
    {
        get => (ReturnType)GetValue(ReturnTypeProperty);
        set => SetValue(ReturnTypeProperty, value);
    }

    public string ErrorMessage
    {
        get => (string)GetValue(ErrorMessageProperty);
        set => SetValue(ErrorMessageProperty, value);
    }

    public bool HasError
    {
        get => (bool)GetValue(HasErrorProperty);
        set => SetValue(HasErrorProperty, value);
    }

    public bool HasLabel
    {
        get => (bool)GetValue(HasLabelProperty);
        private set => SetValue(HasLabelProperty, value);
    }

    public ValidatedEntry()
    {
        InitializeComponent();
        UpdateHasLabel();
        UpdatePasswordMaskingState();
        UpdateBorderStyle();
        _ = new WeakLocalizationSubscription<ValidatedEntry>(this, static v => v.UpdatePasswordMaskingState());
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(AutomationId) &&
            !string.IsNullOrEmpty(AutomationId) &&
            string.IsNullOrEmpty(InnerEntry.AutomationId))
        {
            InnerEntry.AutomationId = AutomationId;
        }
    }

    private void UpdateHasLabel()
    {
        HasLabel = !string.IsNullOrWhiteSpace(LabelText);
    }

    private void UpdatePasswordMaskingState()
    {
        IsPasswordMasked = IsPassword && !IsPasswordVisible;
        PasswordToggleGlyph = IsPasswordVisible ? FluentUI.eye_off_20_regular : FluentUI.eye_20_regular;
        PasswordToggleAccessibilityLabel = AppResources.GetString(IsPasswordVisible ? "Auth_HidePassword" : "Auth_ShowPassword");
    }

    private void UpdateErrorState()
    {
        HasError = !string.IsNullOrWhiteSpace(ErrorMessage);
        UpdateBorderStyle();
    }

    private void InnerEntry_Focused(object? sender, FocusEventArgs e)
    {
        _isFocused = true;
        UpdateBorderStyle();
    }

    private void InnerEntry_Unfocused(object? sender, FocusEventArgs e)
    {
        _isFocused = false;
        UpdateBorderStyle();
    }

    private void PasswordToggleButton_Clicked(object? sender, EventArgs e)
    {
        var preservedText = Text;
        IsPasswordVisible = !IsPasswordVisible;
        // Guard against Android Entry resetting text/cursor when IsPassword changes.
        if (!string.Equals(Text, preservedText, StringComparison.Ordinal))
        {
            Text = preservedText;
        }
        InnerEntry.CursorPosition = preservedText?.Length ?? 0;
    }

    private void UpdateBorderStyle()
    {
        var app = Microsoft.Maui.Controls.Application.Current;
        if (app?.Resources == null) return;
        var res = app.Resources;
        var isDark = app.RequestedTheme == AppTheme.Dark;

        if (HasError)
        {
            var key = isDark ? "StatusDangerDark" : "StatusDangerLight";
            EntryBorder.Stroke = res.TryGetValue(key, out var dangerColor) ? (Color)dangerColor : Colors.Red;
            EntryBorder.StrokeThickness = 2.0;
        }
        else if (_isFocused)
        {
            var key = isDark ? "BorderFocusDark" : "BorderFocusLight";
            EntryBorder.Stroke = res.TryGetValue(key, out var focusColor) ? (Color)focusColor : Color.FromArgb("#256D85");
            EntryBorder.StrokeThickness = 2.0;
        }
        else
        {
            var key = isDark ? "BorderInputDark" : "BorderInputLight";
            EntryBorder.Stroke = res.TryGetValue(key, out var subtleColor) ? (Color)subtleColor : Color.FromArgb("#CBD5E1");
            EntryBorder.StrokeThickness = 1.5;
        }
    }
}
