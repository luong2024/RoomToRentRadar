using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Core;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services;
using Font = Microsoft.Maui.Font;

namespace RoomToRentRadar
{
    public partial class AppShell : Shell
    {
        private readonly CompareRoomsViewModel _compare;
        private readonly FavouritesViewModel _saved;
        private readonly IFavouritesService _favourites;
        private int _savedBadgeVersion;
        private bool _themeSelectorInitialized;

        public AppShell(CompareRoomsViewModel compare, FavouritesViewModel saved, IFavouritesService favourites)
        {
            InitializeComponent();
            _compare = compare;
            _saved = saved;
            _favourites = favourites;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            Routing.RegisterRoute("photo-gallery", typeof(PhotoGalleryModal));
            Routing.RegisterRoute("viewer-360", typeof(Viewer360Page));
            var currentTheme = Application.Current!.RequestedTheme;
            ThemeSegmentedControl.SelectedIndex = currentTheme == AppTheme.Light ? 0 : 1;
            _themeSelectorInitialized = true;
        }

        private void OnLoaded(object? sender, EventArgs e)
        {
            _compare.ComparedRooms.CollectionChanged += OnComparisonChanged;
            _saved.PropertyChanged += OnSavedPageChanged;
            _favourites.FavouritesChanged += OnFavouritesChanged;
            OnComparisonChanged(null, null);
            _ = RefreshSavedBadgeAsync();
        }

        private void OnUnloaded(object? sender, EventArgs e)
        {
            _compare.ComparedRooms.CollectionChanged -= OnComparisonChanged;
            _saved.PropertyChanged -= OnSavedPageChanged;
            _favourites.FavouritesChanged -= OnFavouritesChanged;
            _savedBadgeVersion++;
        }

        private void OnComparisonChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs? e)
        {
            CompareTab.Count = _compare.ComparedRooms.Count;
#if !ANDROID
            CompareTab.Title = $"So sánh ({CompareTab.Count})";
#endif
        }

        private void OnSavedPageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(FavouritesViewModel.FavouriteCount))
            {
                _savedBadgeVersion++;
                UpdateSavedBadge(_saved.FavouriteCount);
            }
        }

        private void OnFavouritesChanged(object? sender, EventArgs e) =>
            Dispatcher.Dispatch(() => _ = RefreshSavedBadgeAsync());

        private async Task RefreshSavedBadgeAsync()
        {
            var version = ++_savedBadgeVersion;
            try
            {
                var items = await _favourites.GetFavouritesAsync();
                if (version == _savedBadgeVersion)
                    UpdateSavedBadge(_saved.ShowUndoBar ? _saved.FavouriteCount : items.Count);
            }
            catch (Exception exception)
            {
                System.Diagnostics.Debug.WriteLine(exception);
            }
        }

        private void UpdateSavedBadge(int count)
        {
            SavedTab.Count = count;
#if !ANDROID
            SavedTab.Title = $"Đã lưu ({count})";
#endif
        }
        public static async Task DisplaySnackbarAsync(string message)
        {
            CancellationTokenSource cancellationTokenSource = new CancellationTokenSource();

            var snackbarOptions = new SnackbarOptions
            {
                BackgroundColor = Color.FromArgb("#FF3300"),
                TextColor = Colors.White,
                ActionButtonTextColor = Colors.Yellow,
                CornerRadius = new CornerRadius(0),
                Font = Font.SystemFontOfSize(18),
                ActionButtonFont = Font.SystemFontOfSize(14)
            };

            var snackbar = Snackbar.Make(message, visualOptions: snackbarOptions);

            await snackbar.Show(cancellationTokenSource.Token);
        }

        public static async Task DisplayToastAsync(string message)
        {
            // Toast is currently not working in MCT on Windows
            if (OperatingSystem.IsWindows())
                return;

            var toast = Toast.Make(message, textSize: 18);

            var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await toast.Show(cts.Token);
        }

        private void SfSegmentedControl_SelectionChanged(object? sender, Syncfusion.Maui.Toolkit.SegmentedControl.SelectionChangedEventArgs e)
        {
            if (!_themeSelectorInitialized || e.NewIndex is not (0 or 1))
                return;

            var theme = e.NewIndex == 0 ? AppTheme.Light : AppTheme.Dark;
            var app = Application.Current!;
            app.UserAppTheme = theme;
            Preferences.Default.Set("app_theme", theme == AppTheme.Light ? "light" : "dark");
        }
    }
}
