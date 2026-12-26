using System.Globalization;
using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

public sealed class SavedSearchCriteriaSummaryFormatter : ISavedSearchCriteriaSummaryFormatter
{
    public string Format(SavedSearchCriteriaModel? criteria)
    {
        if (criteria is null)
        {
            return "All matching listings";
        }

        var parts = new List<string>();

        if (criteria.MinPrice.HasValue && criteria.MaxPrice.HasValue)
        {
            parts.Add($"{FormatMillions(criteria.MinPrice.Value)}–{FormatMillions(criteria.MaxPrice.Value)}M VND");
        }
        else if (criteria.MaxPrice.HasValue)
        {
            parts.Add($"≤ {FormatMillions(criteria.MaxPrice.Value)}M VND");
        }
        else if (criteria.MinPrice.HasValue)
        {
            parts.Add($"≥ {FormatMillions(criteria.MinPrice.Value)}M VND");
        }

        if (criteria.MinArea.HasValue && criteria.MaxArea.HasValue)
        {
            parts.Add($"{criteria.MinArea.Value:0.#}–{criteria.MaxArea.Value:0.#} m²");
        }
        else if (criteria.MinArea.HasValue)
        {
            parts.Add($"≥ {criteria.MinArea.Value:0.#} m²");
        }
        else if (criteria.MaxArea.HasValue)
        {
            parts.Add($"≤ {criteria.MaxArea.Value:0.#} m²");
        }

        if (!string.IsNullOrWhiteSpace(criteria.RoomType))
        {
            parts.Add(criteria.RoomType.Trim());
        }

        if (criteria.RadiusInKm.HasValue)
        {
            parts.Add($"≤ {criteria.RadiusInKm.Value:0.#} km");
        }
        else if (criteria.PolygonCoordinates is { Count: >= 3 })
        {
            parts.Add("Custom map area");
        }

        if (!string.IsNullOrWhiteSpace(criteria.Keyword))
        {
            parts.Add($"\"{criteria.Keyword.Trim()}\"");
        }

        return parts.Count > 0 ? string.Join(" • ", parts) : "All matching listings";
    }

    private static string FormatMillions(decimal amountVnd)
    {
        var millions = amountVnd / 1_000_000m;
        return millions.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
