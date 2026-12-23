using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Adapters.Outbound.AdministrativeDivisions;

/// <summary>
/// Embedded JSON catalog for Vietnam's 34 post-2025 provinces/cities and 3,321 wards/communes
/// under Resolution 202/2025/QH15 and Decision 19/2025/QD-TTg.
/// </summary>
public sealed class VietnamAdministrativeDivisionCatalog : IAdministrativeDivisionCatalog
{
    private const string ResourceName =
        "RoomToRentRadar.Adapters.Outbound.AdministrativeDivisions.vietnam-divisions-2025.json";

    private readonly Dictionary<string, AdministrativeProvinceInfo> _provinces;
    private readonly Dictionary<string, AdministrativeWardInfo> _wards;

    public string DatasetVersion { get; }
    public DateOnly EffectiveDate { get; }
    public int ProvinceCount => _provinces.Count;
    public int WardCount => _wards.Count;

    public VietnamAdministrativeDivisionCatalog()
    {
        var assembly = typeof(VietnamAdministrativeDivisionCatalog).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded administrative divisions resource '{ResourceName}' was not found.");

        var dataset = JsonSerializer.Deserialize<DatasetDocument>(stream)
            ?? throw new InvalidOperationException("Failed to deserialize administrative divisions dataset.");

        if (dataset.Provinces is null || dataset.Provinces.Count != 34)
        {
            throw new InvalidOperationException(
                $"Expected 34 provinces in administrative divisions dataset, found {dataset.Provinces?.Count ?? 0}.");
        }

        DatasetVersion = dataset.Version;
        EffectiveDate = DateOnly.ParseExact(dataset.EffectiveDate, "yyyy-MM-dd");

        _provinces = new Dictionary<string, AdministrativeProvinceInfo>(dataset.Provinces.Count, StringComparer.Ordinal);
        _wards = new Dictionary<string, AdministrativeWardInfo>(4096, StringComparer.Ordinal);

        foreach (var province in dataset.Provinces)
        {
            if (string.IsNullOrWhiteSpace(province.Code) || string.IsNullOrWhiteSpace(province.Name))
            {
                throw new InvalidOperationException("Administrative divisions dataset contains an invalid province entry.");
            }

            var provinceCode = province.Code.Trim();
            _provinces.Add(provinceCode, new AdministrativeProvinceInfo(provinceCode, province.Name.Trim()));

            if (province.Wards is null)
            {
                continue;
            }

            foreach (var ward in province.Wards)
            {
                if (string.IsNullOrWhiteSpace(ward.Code) || string.IsNullOrWhiteSpace(ward.Name))
                {
                    throw new InvalidOperationException($"Administrative divisions dataset contains an invalid ward under province '{provinceCode}'.");
                }

                var wardCode = ward.Code.Trim();
                _wards.Add(wardCode, new AdministrativeWardInfo(wardCode, ward.Name.Trim(), provinceCode));
            }
        }
    }

    public bool ProvinceExists(string? provinceCode) =>
        !string.IsNullOrWhiteSpace(provinceCode) && _provinces.ContainsKey(provinceCode.Trim());

    public bool TryGetProvince(string? provinceCode, out AdministrativeProvinceInfo province)
    {
        if (string.IsNullOrWhiteSpace(provinceCode))
        {
            province = null!;
            return false;
        }

        return _provinces.TryGetValue(provinceCode.Trim(), out province!);
    }

    public bool TryGetWard(string? wardCode, out AdministrativeWardInfo ward)
    {
        if (string.IsNullOrWhiteSpace(wardCode))
        {
            ward = null!;
            return false;
        }

        return _wards.TryGetValue(wardCode.Trim(), out ward!);
    }

    public bool TryResolve(string? provinceCode, string? wardCode, out AdministrativeDivisionInfo division)
    {
        if (!TryGetProvince(provinceCode, out var province) ||
            !TryGetWard(wardCode, out var ward) ||
            !string.Equals(ward.ProvinceCode, province.Code, StringComparison.Ordinal))
        {
            division = null!;
            return false;
        }

        division = new AdministrativeDivisionInfo(province.Code, province.Name, ward.Code, ward.Name);
        return true;
    }

    private sealed class DatasetDocument
    {
        [JsonPropertyName("version")]
        public string Version { get; set; } = string.Empty;

        [JsonPropertyName("effectiveDate")]
        public string EffectiveDate { get; set; } = string.Empty;

        [JsonPropertyName("provinces")]
        public List<ProvinceEntry> Provinces { get; set; } = [];
    }

    private sealed class ProvinceEntry
    {
        [JsonPropertyName("code")]
        public string Code { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("wards")]
        public List<WardEntry> Wards { get; set; } = [];
    }

    private sealed class WardEntry
    {
        [JsonPropertyName("code")]
        public string Code { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;
    }
}
