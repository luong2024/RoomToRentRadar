using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.PageModels;

public record FilterableRoomItem(
    string Id,
    string Title,
    string Address,
    string ImageUrl,
    double Latitude,
    double Longitude,
    decimal Price,
    double DistanceKm,
    double AreaM2,
    string RoomType,
    bool IsVerified,
    string ApprovalBadgeText,
    string UtilityPricingNote,
    double Rating,
    int ReviewCount,
    string ServiceHighlight,
    List<string> Amenities,
    List<RoomReviewItem> Reviews)
{
    public string DirectionsUrl => GeoDirectionsHelper.BuildDirectionsUrl(Latitude, Longitude, "driving");
}

public partial class RoomFilterPageModel : ObservableObject
{
    private readonly List<FilterableRoomItem> _allRooms;

    [ObservableProperty] public partial decimal? SelectedMaxPrice { get; set; }
    [ObservableProperty] public partial double? SelectedMaxDistanceKm { get; set; }
    [ObservableProperty] public partial double? SelectedMinAreaM2 { get; set; }
    [ObservableProperty] public partial double? SelectedMinRating { get; set; }
    [ObservableProperty] public partial string? SelectedRoomType { get; set; }
    [ObservableProperty] public partial bool VerifiedOnly { get; set; }
    [ObservableProperty] public partial bool UnverifiedOnly { get; set; }
    [ObservableProperty] public partial int MatchingRoomCount { get; set; }
    [ObservableProperty] public partial bool HasActiveFilters { get; set; }

    public ObservableCollection<string> SelectedAmenities { get; } = new();
    public ObservableCollection<ActiveFilterTag> ActiveTags { get; } = new();
    public ObservableCollection<FilterableRoomItem> FilteredRooms { get; } = new();

    public event Action<RoomFilterCriteria>? FiltersApplied;

    public RoomFilterPageModel(IEnumerable<FilterableRoomItem> sourceRooms)
    {
        _allRooms = sourceRooms.ToList();
        RecalculatePreview();
    }

    partial void OnSelectedMaxPriceChanged(decimal? value) => RecalculatePreview();
    partial void OnSelectedMaxDistanceKmChanged(double? value) => RecalculatePreview();
    partial void OnSelectedMinAreaM2Changed(double? value) => RecalculatePreview();
    partial void OnSelectedMinRatingChanged(double? value) => RecalculatePreview();
    partial void OnSelectedRoomTypeChanged(string? value) => RecalculatePreview();
    partial void OnVerifiedOnlyChanged(bool value)
    {
        if (value && UnverifiedOnly) UnverifiedOnly = false;
        RecalculatePreview();
    }
    partial void OnUnverifiedOnlyChanged(bool value)
    {
        if (value && VerifiedOnly) VerifiedOnly = false;
        RecalculatePreview();
    }

    public RoomFilterCriteria BuildCriteria() => new()
    {
        MaxPrice = SelectedMaxPrice,
        MaxDistanceKm = SelectedMaxDistanceKm,
        MinAreaM2 = SelectedMinAreaM2,
        MinRating = SelectedMinRating,
        RoomType = SelectedRoomType,
        VerifiedOnly = VerifiedOnly,
        UnverifiedOnly = UnverifiedOnly,
        SelectedAmenities = SelectedAmenities.ToList()
    };

    public List<FilterableRoomItem> EvaluateRooms(RoomFilterCriteria criteria)
    {
        return _allRooms.Where(r =>
            (!criteria.MinPrice.HasValue || r.Price >= criteria.MinPrice.Value) &&
            (!criteria.MaxPrice.HasValue || r.Price <= criteria.MaxPrice.Value) &&
            (!criteria.MaxDistanceKm.HasValue || r.DistanceKm <= criteria.MaxDistanceKm.Value) &&
            (!criteria.MinAreaM2.HasValue || r.AreaM2 >= criteria.MinAreaM2.Value) &&
            (!criteria.MinRating.HasValue || r.Rating >= criteria.MinRating.Value) &&
            (string.IsNullOrWhiteSpace(criteria.RoomType) || string.Equals(r.RoomType, criteria.RoomType, StringComparison.OrdinalIgnoreCase)) &&
            (!criteria.VerifiedOnly || r.IsVerified) &&
            (!criteria.UnverifiedOnly || !r.IsVerified) &&
            criteria.SelectedAmenities.All(a => r.Amenities.Contains(a, StringComparer.OrdinalIgnoreCase))
        ).ToList();
    }

    public void RecalculatePreview()
    {
        var matches = EvaluateRooms(BuildCriteria());
        MatchingRoomCount = matches.Count;
    }

    [RelayCommand]
    private void ToggleAmenity(string amenity)
    {
        if (SelectedAmenities.Contains(amenity))
            SelectedAmenities.Remove(amenity);
        else
            SelectedAmenities.Add(amenity);

        RecalculatePreview();
    }

    [RelayCommand]
    private void ApplyFilters()
    {
        var criteria = BuildCriteria();
        var matches = EvaluateRooms(criteria);

        FilteredRooms.Clear();
        foreach (var item in matches)
            FilteredRooms.Add(item);

        ActiveTags.Clear();
        foreach (var tag in criteria.GetActiveTags())
            ActiveTags.Add(tag);

        HasActiveFilters = ActiveTags.Count > 0;
        MatchingRoomCount = matches.Count;
        FiltersApplied?.Invoke(criteria);
    }

    [RelayCommand]
    private void RemoveTag(ActiveFilterTag? tag)
    {
        if (tag is null) return;

        if (tag.Key == "Price") SelectedMaxPrice = null;
        else if (tag.Key == "Distance") SelectedMaxDistanceKm = null;
        else if (tag.Key == "Area") SelectedMinAreaM2 = null;
        else if (tag.Key == "Rating") SelectedMinRating = null;
        else if (tag.Key == "RoomType") SelectedRoomType = null;
        else if (tag.Key == "Verified") VerifiedOnly = false;
        else if (tag.Key == "Unverified") UnverifiedOnly = false;
        else if (tag.Key.StartsWith("Amenity:", StringComparison.Ordinal))
        {
            var amenityName = tag.Key["Amenity:".Length..];
            SelectedAmenities.Remove(amenityName);
        }

        ApplyFilters();
    }

    [RelayCommand]
    private void ResetFilters()
    {
        SelectedMaxPrice = null;
        SelectedMaxDistanceKm = null;
        SelectedMinAreaM2 = null;
        SelectedMinRating = null;
        SelectedRoomType = null;
        VerifiedOnly = false;
        UnverifiedOnly = false;
        SelectedAmenities.Clear();
        ApplyFilters();
    }
}

