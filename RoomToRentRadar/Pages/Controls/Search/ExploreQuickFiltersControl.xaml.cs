using System.Windows.Input;
using RoomToRentRadar.Services.Search.Core;

namespace RoomToRentRadar.Pages.Controls.Search;

public partial class ExploreQuickFiltersControl : ContentView
{
    public ExploreQuickFiltersControl()
    {
        InitializeComponent();
        Content.BindingContext = this;
    }

    public static readonly BindableProperty QuickFiltersProperty = BindableProperty.Create(
        nameof(QuickFilters), typeof(IEnumerable<ExploreQuickFilterItem>), typeof(ExploreQuickFiltersControl));

    public static readonly BindableProperty ToggleFilterCommandProperty = BindableProperty.Create(
        nameof(ToggleFilterCommand), typeof(ICommand), typeof(ExploreQuickFiltersControl));

    public IEnumerable<ExploreQuickFilterItem>? QuickFilters
    {
        get => (IEnumerable<ExploreQuickFilterItem>?)GetValue(QuickFiltersProperty);
        set => SetValue(QuickFiltersProperty, value);
    }

    public ICommand? ToggleFilterCommand
    {
        get => (ICommand?)GetValue(ToggleFilterCommandProperty);
        set => SetValue(ToggleFilterCommandProperty, value);
    }
}
