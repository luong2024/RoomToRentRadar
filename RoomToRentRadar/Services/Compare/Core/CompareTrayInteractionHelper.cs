using System.Globalization;
using RoomToRentRadar.Resources.Strings;
using RoomToRentRadar.Services.Device.Core;

namespace RoomToRentRadar.Services.Compare.Core;

/// <summary>
/// Shared UI interaction flow for adding/toggling a room in the compare tray across Explore,
/// Room Detail, and Saved screens, including the 4th-room replacement prompt (UC-13 A1, BR-CPR-01).
/// </summary>
public static class CompareTrayInteractionHelper
{
    public static async Task<CompareAddOutcome> ToggleWithReplacePromptAsync(
        ICompareTrayService trayService,
        IDeviceActions? deviceActions,
        string roomId,
        string roomTitle,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(trayService);
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return CompareAddOutcome.Removed;
        }

        var culture = AppResources.Culture ?? CultureInfo.CurrentCulture;
        var result = await trayService.ToggleAsync(roomId, roomTitle, ct);

        if (result.Outcome == CompareAddOutcome.Added)
        {
            if (deviceActions is not null)
            {
                var msg = string.Format(culture, AppResources.GetString("Compare_Toast_Added", culture), result.Items.Count);
                await deviceActions.DisplayToastAsync(msg);
            }

            return CompareAddOutcome.Added;
        }

        if (result.Outcome == CompareAddOutcome.Removed)
        {
            if (deviceActions is not null)
            {
                await deviceActions.DisplayToastAsync(AppResources.GetString("Compare_Toast_Removed", culture));
            }

            return CompareAddOutcome.Removed;
        }

        // BR-CPR-01 / UC-13 A1: 4th room -> ask user which existing room to replace.
        if (deviceActions is null || result.Items.Count == 0)
        {
            return CompareAddOutcome.TrayFull;
        }

        var cancelText = AppResources.GetString("Compare_ReplaceCancel", culture);
        var promptTitle = AppResources.GetString("Compare_ReplaceTitle", culture);
        var labels = BuildUniqueOptionLabels(result.Items);

        var selected = await deviceActions.DisplayActionSheetAsync(promptTitle, cancelText, labels);
        if (string.IsNullOrWhiteSpace(selected) || string.Equals(selected, cancelText, StringComparison.Ordinal))
        {
            return CompareAddOutcome.TrayFull;
        }

        var chosenIndex = Array.IndexOf(labels, selected);
        if (chosenIndex < 0 || chosenIndex >= result.Items.Count)
        {
            return CompareAddOutcome.TrayFull;
        }

        var targetItem = result.Items[chosenIndex];
        var replaced = await trayService.ReplaceAsync(targetItem.RoomId, roomId, roomTitle, ct);

        var replacedMsg = string.Format(culture, AppResources.GetString("Compare_Toast_Replaced", culture), replaced.Items.Count);
        await deviceActions.DisplayToastAsync(replacedMsg);
        return CompareAddOutcome.Replaced;
    }

    private static string[] BuildUniqueOptionLabels(IReadOnlyList<CompareTrayItem> items)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var baseLabel = string.IsNullOrWhiteSpace(item.Title) ? item.RoomId : item.Title.Trim();
            counts[baseLabel] = counts.TryGetValue(baseLabel, out var n) ? n + 1 : 1;
        }

        var labels = new string[items.Count];
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < items.Count; i++)
        {
            var baseLabel = string.IsNullOrWhiteSpace(items[i].Title) ? items[i].RoomId : items[i].Title.Trim();
            if (counts[baseLabel] == 1)
            {
                labels[i] = baseLabel;
            }
            else
            {
                var ordinal = seen.TryGetValue(baseLabel, out var current) ? current + 1 : 1;
                seen[baseLabel] = ordinal;
                labels[i] = $"{baseLabel} ({ordinal})";
            }
        }

        return labels;
    }
}
