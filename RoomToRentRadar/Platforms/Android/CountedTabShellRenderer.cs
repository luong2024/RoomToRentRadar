using System.ComponentModel;
using Android.Content;
using Android.OS;
using Android.Views;
using Google.Android.Material.BottomNavigation;
using Microsoft.Maui.Controls.Handlers.Compatibility;
using Microsoft.Maui.Controls.Platform.Compatibility;
using RoomToRentRadar.Pages.Controls;
using NativeView = Android.Views.View;

namespace RoomToRentRadar.Platforms.Android;

internal sealed class CountedTabShellRenderer(Context context) : ShellRenderer(context)
{
    protected override IShellItemRenderer CreateShellItemRenderer(ShellItem shellItem) =>
        new CountedTabItemRenderer(this);

    private sealed class CountedTabItemRenderer(IShellContext shellContext) : ShellItemRenderer(shellContext)
    {
        private BottomNavigationView? _bottomNavigation;

        public override NativeView OnCreateView(LayoutInflater inflater, ViewGroup? container, Bundle? savedInstanceState)
        {
            var root = base.OnCreateView(inflater, container, savedInstanceState);
            if (root is ViewGroup group)
            {
                for (var index = 0; index < group.ChildCount; index++)
                {
                    if (group.GetChildAt(index) is BottomNavigationView navigation)
                    {
                        _bottomNavigation = navigation;
                        break;
                    }
                }
            }

            UpdateBadges();
            return root;
        }

        protected override void SetupMenu(IMenu menu, int maxBottomItems, ShellItem shellItem)
        {
            base.SetupMenu(menu, maxBottomItems, shellItem);
            UpdateBadges();
        }

        protected override void OnShellSectionPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            base.OnShellSectionPropertyChanged(sender, e);
            if (e.PropertyName == nameof(CountedTab.Count))
                UpdateBadges();
        }

        private void UpdateBadges()
        {
            if (_bottomNavigation is null)
                return;

            var tabs = ShellItemController.GetItems();
            for (var index = 0; index < tabs.Count; index++)
            {
                if (tabs[index] is not CountedTab tab || _bottomNavigation.Menu.FindItem(index) is null)
                    continue;

                var badge = _bottomNavigation.GetOrCreateBadge(index);
                badge.BackgroundColor = global::Android.Graphics.Color.ParseColor("#1D4ED8");
                badge.BadgeTextColor = global::Android.Graphics.Color.White;
                badge.Number = tab.Count;
            }
        }

        public override void OnDestroy()
        {
            _bottomNavigation = null;
            base.OnDestroy();
        }
    }
}
