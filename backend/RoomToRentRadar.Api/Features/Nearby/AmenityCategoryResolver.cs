using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Ports.Models.Nearby;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Api.Features.Nearby;

public static class AmenityCategoryResolver
{
    /// <summary>Resolves the comma-separated query value; <c>null</c> means every category.</summary>
    public static bool TryResolve(
        string? rawCategories,
        out IReadOnlyList<AmenityCategory>? categories,
        out ProblemDetails? problem)
    {
        categories = null;
        problem = null;

        if (string.IsNullOrWhiteSpace(rawCategories))
        {
            return true;
        }

        var parsed = new List<AmenityCategory>();
        foreach (var token in rawCategories.Split(
                     ',',
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!AmenityCategoryWire.TryParse(token, out var category))
            {
                problem = NearbyProblemFactory.InvalidQuery(
                    NearbyErrorCodes.InvalidCategories,
                    $"Unknown amenity category '{token}'. Allowed values: {string.Join(", ", AmenityCategoryWire.All)}.");
                return false;
            }

            if (!parsed.Contains(category))
            {
                parsed.Add(category);
            }
        }

        categories = parsed.Count == 0 ? null : parsed;
        return true;
    }
}
