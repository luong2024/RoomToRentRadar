using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Services.Api;

public sealed class ApiRoomMapClient(HttpClient http)
{
    public async Task<IReadOnlyList<MapRoomCard>> ListAsync(int pageIndex, int pageSize)
    {
        var uri = string.Create(CultureInfo.InvariantCulture, $"api/maps/rooms?pageIndex={pageIndex}&pageSize={pageSize}");
        return await http.GetFromJsonAsync(uri, MapRoomJsonContext.Default.ListMapRoomCard) ?? [];
    }
}

public sealed record MapRoomCard(
    int Id, string Title, decimal MonthlyRent, double Area, string RoomType,
    string Address, string Ward, double Latitude, double Longitude, double DistanceToCampusKm,
    string Status, string[] Amenities, string[] Labels, string Electricity, string Water)
{
    public RoomListing ToRoom() => new()
    {
        Id = Id, Title = Title, MonthlyRent = MonthlyRent, Area = Area, RoomType = RoomType,
        Address = Address, Ward = Ward, Latitude = Latitude, Longitude = Longitude,
        DistanceToCampusKm = DistanceToCampusKm, Status = Status, IsVerified = true,
        AmenitiesCsv = string.Join(", ", Amenities)
    };
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(List<MapRoomCard>))]
internal sealed partial class MapRoomJsonContext : JsonSerializerContext;
