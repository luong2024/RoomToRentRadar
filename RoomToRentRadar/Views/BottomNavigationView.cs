using System.Diagnostics;
using CommunityToolkit.Mvvm.Input;
using Fonts;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Localization;

namespace RoomToRentRadar.Views;

public sealed class BottomNavigationView : ContentView
{
    public static readonly BindableProperty SelectedTabProperty = BindableProperty.Create(
        nameof(SelectedTab), typeof(string), typeof(BottomNavigationView), "explore",
        propertyChanged: (view, _, _) => ((BottomNavigationView)view).UpdateSelection());

    public static readonly BindableProperty ListingSectionCommandProperty = BindableProperty.Create(
        nameof(ListingSectionCommand), typeof(IAsyncRelayCommand), typeof(BottomNavigationView));

    private readonly List<(string Key, Button Button, FontImageSource Icon)> _items = [];
    private bool _isNavigating;

    public BottomNavigationView()
    {
        var tabs = new Grid
        {
            Padding = new Thickness(8, 5),
            ColumnSpacing = 4,
            MaximumWidthRequest = 620
        };

        AddTab(tabs, "explore", "BottomNav_Explore", FluentUI.compass_northwest_24_regular);
        AddTab(tabs, "favorites", "BottomNav_Favorites", FluentUI.heart_24_regular);
        AddTab(tabs, "map", "BottomNav_Map", FluentUI.map_24_regular);
        AddTab(tabs, "profile", "BottomNav_Account", FluentUI.person_24_regular);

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

    public IAsyncRelayCommand? ListingSectionCommand
    {
        get => (IAsyncRelayCommand?)GetValue(ListingSectionCommandProperty);
        set => SetValue(ListingSectionCommandProperty, value);
    }

    private void AddTab(Grid tabs, string key, string labelKey, string glyph)
    {
        var icon = new FontImageSource { Glyph = glyph, FontFamily = FluentUI.FontFamily, Size = 22 };
        var button = new Button
        {
            ImageSource = icon,
            ContentLayout = new Button.ButtonContentLayout(Button.ButtonContentLayout.ImagePosition.Top, 3),
            FontFamily = "OpenSansSemibold",
            FontSize = 11,
            MinimumHeightRequest = 54,
            Padding = new Thickness(2, 4),
            BorderWidth = 0,
            CornerRadius = 14,
            TextTransform = TextTransform.None
        };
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
            var dark = (Color)resources[selected ? "PrimaryBrandDark" : "TextMutedSlateDark"];
            button.SetAppThemeColor(Button.TextColorProperty, light, dark);
            icon.SetAppThemeColor(FontImageSource.ColorProperty, light, dark);
            button.SetAppThemeColor(BackgroundColorProperty,
                selected ? (Color)resources["PrimaryBrandSoft"] : Colors.Transparent,
                selected ? (Color)resources["PrimaryBrandSoftDark"] : Colors.Transparent);
        }
    }

    private async Task SelectAsync(string key)
    {
        if (key == SelectedTab || _isNavigating || Shell.Current is not { } shell)
        {
            return;
        }

        var isListingSection = key is "explore" or "favorites";
        var sectionCommand = isListingSection ? ListingSectionCommand : null;
        var changesPage = sectionCommand is null;
        _isNavigating = changesPage;
        try
        {
            if (sectionCommand is not null)
            {
                if (sectionCommand.CanExecute(key))
                {
                    await sectionCommand.ExecuteAsync(key);
                }
            }
            else if (isListingSection)
            {
                await shell.GoToAsync($"//{AppRoutes.RoomListings}", new ShellNavigationQueryParameters
                {
                    [AppRoutes.RoomListingsTabQueryKey] = key
                });
            }
            else if (key == "map")
            {
                await shell.GoToAsync($"//{AppRoutes.MapSearch}");
            }
            else if (shell is AppShell appShell)
            {
                await appShell.OpenAccountAsync();
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            var strings = LocalizationResourceManager.Instance;
            await shell.DisplayAlertAsync(strings["BottomNav_ErrorTitle"], strings["BottomNav_ErrorMessage"], "OK");
        }
        finally
        {
            if (changesPage)
            {
                _isNavigating = false;
            }
        }
    }

    private static Binding Translation(string key) => new($"[{key}]", source: LocalizationResourceManager.Instance);
}
