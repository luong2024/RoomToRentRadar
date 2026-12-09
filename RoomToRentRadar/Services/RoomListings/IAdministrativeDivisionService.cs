using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// Outbound port providing Vietnam's post-2025 administrative division catalog (34 provinces and wards).
/// </summary>
public interface IAdministrativeDivisionService
{
    string DatasetVersion { get; }
    Task<IReadOnlyList<AdministrativeProvinceModel>> GetProvincesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AdministrativeWardModel>> GetWardsByProvinceAsync(string provinceCode, CancellationToken cancellationToken = default);
    bool TryGetProvince(string? provinceCode, out AdministrativeProvinceModel province);
    bool TryGetWard(string? wardCode, out AdministrativeWardModel ward);
    bool IsWardInProvince(string? provinceCode, string? wardCode);
}
