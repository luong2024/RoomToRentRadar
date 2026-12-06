using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace RoomToRentRadar.Models.Contracts;

/// <summary>
/// Thông tin ảnh phòng trọ gửi kèm yêu cầu đăng tin (US08 / T08.1 & T08.2).
/// </summary>
public sealed class CreateListingPhotoPayload
{
    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("contentType")]
    public string ContentType { get; set; } = "image/jpeg";

    [JsonPropertyName("sizeBytes")]
    public long SizeBytes { get; set; }

    [JsonPropertyName("localPathOrUrl")]
    public string LocalPathOrUrl { get; set; } = string.Empty;

    [JsonPropertyName("is360")]
    public bool Is360 { get; set; }

    [JsonPropertyName("order")]
    public int Order { get; set; }
}

/// <summary>
/// Nội quy phòng trọ đính kèm khi chủ trọ tạo tin mới (US08 / T08.1).
/// </summary>
public sealed class CreateListingHouseRulesPayload
{
    [JsonPropertyName("quietHours")]
    public string QuietHours { get; set; } = string.Empty;

    [JsonPropertyName("guestPolicy")]
    public string GuestPolicy { get; set; } = string.Empty;

    [JsonPropertyName("cookingRules")]
    public string CookingRules { get; set; } = string.Empty;

    [JsonPropertyName("parkingRules")]
    public string ParkingRules { get; set; } = string.Empty;
}

/// <summary>
/// Request gửi lên POST /api/v1/landlord/listings (US08 / T08.2).
/// </summary>
public sealed class CreateListingRequestContract
{
    [JsonPropertyName("campusId")]
    public string CampusId { get; set; } = "ictu-main";

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("rent")]
    public decimal Rent { get; set; }

    [JsonPropertyName("deposit")]
    public decimal Deposit { get; set; }

    [JsonPropertyName("area")]
    public double Area { get; set; }

    [JsonPropertyName("roomType")]
    public string RoomType { get; set; } = "Phòng khép kín";

    [JsonPropertyName("address")]
    public string Address { get; set; } = string.Empty;

    [JsonPropertyName("latitude")]
    public double Latitude { get; set; } = 21.5850;

    [JsonPropertyName("longitude")]
    public double Longitude { get; set; } = 105.8066;

    [JsonPropertyName("amenities")]
    public List<string> Amenities { get; set; } = [];

    [JsonPropertyName("houseRules")]
    public CreateListingHouseRulesPayload HouseRules { get; set; } = new();

    [JsonPropertyName("contactName")]
    public string ContactName
    {
        get => LandlordName;
        set => LandlordName = value ?? string.Empty;
    }

    [JsonPropertyName("contactPhone")]
    public string ContactPhone
    {
        get => LandlordPhone;
        set => LandlordPhone = value ?? string.Empty;
    }

    [JsonPropertyName("landlordName")]
    public string LandlordName { get; set; } = string.Empty;

    [JsonPropertyName("landlordPhone")]
    public string LandlordPhone { get; set; } = string.Empty;

    [JsonPropertyName("photos")]
    public List<CreateListingPhotoPayload> Photos { get; set; } = [];
}

/// <summary>
/// Response trả về từ POST /api/v1/landlord/listings với trạng thái PendingReview.
/// Hỗ trợ map cả LandlordListingDto từ Backend ("id", "statusLabel", "createdAt") lẫn mock/test ("listingId", "message").
/// </summary>
public sealed class CreateListingResponseContract
{
    private string _listingId = string.Empty;
    private string _message = string.Empty;

    [JsonPropertyName("id")]
    public string Id
    {
        get => _listingId;
        set => _listingId = value ?? string.Empty;
    }

    [JsonPropertyName("listingId")]
    public string ListingId
    {
        get => _listingId;
        set => _listingId = value ?? string.Empty;
    }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "PendingReview";

    [JsonPropertyName("statusLabel")]
    public string StatusLabel { get; set; } = string.Empty;

    [JsonPropertyName("isVerified")]
    public bool IsVerified { get; set; }

    [JsonPropertyName("moderationStatus")]
    public string ModerationStatus { get; set; } = "PendingReview";

    [JsonPropertyName("createdAt")]
    public DateTimeOffset SubmittedAt { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("message")]
    public string Message
    {
        get => !string.IsNullOrWhiteSpace(_message) ? _message : StatusLabel;
        set => _message = value ?? string.Empty;
    }
}

/// <summary>
/// Tạo payload multipart/form-data khớp endpoint Backend POST /api/v1/landlord/listings (T08.2).
/// </summary>
public static class CreateListingMultipartBuilder
{
    private static readonly byte[] FallbackPng1x1 =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53,
        0xDE, 0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41, 0x54, 0x78, 0x9C, 0x63, 0xF8, 0xFF, 0xFF, 0x3F,
        0x00, 0x05, 0xFE, 0x02, 0xFE, 0x0D, 0xEF, 0x46, 0xB8, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E,
        0x44, 0xAE, 0x42, 0x60, 0x82
    ];

    private static readonly byte[] FallbackPng2x1 =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x01, 0x08, 0x02, 0x00, 0x00, 0x00, 0x7B, 0x40, 0xE8,
        0xDD, 0x00, 0x00, 0x00, 0x0B, 0x49, 0x44, 0x41, 0x54, 0x78, 0x9C, 0x63, 0xF8, 0x0F, 0x06, 0x00,
        0x14, 0xF2, 0x05, 0xFB, 0xA4, 0x0D, 0x7C, 0x5E, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44,
        0xAE, 0x42, 0x60, 0x82
    ];

    public static byte[] GetFallbackPngBytes(bool is360) => is360 ? FallbackPng2x1 : FallbackPng1x1;

    public static async Task<MultipartFormDataContent> BuildAsync(
        CreateListingRequestContract request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var content = new MultipartFormDataContent();
        AddTextField(content, "campusId", request.CampusId);
        AddTextField(content, "title", request.Title);
        AddTextField(content, "description", request.Description);
        AddTextField(content, "rent", request.Rent.ToString(CultureInfo.InvariantCulture));
        AddTextField(content, "deposit", request.Deposit.ToString(CultureInfo.InvariantCulture));
        var normalizedRoomType = string.Equals(request.RoomType?.Trim(), "Phòng khép kín", StringComparison.OrdinalIgnoreCase)
            ? "Khép kín"
            : (request.RoomType ?? string.Empty).Trim();

        AddTextField(content, "area", request.Area.ToString(CultureInfo.InvariantCulture));
        AddTextField(content, "roomType", normalizedRoomType);
        AddTextField(content, "address", request.Address);
        AddTextField(content, "latitude", request.Latitude.ToString(CultureInfo.InvariantCulture));
        AddTextField(content, "longitude", request.Longitude.ToString(CultureInfo.InvariantCulture));
        AddTextField(content, "contactName", request.LandlordName);
        AddTextField(content, "contactPhone", request.LandlordPhone);
        AddTextField(content, "quietHours", request.HouseRules?.QuietHours ?? string.Empty);
        AddTextField(content, "guestPolicy", request.HouseRules?.GuestPolicy ?? string.Empty);
        AddTextField(content, "cookingRules", request.HouseRules?.CookingRules ?? string.Empty);
        AddTextField(content, "parkingRules", request.HouseRules?.ParkingRules ?? string.Empty);

        foreach (var amenity in request.Amenities)
        {
            if (!string.IsNullOrWhiteSpace(amenity))
            {
                AddTextField(content, "amenities", amenity);
            }
        }

        foreach (var photo in request.Photos)
        {
            var hasLocalFile = !string.IsNullOrWhiteSpace(photo.LocalPathOrUrl) && File.Exists(photo.LocalPathOrUrl);
            var bytes = hasLocalFile
                ? await File.ReadAllBytesAsync(photo.LocalPathOrUrl, cancellationToken)
                : GetFallbackPngBytes(photo.Is360);

            var fileName = string.IsNullOrWhiteSpace(photo.FileName) ? "photo.jpg" : photo.FileName;
            var contentType = hasLocalFile && !string.IsNullOrWhiteSpace(photo.ContentType)
                ? photo.ContentType
                : (!hasLocalFile ? "image/png" : "image/jpeg");

            var fileContent = new ByteArrayContent(bytes);
            fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            content.Add(fileContent, "photos", fileName);
            AddTextField(content, "is360", photo.Is360 ? "true" : "false");
        }

        return content;
    }

    private static void AddTextField(MultipartFormDataContent content, string name, string value)
        => content.Add(new StringContent(value ?? string.Empty), name);
}
