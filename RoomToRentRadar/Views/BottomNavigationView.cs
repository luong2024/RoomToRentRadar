using CommunityToolkit.Mvvm.Input;
using Fonts;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Localization;
using RoomToRentRadar.Core.Models.Authentication;

namespace RoomToRentRadar.Views;

public sealed class BottomNavigationView : ContentView
{
    public static readonly BindableProperty SelectedTabProperty = BindableProperty.Create(
        nameof(SelectedTab), typeof(string), typeof(BottomNavigationView), AppRoutes.ExploreTab,
        propertyChanged: (view, _, _) => ((BottomNavigationView)view).UpdateSelection());

    public static readonly BindableProperty TabCommandProperty = BindableProperty.Create(
        nameof(TabCommand), typeof(IAsyncRelayCommand), typeof(BottomNavigationView));

    private readonly List<(string Key, Button Button, FontImageSource Icon, ColumnDefinition Column)> _items = [];
    private IAuthSessionState? _sessionState;

    public BottomNavigationView()
    {
        var tabs = new Grid
        {
            Padding = new Thickness(6, 5),
            ColumnSpacing = 0,
            MaximumWidthRequest = 620
        };

        AddTab(tabs, AppRoutes.ExploreTab, "BottomNav_Explore", FluentUI.compass_northwest_24_regular);
        AddTab(tabs, AppRoutes.FavoritesTab, "BottomNav_Favorites", FluentUI.heart_24_regular);
        AddTab(tabs, AppRoutes.MapSearch, "BottomNav_Map", FluentUI.map_24_regular);
        AddTab(tabs, AppRoutes.MyListings, "BottomNav_ManageRoom", FluentUI.apps_list_detail_24_regular);
        AddTab(tabs, AppRoutes.AdminModerationShell, "BottomNav_Moderation", FluentUI.shield_checkmark_24_regular);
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
        AttachSessionState(ResolveSessionState());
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

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        AttachSessionState(Handler is null ? null : ResolveSessionState());
    }

    internal static bool ShouldShowManageRoomTab(AuthUser? user) =>
        user is null ||
        string.Equals(user.Role, UserRoleConstants.Landlord, StringComparison.OrdinalIgnoreCase);

    internal static bool ShouldShowModerationTab(AuthUser? user) =>
        user is not null &&
        string.Equals(user.Role, UserRoleConstants.Admin, StringComparison.OrdinalIgnoreCase);

    internal void AttachSessionState(IAuthSessionState? sessionState)
    {
        if (!ReferenceEquals(_sessionState, sessionState))
        {
            if (_sessionState is not null)
            {
                _sessionState.CurrentUserChanged -= OnCurrentUserChanged;
            }

            _sessionState = sessionState;
            if (_sessionState is not null)
            {
                _sessionState.CurrentUserChanged += OnCurrentUserChanged;
            }
        }

        UpdateTabVisibility(_sessionState?.CurrentUser);
    }

    private IAuthSessionState? ResolveSessionState()
    {
        var services = Handler?.MauiContext?.Services ?? IPlatformApplication.Current?.Services;
        return services?.GetService(typeof(IAuthSessionState)) as IAuthSessionState;
    }

    private void OnCurrentUserChanged(object? sender, AuthUser? user)
    {
        if (Application.Current?.Dispatcher is { IsDispatchRequired: true } dispatcher)
        {
            dispatcher.Dispatch(() => UpdateTabVisibility(user));
            return;
        }

        UpdateTabVisibility(user);
    }

    private void UpdateTabVisibility(AuthUser? user)
    {
        var showManageRoom = ShouldShowManageRoomTab(user);
        var showModeration = ShouldShowModerationTab(user);
        foreach (var (key, button, _, column) in _items)
        {
            var isVisible = key switch
            {
                AppRoutes.MyListings => showManageRoom,
                AppRoutes.AdminModerationShell => showModeration,
                _ => true
            };
            button.IsVisible = isVisible;
            button.Margin = isVisible ? new Thickness(2, 0) : Thickness.Zero;
            column.Width = isVisible ? GridLength.Star : new GridLength(0);
        }
    }

    private void AddTab(Grid tabs, string key, string labelKey, string glyph)
    {
        var icon = new FontImageSource { Glyph = glyph, FontFamily = FluentUI.FontFamily, Size = 22 };
        var button = new Button
        {
            ImageSource = icon,
            ContentLayout = new Button.ButtonContentLayout(Button.ButtonContentLayout.ImagePosition.Top, 3),
            MinimumHeightRequest = 54,
            Margin = new Thickness(2, 0),
            Padding = new Thickness(2, 4),
            BorderWidth = 0,
            CornerRadius = 14,
            TextTransform = TextTransform.None
        };
        button.SetDynamicResource(StyleProperty, "BottomNavigationTabText");
        button.SetBinding(Button.TextProperty, Translation(labelKey));
        button.Clicked += async (_, _) => await SelectAsync(key);
        var column = tabs.ColumnDefinitions.Count;
        var columnDefinition = new ColumnDefinition(GridLength.Star);
        tabs.ColumnDefinitions.Add(columnDefinition);
        tabs.Add(button, column, 0);
        _items.Add((key, button, icon, columnDefinition));
    }

    private void UpdateSelection()
    {
        var resources = Application.Current?.Resources;
        foreach (var (key, button, icon, _) in _items)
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
