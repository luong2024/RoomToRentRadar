using System;
using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Views;

public partial class RoomFilterBottomSheet : ContentView
{
    public RoomFilterBottomSheet()
    {
        InitializeComponent();
        BindingContextChanged += (_, _) => SyncSelectionVisuals();
    }

    public void Open()
    {
        SyncSelectionVisuals();
        IsVisible = true;
    }

    public void Close() => IsVisible = false;

    private void OnBackdropTapped(object? sender, TappedEventArgs e) => Close();
    private void OnCloseClicked(object? sender, EventArgs e) => Close();

    private void OnPriceChipClicked(object? sender, EventArgs e)
    {
        if (BindingContext is RoomFilterPageModel vm && sender is Button btn &&
            decimal.TryParse(btn.CommandParameter?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
        {
            vm.SelectedMaxPrice = vm.SelectedMaxPrice == val ? null : val;
            SyncSelectionVisuals();
        }
    }

    private void OnDistanceChipClicked(object? sender, EventArgs e)
    {
        if (BindingContext is RoomFilterPageModel vm && sender is Button btn &&
            double.TryParse(btn.CommandParameter?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
        {
            vm.SelectedMaxDistanceKm = vm.SelectedMaxDistanceKm == val ? null : val;
            SyncSelectionVisuals();
        }
    }

    private void OnRoomTypeChipClicked(object? sender, EventArgs e)
    {
        if (BindingContext is RoomFilterPageModel vm && sender is Button btn)
        {
            var type = (btn.CommandParameter?.ToString()) ?? string.Empty;
            vm.SelectedRoomType = (vm.SelectedRoomType == type ? null : type) ?? string.Empty;
            SyncSelectionVisuals();
        }
    }

    private void OnRatingChipClicked(object? sender, EventArgs e)
    {
        if (BindingContext is RoomFilterPageModel vm && sender is Button btn &&
            double.TryParse(btn.CommandParameter?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
        {
            vm.SelectedMinRating = vm.SelectedMinRating == val ? null : val;
            SyncSelectionVisuals();
        }
    }

    private void OnVerifiedCardTapped(object? sender, TappedEventArgs e)
    {
        if (BindingContext is RoomFilterPageModel vm)
        {
            vm.VerifiedOnly = !vm.VerifiedOnly;
            SyncSelectionVisuals();
        }
    }

    private void OnUnverifiedCardTapped(object? sender, TappedEventArgs e)
    {
        if (BindingContext is RoomFilterPageModel vm)
        {
            vm.UnverifiedOnly = !vm.UnverifiedOnly;
            SyncSelectionVisuals();
        }
    }

    private void OnResetClicked(object? sender, EventArgs e)
    {
        if (BindingContext is RoomFilterPageModel vm)
        {
            vm.ResetFiltersCommand.Execute(null);
            SyncSelectionVisuals();
        }
    }

    private void OnApplyClicked(object? sender, EventArgs e)
    {
        if (BindingContext is RoomFilterPageModel vm)
            vm.ApplyFiltersCommand.Execute(null);
        Close();
    }

    private void SyncSelectionVisuals()
    {
        var vm = BindingContext as RoomFilterPageModel;

        foreach (var child in PriceChipGroup.Children)
        {
            if (child is Button btn && decimal.TryParse(btn.CommandParameter?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
                ApplyChipStyle(btn, vm?.SelectedMaxPrice == val);
        }

        foreach (var child in DistanceChipGroup.Children)
        {
            if (child is Button btn && double.TryParse(btn.CommandParameter?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
                ApplyChipStyle(btn, vm?.SelectedMaxDistanceKm == val);
        }

        foreach (var child in RoomTypeChipGroup.Children)
        {
            if (child is Button btn)
            {
                var type = btn.CommandParameter?.ToString();
                ApplyChipStyle(btn, !string.IsNullOrEmpty(type) && vm?.SelectedRoomType == type);
            }
        }

        foreach (var child in RatingChipGroup.Children)
        {
            if (child is Button btn && double.TryParse(btn.CommandParameter?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var val))
                ApplyChipStyle(btn, vm?.SelectedMinRating == val);
        }

        bool verifiedSelected = vm?.VerifiedOnly == true;
        VerifiedCard.BackgroundColor = verifiedSelected ? Color.FromArgb("#EEF2FF") : Color.FromArgb("#F8FAFC");
        VerifiedCard.Stroke = verifiedSelected ? Color.FromArgb("#4F46E5") : Color.FromArgb("#E2E8F0");
        VerifiedCheckBox.BackgroundColor = verifiedSelected ? Color.FromArgb("#4F46E5") : Colors.White;
        VerifiedCheckBox.Stroke = verifiedSelected ? Color.FromArgb("#4F46E5") : Color.FromArgb("#CBD5E1");
        VerifiedCheckIcon.IsVisible = verifiedSelected;

        bool unverifiedSelected = vm?.UnverifiedOnly == true;
        UnverifiedCard.BackgroundColor = unverifiedSelected ? Color.FromArgb("#FFFBEB") : Color.FromArgb("#F8FAFC");
        UnverifiedCard.Stroke = unverifiedSelected ? Color.FromArgb("#D97706") : Color.FromArgb("#E2E8F0");
        UnverifiedCheckBox.BackgroundColor = unverifiedSelected ? Color.FromArgb("#D97706") : Colors.White;
        UnverifiedCheckBox.Stroke = unverifiedSelected ? Color.FromArgb("#D97706") : Color.FromArgb("#CBD5E1");
        UnverifiedCheckIcon.IsVisible = unverifiedSelected;
    }

    private static void ApplyChipStyle(Button btn, bool isSelected)
    {
        var rawLabel = btn.Text.StartsWith("✓ ", StringComparison.Ordinal) ? btn.Text[2..] : btn.Text;
        btn.Text = isSelected ? $"✓ {rawLabel}" : rawLabel;
        btn.BackgroundColor = isSelected ? Color.FromArgb("#EEF2FF") : Color.FromArgb("#F8FAFC");
        btn.TextColor = isSelected ? Color.FromArgb("#4F46E5") : Color.FromArgb("#334155");
        btn.BorderColor = isSelected ? Color.FromArgb("#4F46E5") : Color.FromArgb("#E2E8F0");
        btn.BorderWidth = isSelected ? 1.5 : 1;
        btn.CornerRadius = 18;
        btn.FontSize = 13;
        btn.FontAttributes = isSelected ? FontAttributes.Bold : FontAttributes.None;
        btn.Padding = new Thickness(14, 8);
    }
}
