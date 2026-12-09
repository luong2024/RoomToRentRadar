namespace RoomToRentRadar.Api.Models;

public sealed record RoomMapListingResponse(
    int Id, string Title, decimal MonthlyRent, double Area, string RoomType,
    string Address, string Ward, double Latitude, double Longitude, double DistanceToCampusKm,
    string Status, IReadOnlyList<string> Amenities, IReadOnlyList<string> Labels, string Electricity, string Water);
