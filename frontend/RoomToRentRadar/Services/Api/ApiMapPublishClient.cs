using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;

namespace RoomToRentRadar.Services.Api;

public sealed class ApiMapPublishClient([FromKeyedServices(ApiMapPublishClient.Transport)] HttpClient http)
{
    public const string Transport = "map-listing-upload";

    public async Task<PublishedMapRoom> PublishAsync(MapRoomDraft listing, IReadOnlyList<FileResult> photos)
    {
        using var form = new MultipartFormDataContent();
        void Add(string field, string value) => form.Add(new StringContent(value), field);
        Add("Title", listing.Title);
        Add("Address", listing.Address);
        Add("Ward", listing.Ward);
        Add("MonthlyRent", listing.MonthlyRent.ToString(CultureInfo.InvariantCulture));
        Add("Deposit", listing.Deposit.ToString(CultureInfo.InvariantCulture));
        Add("Area", listing.Area.ToString(CultureInfo.InvariantCulture));
        Add("RoomType", listing.RoomType);
        Add("Description", listing.Description);
        Add("Amenities", listing.Amenities);
        Add("Electricity", listing.Electricity);
        Add("Water", listing.Water);
        if (listing.Version is { } version) Add("Version", version);
        Add("Latitude", listing.Latitude.ToString(CultureInfo.InvariantCulture));
        Add("Longitude", listing.Longitude.ToString(CultureInfo.InvariantCulture));
        Add("RequestId", listing.RequestId.ToString());
        foreach (var label in listing.Labels) Add("Labels", label);
        foreach (var photo in photos)
        {
            var stream = await photo.OpenReadAsync();
            form.Add(new StreamContent(stream), "Photos", Path.GetFileName(photo.FileName));
        }

        using var response = listing.Id > 0
            ? await http.PutAsync(FormattableString.Invariant($"api/rooms/{listing.Id}/publication"), form)
            : await http.PostAsync("api/rooms", form);
        await EnsureSuccessAsync(response);
        return await response.Content.ReadFromJsonAsync(MapPublishJsonContext.Default.PublishedMapRoom)
            ?? throw new InvalidOperationException("Tin đăng chưa có phản hồi xác nhận.");
    }

    public async Task<IReadOnlyList<ManagedMapRoom>> GetManagedRoomsAsync(bool moderation, int pageIndex)
    {
        var root = moderation ? "api/rooms/moderation" : "api/rooms/my-listings";
        return await http.GetFromJsonAsync(FormattableString.Invariant($"{root}?pageIndex={pageIndex}"),
            MapPublishJsonContext.Default.ListManagedMapRoom) ?? [];
    }

    public async Task ChangeStatusAsync(ManagedMapRoom room, string status, string note)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, FormattableString.Invariant($"api/rooms/{room.Id}/status"))
        {
            Content = JsonContent.Create(new MapRoomStatusChange(status, room.Version, note),
                MapPublishJsonContext.Default.MapRoomStatusChange)
        };
        using var response = await http.SendAsync(request);
        await EnsureSuccessAsync(response);
    }

    public async Task<ImageSource?> GetPhotoAsync(int roomId, string key)
    {
        if (!key.StartsWith("u/", StringComparison.Ordinal))
            return Uri.TryCreate(key, UriKind.Absolute, out _) ? null : ImageSource.FromFile(Path.GetFileName(key));

        var fileName = Uri.EscapeDataString(Path.GetFileName(key));
        var bytes = await http.GetByteArrayAsync(FormattableString.Invariant($"api/rooms/{roomId}/photos/files/{fileName}"));
        return ImageSource.FromStream(() => new MemoryStream(bytes));
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            PublishMapError? error = null;
            try { error = await response.Content.ReadFromJsonAsync(MapPublishJsonContext.Default.PublishMapError); }
            catch (JsonException) { }
            throw new HttpRequestException(error?.Message ?? "Chưa gửi được tin đăng.", null, response.StatusCode);
        }
    }
}

public sealed record MapRoomDraft(
    int Id, string? Version, Guid RequestId, string Title, string Address, string Ward, decimal MonthlyRent, decimal Deposit, double Area,
    string RoomType, string Description, string Amenities, string Electricity, string Water,
    double Latitude, double Longitude, string[] Labels);

public sealed record PublishedMapRoom(int Id, string Status);
public sealed record ManagedMapRoom(
    int Id, string Title, string Address, string Ward, decimal MonthlyRent, decimal Deposit, double Area,
    string RoomType, string Description, string Amenities, double Latitude, double Longitude,
    string Electricity, string Water, string Status, string Version, string ModerationNote,
    string LandlordName, string[] Photos)
{
    public string StatusLabel => Status switch
    {
        "PendingReview" => "Chờ duyệt",
        "Available" => "Đã duyệt",
        "Rejected" => "Từ chối",
        "ChangesRequested" => "Cần chỉnh sửa",
        "Rented" => "Đã cho thuê",
        "Unavailable" => "Tạm ngưng",
        _ => Status
    };
}

internal sealed record PublishMapError(string? Message);
internal sealed record MapRoomStatusChange(string Status, string Version, string Note);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(PublishedMapRoom))]
[JsonSerializable(typeof(PublishMapError))]
[JsonSerializable(typeof(List<ManagedMapRoom>))]
[JsonSerializable(typeof(MapRoomStatusChange))]
internal sealed partial class MapPublishJsonContext : JsonSerializerContext;
