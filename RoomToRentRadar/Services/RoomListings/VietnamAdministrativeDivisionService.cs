using System.Text.Json;
using System.Text.Json.Serialization;
using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.RoomListings;

/// <summary>
/// Offline administrative division adapter reading the shared embedded vietnam-divisions-2025.json dataset
/// used by the backend so province and ward codes stay strictly synchronized.
/// </summary>
public sealed class VietnamAdministrativeDivisionService : IAdministrativeDivisionService
{
    private const string ResourceName =
        "RoomToRentRadar.Resources.AdministrativeDivisions.vietnam-divisions-2025.json";

    private readonly Lazy<CatalogData> _catalog = new(LoadCatalog, LazyThreadSafetyMode.ExecutionAndPublication);

    public string DatasetVersion => _catalog.Value.Version;

    public Task<IReadOnlyList<AdministrativeProvinceModel>> GetProvincesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_catalog.Value.Provinces);
    }

    public Task<IReadOnlyList<AdministrativeWardModel>> GetWardsByProvinceAsync(string provinceCode, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(provinceCode))
        {
            return Task.FromResult<IReadOnlyList<AdministrativeWardModel>>([]);
        }

        var normalized = provinceCode.Trim();
        return Task.FromResult(_catalog.Value.WardsByProvince.TryGetValue(normalized, out var wards)
            ? wards
            : Array.Empty<AdministrativeWardModel>());
    }

    public bool TryGetProvince(string? provinceCode, out AdministrativeProvinceModel province)
    {
        if (string.IsNullOrWhiteSpace(provinceCode))
        {
            province = null!;
            return false;
        }

        return _catalog.Value.ProvinceLookup.TryGetValue(provinceCode.Trim(), out province!);
    }

    public bool TryGetWard(string? wardCode, out AdministrativeWardModel ward)
    {
        if (string.IsNullOrWhiteSpace(wardCode))
        {
            ward = null!;
            return false;
        }

        return _catalog.Value.WardLookup.TryGetValue(wardCode.Trim(), out ward!);
    }

    public bool IsWardInProvince(string? provinceCode, string? wardCode)
    {
        if (string.IsNullOrWhiteSpace(provinceCode) || string.IsNullOrWhiteSpace(wardCode))
        {
            return false;
        }

        return TryGetWard(wardCode, out var ward) &&
               string.Equals(ward.ProvinceCode, provinceCode.Trim(), StringComparison.Ordinal);
    }

    private static CatalogData LoadCatalog()
    {
        var assembly = typeof(VietnamAdministrativeDivisionService).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded administrative divisions resource '{ResourceName}' was not found.");

        var document = JsonSerializer.Deserialize<DatasetDocument>(stream)
            ?? throw new InvalidOperationException("Failed to deserialize administrative divisions dataset.");

        if (document.Provinces is null || document.Provinces.Count != 34)
        {
            throw new InvalidOperationException(
                $"Expected 34 provinces in administrative divisions dataset, found {document.Provinces?.Count ?? 0}.");
        }

        var provinces = new List<AdministrativeProvinceModel>(document.Provinces.Count);
        var provinceLookup = new Dictionary<string, AdministrativeProvinceModel>(document.Provinces.Count, StringComparer.Ordinal);
        var wardLookup = new Dictionary<string, AdministrativeWardModel>(4096, StringComparer.Ordinal);
        var wardsByProvince = new Dictionary<string, IReadOnlyList<AdministrativeWardModel>>(document.Provinces.Count, StringComparer.Ordinal);

        foreach (var provinceEntry in document.Provinces)
        {
            if (string.IsNullOrWhiteSpace(provinceEntry.Code) || string.IsNullOrWhiteSpace(provinceEntry.Name))
            {
                continue;
            }

            var provinceCode = provinceEntry.Code.Trim();
            var province = new AdministrativeProvinceModel(provinceCode, provinceEntry.Name.Trim());
            provinces.Add(province);
            provinceLookup[provinceCode] = province;

            var wardList = new List<AdministrativeWardModel>(provinceEntry.Wards?.Count ?? 0);
            if (provinceEntry.Wards is not null)
            {
                foreach (var wardEntry in provinceEntry.Wards)
                {
                    if (string.IsNullOrWhiteSpace(wardEntry.Code) || string.IsNullOrWhiteSpace(wardEntry.Name))
                    {
                        continue;
                    }

                    var wardCode = wardEntry.Code.Trim();
                    var ward = new AdministrativeWardModel(wardCode, wardEntry.Name.Trim(), provinceCode);
                    wardList.Add(ward);
                    wardLookup[wardCode] = ward;
                }
            }

            wardsByProvince[provinceCode] = wardList.AsReadOnly();
        }

        return new CatalogData(
            document.Version ?? string.Empty,
            provinces.AsReadOnly(),
            provinceLookup,
            wardLookup,
            wardsByProvince);
    }

    private sealed record CatalogData(
        string Version,
        IReadOnlyList<AdministrativeProvinceModel> Provinces,
        Dictionary<string, AdministrativeProvinceModel> ProvinceLookup,
        Dictionary<string, AdministrativeWardModel> WardLookup,
        Dictionary<string, IReadOnlyList<AdministrativeWardModel>> WardsByProvince);

    private sealed class DatasetDocument
    {
        [JsonPropertyName("version")]
        public string? Version { get; set; }

        [JsonPropertyName("effectiveDate")]
        public string? EffectiveDate { get; set; }

        [JsonPropertyName("provinces")]
        public List<ProvinceEntry>? Provinces { get; set; }
    }

    private sealed class ProvinceEntry
    {
        [JsonPropertyName("code")]
        public string? Code { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("wards")]
        public List<WardEntry>? Wards { get; set; }
    }

    private sealed class WardEntry
    {
        [JsonPropertyName("code")]
        public string? Code { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }
    }
}
