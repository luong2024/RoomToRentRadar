using System.Net;
using RoomToRentRadar.Models.RoomDetails;
using RoomToRentRadar.Infrastructure.Api;

namespace RoomToRentRadar.Services.RoomDetails;

/// <summary>
/// Fetches room details and similar rooms from the backend API.
/// </summary>
public sealed class RoomDetailService : IRoomDetailService
{
    private readonly IApiClient _apiClient;

    public RoomDetailService(IApiClient apiClient)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
    }

    public async Task<RoomDetailModel?> GetRoomDetailAsync(string roomId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return null;
        }

        var endpoint = $"api/rooms/{Uri.EscapeDataString(roomId.Trim())}";
        try
        {
            var dto = await _apiClient.GetAsync<RoomDetailApiDto>(endpoint, cancellationToken);
            return dto is null ? null : MapDtoToModel(dto);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<List<SimilarRoomModel>> GetSimilarRoomsAsync(string roomId, CancellationToken cancellationToken = default)
    {
        var detail = await GetRoomDetailAsync(roomId, cancellationToken);
        return detail?.SimilarRooms ?? [];
    }

    public async Task<RoomHouseRulesModel?> GetHouseRulesAsync(string roomId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return null;
        }

        var endpoint = $"api/v1/rooms/{Uri.EscapeDataString(roomId.Trim())}/house-rules";
        var dto = await _apiClient.GetAsync<RoomHouseRulesApiDto>(endpoint, cancellationToken);
        return dto is null ? null : MapHouseRulesDto(dto);
    }

    public async Task<List<HouseRulesVersionModel>> GetHouseRulesHistoryAsync(string roomId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return [];
        }

        var endpoint = $"api/v1/rooms/{Uri.EscapeDataString(roomId.Trim())}/house-rules/versions";
        var dtos = await _apiClient.GetAsync<List<HouseRulesVersionApiDto>>(endpoint, cancellationToken);
        return (dtos ?? []).Select(MapVersionDto).ToList();
    }

    public async Task<RoomHouseRulesModel?> UpdateHouseRulesAsync(
        string roomId,
        UpdateHouseRulesApiRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return null;
        }

        ArgumentNullException.ThrowIfNull(request);
        var endpoint = $"api/v1/rooms/{Uri.EscapeDataString(roomId.Trim())}/house-rules";
        var dto = await _apiClient.PutAsync<UpdateHouseRulesApiRequest, RoomHouseRulesApiDto>(endpoint, request, cancellationToken);
        return dto is null ? null : MapHouseRulesDto(dto);
    }

    private static RoomDetailModel MapDtoToModel(RoomDetailApiDto dto)
    {
        var status = ParseStatus(dto.Status, dto.IsAvailable);
        var isAvailable = status == ListingStatus.Available;
        var resolvedPhone = !string.IsNullOrWhiteSpace(dto.LandlordPhone)
            ? dto.LandlordPhone
            : dto.ContactInformation?.ContactPhone;

        return new RoomDetailModel
        {
            Id = dto.Id,
            Title = dto.Title,
            UnitLabel = dto.UnitLabel,
            Description = dto.Description,
            Price = dto.Price,
            Deposit = dto.Deposit,
            AreaSquareMeters = dto.Area,
            RoomType = dto.RoomType,
            Bedrooms = dto.Bedrooms,
            Bathrooms = dto.Bathrooms,
            Address = isAvailable ? dto.Address : string.Empty,
            Latitude = isAvailable ? dto.Latitude : null,
            Longitude = isAvailable ? dto.Longitude : null,
            Status = status,
            LastUpdated = dto.LastUpdatedDate,
            IsVerified = dto.IsVerified,
            IsAvailable = isAvailable,
            UnavailableMessage = dto.UnavailableMessage,
            ImageUrls = dto.ImageUrls ?? [],
            LandlordPhone = isAvailable ? resolvedPhone : null,
            LandlordName = !isAvailable || string.IsNullOrWhiteSpace(dto.ContactInformation?.ContactName)
                ? "Landlord information unavailable"
                : dto.ContactInformation.ContactName,
            AvailableRoomCount = dto.AvailableRoomCount,
            MaxOccupants = dto.MaxOccupants,
            AvailableFrom = dto.AvailableFrom,
            RentalFees = dto.RentalFees,
            AdministrativeAddress = isAvailable ? dto.AdministrativeAddress : null,
            ContactInformation = isAvailable ? dto.ContactInformation : null,
            Facilities = dto.Facilities,
            RentalRules = dto.RentalRules,
            HouseRules = dto.HouseRules ?? [],
            StructuredHouseRules = dto.StructuredHouseRules is null ? null : MapHouseRulesDto(dto.StructuredHouseRules),
            Amenities = (dto.Amenities ?? []).Select(amenity => new RoomAmenityModel
            {
                Name = amenity,
                IconGlyph = ResolveAmenityGlyph(amenity)
            }).ToList(),
            SimilarRooms = (dto.SimilarRooms ?? []).Select(similar => new SimilarRoomModel
            {
                Id = similar.Id,
                Title = similar.Title,
                Price = similar.Price,
                AreaSquareMeters = similar.Area,
                Address = similar.Address,
                ThumbnailUrl = similar.ThumbnailUrl,
                RoomType = similar.RoomType,
                IsVerified = similar.IsVerified
            }).ToList()
        };
    }

    private static ListingStatus ParseStatus(string? status, bool? isAvailable)
    {
        if (string.Equals(status, "Rented", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(status, "Occupied", StringComparison.OrdinalIgnoreCase))
        {
            return ListingStatus.Rented;
        }

        if (string.Equals(status, "Unavailable", StringComparison.OrdinalIgnoreCase) ||
            isAvailable is false)
        {
            return ListingStatus.Unavailable;
        }

        if (string.Equals(status, "Available", StringComparison.OrdinalIgnoreCase))
        {
            return ListingStatus.Available;
        }

        return isAvailable is true
            ? ListingStatus.Available
            : ListingStatus.Unavailable;
    }

    private static string ResolveAmenityGlyph(string amenity)
    {
        var lower = amenity.ToLowerInvariant();
        if (lower.Contains("wifi")) return "\uf8fe";
        if (lower.Contains("air condition") || lower.Contains("điều hòa")) return "\uf15f";
        if (lower.Contains("water heater") || lower.Contains("nóng lạnh")) return "\uf3e2";
        if (lower.Contains("washer") || lower.Contains("giặt")) return "\uf893";
        if (lower.Contains("parking") || lower.Contains("bãi xe")) return "\uf8c4";
        if (lower.Contains("security") || lower.Contains("camera") || lower.Contains("an ninh")) return "\uf6a4";
        return "\uf2c8";
    }

    private static RoomHouseRulesModel MapHouseRulesDto(RoomHouseRulesApiDto dto) =>
        new()
        {
            RoomId = dto.RoomId,
            LandlordId = dto.LandlordId,
            Version = dto.Version,
            QuietHours = dto.QuietHours,
            GuestPolicy = dto.GuestPolicy,
            CookingRules = dto.CookingRules,
            ParkingRules = dto.ParkingRules,
            AdditionalRules = dto.AdditionalRules ?? [],
            UpdatedAtUtc = dto.UpdatedAtUtc,
            UpdatedByUserId = dto.UpdatedByUserId,
            IsLegacyFallback = dto.IsLegacyFallback,
            AccessHoursType = dto.AccessHoursType,
            CurfewTime = dto.CurfewTime,
            LivesWithLandlord = dto.LivesWithLandlord,
            AllowsPets = dto.AllowsPets,
            AllowsCooking = dto.AllowsCooking,
            VisitorPolicy = dto.VisitorPolicy,
            VisitorConditions = dto.VisitorConditions,
            TenantGenderPreference = dto.TenantGenderPreference,
            MinimumLeaseMonths = dto.MinimumLeaseMonths,
            PaymentCycleMonths = dto.PaymentCycleMonths,
            HasRentalContract = dto.HasRentalContract
        };

    private static HouseRulesVersionModel MapVersionDto(HouseRulesVersionApiDto dto) =>
        new()
        {
            RoomId = dto.RoomId,
            Version = dto.Version,
            QuietHours = dto.QuietHours,
            GuestPolicy = dto.GuestPolicy,
            CookingRules = dto.CookingRules,
            ParkingRules = dto.ParkingRules,
            AdditionalRules = dto.AdditionalRules ?? [],
            ChangeNote = dto.ChangeNote,
            UpdatedAtUtc = dto.UpdatedAtUtc,
            UpdatedByUserId = dto.UpdatedByUserId,
            AccessHoursType = dto.AccessHoursType,
            CurfewTime = dto.CurfewTime,
            LivesWithLandlord = dto.LivesWithLandlord,
            AllowsPets = dto.AllowsPets,
            AllowsCooking = dto.AllowsCooking,
            VisitorPolicy = dto.VisitorPolicy,
            VisitorConditions = dto.VisitorConditions,
            TenantGenderPreference = dto.TenantGenderPreference,
            MinimumLeaseMonths = dto.MinimumLeaseMonths,
            PaymentCycleMonths = dto.PaymentCycleMonths,
            HasRentalContract = dto.HasRentalContract
        };
}
