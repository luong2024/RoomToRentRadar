using System;

namespace RoomToRentRadar.Utilities;

/// <summary>
/// Cung cấp ảnh dự phòng đồng nhất, badge ảnh và dữ liệu PNG hợp lệ dùng chung cho toàn bộ Frontend (DRY).
/// Pure C# để sử dụng được cả trong MAUI App và Unit Tests (net10.0).
/// </summary>
public static class RoomPhotoFallbackProvider
{
    public const string DefaultBackendBaseUrl = "http://localhost:5000";

    private const string SamplePngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==";

    public static byte[] CreateSamplePngBytes() => Convert.FromBase64String(SamplePngBase64);

    public static string ResolveRoomPhotoUrl(string roomId, string? rawUrl, int width = 700, int height = 460)
    {
        if (!string.IsNullOrWhiteSpace(rawUrl))
        {
            var trimmed = rawUrl.Trim();
            if (trimmed.StartsWith("/media/", StringComparison.OrdinalIgnoreCase))
            {
                return $"{DefaultBackendBaseUrl}{trimmed}";
            }

            if (!trimmed.Equals("placeholder_room.png", StringComparison.OrdinalIgnoreCase)
                && !trimmed.Contains("cdn.example", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed;
            }
        }

        var normalized = (roomId ?? string.Empty).Trim().ToLowerInvariant();
        var photoSlug = normalized switch
        {
            "room-2026-002" or "room-ictu-002" or "room-map-002" => "photo-1502672260266-1c1ef2d93688",
            "room-2026-003" or "room-ictu-003" or "room-map-003" => "photo-1598928506311-c55ded91a20c",
            "room-2026-004" or "room-ictu-004" or "room-map-004" or "room-2026-009" => "photo-1555854877-bab0e564b8d5",
            "room-2026-005" or "room-ictu-005" or "room-map-005" => "photo-1560448204-e02f11c3d0e2",
            "room-2026-006" or "room-ictu-006" or "room-map-006" => "photo-1505693416388-ac5ce068fe85",
            "room-2026-007" or "room-map-007" => "photo-1616594039964-ae9021a400a0",
            "room-2026-008" or "room-map-008" => "photo-1595526114035-0d45ed16cfbf",
            _ => "photo-1522708323590-d24dbb6b0267"
        };

        return $"https://images.unsplash.com/{photoSlug}?auto=format&fit=crop&w={width}&h={height}&q=80";
    }

    public static string ResolvePhotoBadge(string roomId) => (roomId ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "room-2026-001" => "6 ảnh • 360°",
        "room-2026-002" => "8 ảnh • 360°",
        "room-2026-005" => "10 ảnh • 360°",
        "room-2026-008" => "9 ảnh • 360°",
        _ => "5 ảnh"
    };
}
