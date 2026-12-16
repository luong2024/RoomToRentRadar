using System.Windows.Input;

namespace RoomToRentRadar.Pages.Controls.Inputs;

/// <summary>
/// A read-only form field that opens a picker sheet: label, selected value or placeholder,
/// chevron, and an inline error row (SCR-LL-02, BR-ADDR-01). It never edits text itself.
/// </summary>
public partial class SelectorField : ContentView
{
    public static readonly BindableProperty LabelTextProperty =
        BindableProperty.Create(nameof(LabelText), typeof(string), typeof(SelectorField), string.Empty,
            propertyChanged: (b, _, _) =>
            {
                var field = (SelectorField)b;
                field.UpdateLabelVisibility();
                field.UpdateSemanticDescription();
            });

    public static readonly BindableProperty ValueTextProperty =
        BindableProperty.Create(nameof(ValueText), typeof(string), typeof(SelectorField), string.Empty,
            propertyChanged: (b, _, _) => ((SelectorField)b).UpdateValueState());

    public static readonly BindableProperty PlaceholderTextProperty =
        BindableProperty.Create(nameof(PlaceholderText), typeof(string), typeof(SelectorField), string.Empty,
            propertyChanged: (b, _, _) => ((SelectorField)b).UpdateValueState());

    public static readonly BindableProperty ErrorMessageProperty =
        BindableProperty.Create(nameof(ErrorMessage), typeof(string), typeof(SelectorField), string.Empty,
            propertyChanged: (b, _, _) => ((SelectorField)b).UpdateErrorState());

    public static readonly BindableProperty CommandProperty =
        BindableProperty.Create(nameof(Command), typeof(ICommand), typeof(SelectorField));

    public static readonly BindableProperty CommandParameterProperty =
        BindableProperty.Create(nameof(CommandParameter), typeof(object), typeof(SelectorField));

    public static readonly BindableProperty SemanticDescriptionProperty =
        BindableProperty.Create(nameof(SemanticDescription), typeof(string), typeof(SelectorField), string.Empty,
            propertyChanged: (b, _, _) => ((SelectorField)b).UpdateSemanticDescription());

    public string LabelText
    {
        get => (string)GetValue(LabelTextProperty);
        set => SetValue(LabelTextProperty, value);
    }

    public string ValueText
    {
        get => (string)GetValue(ValueTextProperty);
        set => SetValue(ValueTextProperty, value);
    }

    public string PlaceholderText
    {
        get => (string)GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public string ErrorMessage
    {
        get => (string)GetValue(ErrorMessageProperty);
        set => SetValue(ErrorMessageProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    public string SemanticDescription
    {
        get => (string)GetValue(SemanticDescriptionProperty);
        set => SetValue(SemanticDescriptionProperty, value);
    }

    public SelectorField()
    {
        InitializeComponent();
        UpdateLabelVisibility();
        UpdateValueState();
        UpdateErrorState();
        UpdateSemanticDescription();
        UpdateEnabledState();
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);

        if (propertyName == nameof(IsEnabled))
        {
            UpdateEnabledState();
        }

        if (propertyName == nameof(AutomationId) &&
            FieldBorder is not null &&
            !string.IsNullOrEmpty(AutomationId) &&
            string.IsNullOrEmpty(FieldBorder.AutomationId))
        {
            FieldBorder.AutomationId = AutomationId;
        }
    }

    private void FieldBorder_Tapped(object? sender, TappedEventArgs e)
    {
        if (!IsEnabled)
        {
            return;
        }

        if (Command is { } command && command.CanExecute(CommandParameter))
        {
            command.Execute(CommandParameter);
        }
    }

    private void UpdateLabelVisibility()
    {
        if (FieldLabel is not null)
        {
            FieldLabel.IsVisible = !string.IsNullOrWhiteSpace(LabelText);
        }
    }

    private void UpdateValueState()
    {
        if (ValueLabel is null || PlaceholderLabel is null)
        {
            return;
        }

        var hasValue = !string.IsNullOrWhiteSpace(ValueText);
        ValueLabel.IsVisible = hasValue;
        PlaceholderLabel.IsVisible = !hasValue && !string.IsNullOrWhiteSpace(PlaceholderText);
    }

    private void UpdateErrorState()
    {
        if (ErrorLayout is not null)
        {
            ErrorLayout.IsVisible = !string.IsNullOrWhiteSpace(ErrorMessage);
        }
    }

    private void UpdateSemanticDescription()
    {
        if (FieldBorder is null)
        {
            return;
        }

        var description = !string.IsNullOrWhiteSpace(SemanticDescription)
            ? SemanticDescription
            : LabelText;
        SemanticProperties.SetDescription(FieldBorder, description);
    }

    private void UpdateEnabledState()
    {
        if (FieldContainer is not null)
        {
            FieldContainer.Opacity = IsEnabled ? 1 : 0.5;
        }
    }
}
