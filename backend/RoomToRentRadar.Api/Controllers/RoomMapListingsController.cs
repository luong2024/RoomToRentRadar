using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Data;

namespace RoomToRentRadar.Api.Controllers;

[ApiController]
[Route("api/maps/rooms")]
public sealed class RoomMapListingsController(IMapRoomCatalog catalog) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RoomMapListingResponse>>> List(
        [FromQuery] int pageIndex = 0, [FromQuery] int pageSize = 100, CancellationToken cancellationToken = default)
    {
        if (pageIndex < 0 || pageSize is < 1 or > 100) return BadRequest();

        var rooms = await catalog.ListAsync(pageIndex, pageSize, cancellationToken);
        return Ok(rooms.Select(ToCard).ToArray());
    }

    private static RoomMapListingResponse ToCard(RoomPublication publication)
    {
        var room = publication.Listing;
        var amenities = room.AmenitiesCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var labels = new List<string>();
        var notes = Fold(room.Title + "\n" + room.Description);
        if (HasLabel(amenities, "Chung chủ") || Declares(notes, "chung chu")) labels.Add("Chung chủ");
        if (Fold(room.RoomType) == "o ghep" || HasLabel(amenities, "Ở ghép") || Declares(notes, "o ghep")) labels.Add("Ở ghép");
        if (HasLabel(amenities, "Pass lại") || Declares(notes, "pass lai|sang nhuong")) labels.Add("Pass lại");
        if (HasLabel(amenities, "Qua trung gian") || Declares(notes, "qua trung gian|qua moi gioi")) labels.Add("Qua trung gian");
        if (HasLabel(amenities, "Được nuôi thú cưng") ||
            Declares(notes, "(?:duoc|cho(?: phep)?) nuoi (?:thu cung|pet|cho meo)"))
            labels.Add("Được nuôi thú cưng");
        if (room.Status == RoomListingRepository.RentedMapStatus)
            labels.Add("Đã cho thuê");
        else if (room.Status == Constants.ListingStatuses.Unavailable)
            labels.Add(HasLabel(amenities, "Đã cho thuê") || Declares(notes, "da cho thue") ? "Đã cho thuê" : "Tạm ngưng");

        return new RoomMapListingResponse(room.Id, room.Title, room.MonthlyRent, room.Area, room.RoomType, room.Address,
            room.Ward, room.Latitude, room.Longitude, room.DistanceToCampusKm, room.Status, amenities, labels,
            publication.Details.Electricity, publication.Details.Water);
    }

    private static bool HasLabel(string[] amenities, string label) =>
        amenities.Any(amenity => string.Equals(amenity, label, StringComparison.OrdinalIgnoreCase));

    private static bool Declares(string notes, string phrase)
    {
        // A negative mention anywhere in the listing overrides an ambiguous positive mention.
        var term = $@"\b(?:{phrase})\b";
        return Regex.IsMatch(notes, term, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(30)) &&
            !Regex.IsMatch(notes, $@"\b(?:khong|cam|chua|chang)\b[^,.!?;\r\n]{{0,26}}{term}",
                RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(30));
    }

    private static string Fold(string text)
    {
        var normalized = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        return string.Concat(normalized.Where(character =>
            CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)).Replace('đ', 'd');
    }
}
