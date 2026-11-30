using System.Globalization;
using RoomToRentRadar.Models;
using RoomToRentRadar.Shared.Listings;

namespace RoomToRentRadar.ViewModels;

/// <summary>
/// Draft filter selections edited in the home filter panel. The view model owns
/// the bound text properties; this type owns the non-text selections and turns
/// the whole draft into an API filter DTO.
/// </summary>
internal sealed class HomeFilterDraft
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    public RoomType? RoomType { get; private set; }

    public CampusOption? Campus { get; private set; }

    public int DistanceKm { get; private set; } = HomeFilterOptions.DefaultDistanceKm;

    public void SelectRoomType(RoomType? roomType) => RoomType = roomType;

    public void SelectCampus(CampusOption? campus) => Campus = campus;

    public void SelectDistance(int kilometres) => DistanceKm = kilometres;

    public void Reset()
    {
        RoomType = null;
        Campus = null;
        DistanceKm = HomeFilterOptions.DefaultDistanceKm;
    }

    public void SyncFrom(ActiveListingFiltersDto? filters)
    {
        if (filters is null)
        {
            Reset();
            return;
        }

        RoomType = filters.RoomType;
        Campus = filters.CampusLat is { } lat && filters.CampusLng is { } lng
            ? HomeFilterOptions.Campuses.FirstOrDefault(option => option.Lat == lat && option.Lng == lng)
            : null;
        DistanceKm = filters.MaxDistanceKm is { } kilometres
            ? (int)kilometres
            : HomeFilterOptions.DefaultDistanceKm;
    }

    public bool TryBuild(
        string priceMinText,
        string priceMaxText,
        string areaMinText,
        string areaMaxText,
        out ActiveListingFiltersDto? filters,
        out string error)
    {
        filters = null;

        if (!TryParsePrice(priceMinText, out var minPrice, out error)
            || !TryParsePrice(priceMaxText, out var maxPrice, out error)
            || !TryParseArea(areaMinText, out var minArea, out error)
            || !TryParseArea(areaMaxText, out var maxArea, out error))
        {
            return false;
        }

        if (minPrice is { } lowestPrice && maxPrice is { } highestPrice && lowestPrice > highestPrice)
        {
            error = "Giá tối thiểu không được lớn hơn giá tối đa.";
            return false;
        }

        if (minArea is { } smallestArea && maxArea is { } largestArea && smallestArea > largestArea)
        {
            error = "Diện tích tối thiểu không được lớn hơn diện tích tối đa.";
            return false;
        }

        double? campusLat = null;
        double? campusLng = null;
        double? maxDistanceKm = null;
        if (Campus is { } campus)
        {
            campusLat = campus.Lat;
            campusLng = campus.Lng;
            maxDistanceKm = DistanceKm;
        }

        var hasFilters = minPrice is not null
            || maxPrice is not null
            || minArea is not null
            || maxArea is not null
            || RoomType is not null
            || Campus is not null;

        if (hasFilters)
        {
            filters = new ActiveListingFiltersDto(
                minPrice,
                maxPrice,
                minArea,
                maxArea,
                null,
                RoomType,
                campusLat,
                campusLng,
                maxDistanceKm);
        }

        return true;
    }

    public static string? DescribePrice(long? min, long? max)
    {
        if (min is null && max is null)
            return null;

        if (min is { } lowest && max is { } highest)
            return $"Giá {FormatMillions(lowest)} – {FormatMillions(highest)} triệu";

        if (min is { } onlyMin)
            return $"Giá từ {FormatMillions(onlyMin)} triệu";

        return max is { } onlyMax ? $"Giá tối đa {FormatMillions(onlyMax)} triệu" : null;
    }

    public static string? DescribeArea(double? min, double? max)
    {
        if (min is null && max is null)
            return null;

        if (min is { } smallest && max is { } largest)
            return $"DT {FormatNumber(smallest)} – {FormatNumber(largest)} m²";

        if (min is { } onlyMin)
            return $"DT từ {FormatNumber(onlyMin)} m²";

        return max is { } onlyMax ? $"DT tối đa {FormatNumber(onlyMax)} m²" : null;
    }

    public static string FormatMillions(long vnd) => FormatNumber(vnd / 1_000_000d);

    public static string FormatNumber(double value) => value.ToString("0.##", Vietnamese);

    private static bool TryParsePrice(string? text, out long? value, out string error)
    {
        value = null;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        if (!TryParseNumber(text, out var millions) || millions < 0)
        {
            error = "Giá thuê phải là số không âm (triệu đồng).";
            return false;
        }

        var wholeVnd = millions * 1_000_000d;
        // long.MaxValue rounds to 2^63 as a double; reject that exclusive bound
        // before converting so a large valid-looking input cannot wrap negative.
        if (!double.IsFinite(wholeVnd) || wholeVnd >= 9223372036854775808d)
        {
            error = "Giá thuê quá lớn.";
            return false;
        }

        value = (long)Math.Round(wholeVnd, MidpointRounding.AwayFromZero);
        return true;
    }

    private static bool TryParseArea(string? text, out double? value, out string error)
    {
        value = null;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        if (!TryParseNumber(text, out var area) || area < 0)
        {
            error = "Diện tích phải là số không âm (m²).";
            return false;
        }

        value = area;
        return true;
    }

    private static bool TryParseNumber(string text, out double value)
    {
        var normalized = text.Trim().Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value);
    }
}
