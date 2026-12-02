using CommunityToolkit.Mvvm.Input;
using Fonts;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Localization;

namespace RoomToRentRadar.Views;

public sealed class BottomNavigationView : ContentView
{
    public static readonly BindableProperty SelectedTabProperty = BindableProperty.Create(
        nameof(SelectedTab), typeof(string), typeof(BottomNavigationView), AppRoutes.ExploreTab,
        propertyChanged: (view, _, _) => ((BottomNavigationView)view).UpdateSelection());

    public static readonly BindableProperty TabCommandProperty = BindableProperty.Create(
        nameof(TabCommand), typeof(IAsyncRelayCommand), typeof(BottomNavigationView));

    private readonly List<(string Key, Button Button, FontImageSource Icon)> _items = [];

    public BottomNavigationView()
    {
        var tabs = new Grid
        {
            Padding = new Thickness(8, 5),
            ColumnSpacing = 4,
            MaximumWidthRequest = 620
        };

        AddTab(tabs, AppRoutes.ExploreTab, "BottomNav_Explore", FluentUI.compass_northwest_24_regular);
        AddTab(tabs, AppRoutes.FavoritesTab, "BottomNav_Favorites", FluentUI.heart_24_regular);
        AddTab(tabs, AppRoutes.MapSearch, "BottomNav_Map", FluentUI.map_24_regular);
        AddTab(tabs, AppRoutes.Profile, "BottomNav_Account", FluentUI.person_24_regular);

        var surface = new Grid
        {
            SafeAreaEdges = new SafeAreaEdges(SafeAreaRegions.None, SafeAreaRegions.None,
                SafeAreaRegions.None, SafeAreaRegions.Container),
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) }
        };
        var divider = new BoxView { HeightRequest = 1 };
        if (Application.Current?.Resources is { } resources)
        {
            surface.SetAppThemeColor(BackgroundColorProperty, (Color)resources["CardBackground"], (Color)resources["CardBackgroundDark"]);
            divider.SetAppThemeColor(BoxView.ColorProperty, (Color)resources["BorderSubtle"], (Color)resources["BorderSubtleDark"]);
        }

        surface.Add(divider, 0, 0);
        surface.Add(tabs, 0, 1);
        Content = surface;
        UpdateSelection();
    }

    public string SelectedTab
    {
        get => (string)GetValue(SelectedTabProperty);
        set => SetValue(SelectedTabProperty, value);
    }

    public IAsyncRelayCommand? TabCommand
    {
        get => (IAsyncRelayCommand?)GetValue(TabCommandProperty);
        set => SetValue(TabCommandProperty, value);
    }

    private void AddTab(Grid tabs, string key, string labelKey, string glyph)
    {
        var icon = new FontImageSource { Glyph = glyph, FontFamily = FluentUI.FontFamily, Size = 22 };
        var button = new Button
        {
            ImageSource = icon,
            ContentLayout = new Button.ButtonContentLayout(Button.ButtonContentLayout.ImagePosition.Top, 3),
            MinimumHeightRequest = 54,
            Padding = new Thickness(2, 4),
            BorderWidth = 0,
            CornerRadius = 14,
            TextTransform = TextTransform.None
        };
        button.SetDynamicResource(StyleProperty, "BottomNavigationTabText");
        button.SetBinding(Button.TextProperty, Translation(labelKey));
        button.Clicked += async (_, _) => await SelectAsync(key);
        var column = tabs.ColumnDefinitions.Count;
        tabs.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        tabs.Add(button, column, 0);
        _items.Add((key, button, icon));
    }

    private void UpdateSelection()
    {
        var resources = Application.Current?.Resources;
        foreach (var (key, button, icon) in _items)
        {
            var selected = key == SelectedTab;
            button.SetBinding(SemanticProperties.HintProperty, selected
                ? Translation("BottomNav_Selected")
                : new Binding(".", source: string.Empty));

            if (resources is null)
            {
                continue;
            }

            var light = (Color)resources[selected ? "PrimaryBrand" : "TextMutedSlate"];
            var dark = (Color)resources[selected ? "SecondaryDarkText" : "TextMutedSlateDark"];
            button.SetAppThemeColor(Button.TextColorProperty, light, dark);
            icon.SetAppThemeColor(FontImageSource.ColorProperty, light, dark);
            button.SetAppThemeColor(BackgroundColorProperty,
                selected ? (Color)resources["PrimaryBrandSoft"] : Colors.Transparent,
                selected ? (Color)resources["PrimaryBrandSoftDark"] : Colors.Transparent);
        }
    }

    internal Task SelectAsync(string key)
    {
        return IsEnabled && key != SelectedTab && TabCommand is { } command && command.CanExecute(key)
            ? command.ExecuteAsync(key)
            : Task.CompletedTask;
    }

    private static Binding Translation(string key) => new($"[{key}]", source: LocalizationResourceManager.Instance);
}
