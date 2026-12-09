namespace RoomToRentRadar.Application.Ports.Outbound;

public sealed record AdministrativeProvinceInfo(string Code, string Name);

public sealed record AdministrativeWardInfo(string Code, string Name, string ProvinceCode);

public sealed record AdministrativeDivisionInfo(
    string ProvinceCode,
    string ProvinceName,
    string WardCode,
    string WardName);

/// <summary>
/// Authoritative catalog for validating Vietnamese administrative provinces and wards.
/// </summary>
public interface IAdministrativeDivisionCatalog
{
    string DatasetVersion { get; }
    DateOnly EffectiveDate { get; }
    bool ProvinceExists(string? provinceCode);
    bool TryGetProvince(string? provinceCode, out AdministrativeProvinceInfo province);
    bool TryGetWard(string? wardCode, out AdministrativeWardInfo ward);
    bool TryResolve(string? provinceCode, string? wardCode, out AdministrativeDivisionInfo division);
}
