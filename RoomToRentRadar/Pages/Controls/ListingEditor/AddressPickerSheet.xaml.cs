using System.Collections.Generic;
using System.Windows.Input;
using RoomToRentRadar.Services.Listings.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadar.Pages.Controls.ListingEditor;

/// <summary>
/// Reusable bottom sheet for choosing one Province, Ward or Hamlet/Street option
/// (SCR-LL-02, BR-ADDR-01..04). The page owns the data and commands; this view only
/// switches between its loading, empty, error and list states.
/// </summary>
public partial class AddressPickerSheet : ContentView
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(AddressPickerSheet), string.Empty);

    public static readonly BindableProperty SearchTextProperty =
        BindableProperty.Create(nameof(SearchText), typeof(string), typeof(AddressPickerSheet), string.Empty,
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly BindableProperty OptionsProperty =
        BindableProperty.Create(nameof(Options), typeof(IEnumerable<AddressPickerOption>), typeof(AddressPickerSheet),
            Array.Empty<AddressPickerOption>());

    public static readonly BindableProperty StateProperty =
        BindableProperty.Create(nameof(State), typeof(ViewState), typeof(AddressPickerSheet), ViewState.Loading,
            propertyChanged: (b, _, n) => ((AddressPickerSheet)b).ApplyState((ViewState)n));

    public static readonly BindableProperty ErrorMessageProperty =
        BindableProperty.Create(nameof(ErrorMessage), typeof(string), typeof(AddressPickerSheet), string.Empty);

    public static readonly BindableProperty CanClearProperty =
        BindableProperty.Create(nameof(CanClear), typeof(bool), typeof(AddressPickerSheet), false);

    public static readonly BindableProperty SelectCommandProperty =
        BindableProperty.Create(nameof(SelectCommand), typeof(ICommand), typeof(AddressPickerSheet));

    public static readonly BindableProperty CloseCommandProperty =
        BindableProperty.Create(nameof(CloseCommand), typeof(ICommand), typeof(AddressPickerSheet));

    public static readonly BindableProperty RetryCommandProperty =
        BindableProperty.Create(nameof(RetryCommand), typeof(ICommand), typeof(AddressPickerSheet));

    public static readonly BindableProperty ClearCommandProperty =
        BindableProperty.Create(nameof(ClearCommand), typeof(ICommand), typeof(AddressPickerSheet));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string SearchText
    {
        get => (string)GetValue(SearchTextProperty);
        set => SetValue(SearchTextProperty, value);
    }

    public IEnumerable<AddressPickerOption> Options
    {
        get => (IEnumerable<AddressPickerOption>)GetValue(OptionsProperty);
        set => SetValue(OptionsProperty, value);
    }

    public ViewState State
    {
        get => (ViewState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public string ErrorMessage
    {
        get => (string)GetValue(ErrorMessageProperty);
        set => SetValue(ErrorMessageProperty, value);
    }

    public bool CanClear
    {
        get => (bool)GetValue(CanClearProperty);
        set => SetValue(CanClearProperty, value);
    }

    public ICommand? SelectCommand
    {
        get => (ICommand?)GetValue(SelectCommandProperty);
        set => SetValue(SelectCommandProperty, value);
    }

    public ICommand? CloseCommand
    {
        get => (ICommand?)GetValue(CloseCommandProperty);
        set => SetValue(CloseCommandProperty, value);
    }

    public ICommand? RetryCommand
    {
        get => (ICommand?)GetValue(RetryCommandProperty);
        set => SetValue(RetryCommandProperty, value);
    }

    public ICommand? ClearCommand
    {
        get => (ICommand?)GetValue(ClearCommandProperty);
        set => SetValue(ClearCommandProperty, value);
    }

    public AddressPickerSheet()
    {
        InitializeComponent();
        ApplyState(State);
    }

    private void ApplyState(ViewState state)
    {
        if (LoadingView is null || EmptyView is null || ErrorView is null || OptionsList is null)
        {
            return;
        }

        LoadingView.IsVisible = state == ViewState.Loading;
        EmptyView.IsVisible = state == ViewState.Empty;
        ErrorView.IsVisible = state is ViewState.Error or ViewState.Offline;
        OptionsList.IsVisible = state == ViewState.Content;
    }

    private void OptionRow_Tapped(object? sender, TappedEventArgs e)
    {
        if (sender is not VisualElement { BindingContext: AddressPickerOption option })
        {
            return;
        }

        if (SelectCommand is { } command && command.CanExecute(option))
        {
            command.Execute(option);
        }
    }
}
