using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Addresses;

namespace RoomToRentRadar.Services.Listings.Core;

/// <summary>Cascading level of the SCR-LL-02 address pickers (BR-ADDR-01).</summary>
public enum AddressLevel
{
    Province,
    Ward,
    Hamlet
}

/// <summary>Load state of one picker level; the UI shows Loading/Empty/Error/Retry from this (ADD-10).</summary>
public enum AddressLoadState
{
    Idle,
    Loading,
    Loaded,
    Empty,
    Error
}

/// <summary>Stored catalog ids/names restored from a draft (ADD-11, ADD-12).</summary>
public sealed record AddressRestoreSelection(
    string? ProvinceId,
    string? ProvinceName,
    string? WardId,
    string? WardName,
    string? HamletId,
    string? HamletName,
    AddressSubdivisionKind? HamletKind);

/// <summary>One bindable picker row; <see cref="BadgeKey"/> is set only for Hamlet/Street options.</summary>
public sealed record AddressPickerOption(
    AddressLevel Level,
    string Id,
    string Name,
    string? BadgeKey,
    bool IsSelected);

/// <summary>
/// UI-agnostic Province → Ward → optional Hamlet/Street selector state (BR-ADDR-01..04,
/// docs/api/openapi.yaml Addresses). Downloads the read-only catalog through
/// <see cref="IAddressCatalogGateway"/> and keeps an in-memory session cache; it owns no
/// page, form or persistent storage.
/// </summary>
public sealed class AddressSelectionController : IDisposable
{
    private const string HamletBadgeKey = "ListingEditor_AddressPicker_Hamlet";
    private const string StreetBadgeKey = "ListingEditor_AddressPicker_Street";

    private readonly IAddressCatalogGateway _gateway;
    private readonly Dictionary<string, IReadOnlyList<AddressWardDto>> _wardCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<AddressHamletDto>> _hamletCache = new(StringComparer.Ordinal);

    private IReadOnlyList<AddressProvinceDto>? _provinceCache;
    private CancellationTokenSource? _provinceCts;
    private CancellationTokenSource? _wardCts;
    private CancellationTokenSource? _hamletCts;
    private int _provinceSequence;
    private int _wardSequence;
    private int _hamletSequence;
    private bool _disposed;

    public AddressSelectionController(IAddressCatalogGateway gateway)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
    }

    public ObservableCollection<AddressProvinceDto> Provinces { get; } = [];

    public ObservableCollection<AddressWardDto> Wards { get; } = [];

    public ObservableCollection<AddressHamletDto> Hamlets { get; } = [];

    public AddressProvinceDto? SelectedProvince { get; private set; }

    public AddressWardDto? SelectedWard { get; private set; }

    public AddressHamletDto? SelectedHamlet { get; private set; }

    public AddressLoadState ProvinceState { get; private set; } = AddressLoadState.Idle;

    public AddressLoadState WardState { get; private set; } = AddressLoadState.Idle;

    public AddressLoadState HamletState { get; private set; } = AddressLoadState.Idle;

    public bool IsInitialized { get; private set; }

    public string? SelectedProvinceName => SelectedProvince?.Name;

    public string? SelectedWardName => SelectedWard?.Name;

    public string? SelectedHamletName => SelectedHamlet?.Name;

    /// <summary>First load of the Location step; a single supported province is preselected (ADD-01).</summary>
    public async Task EnsureInitializedAsync(CancellationToken ct = default)
    {
        if (IsInitialized)
        {
            return;
        }

        if (!await LoadProvincesAsync(ct, useCache: true).ConfigureAwait(false))
        {
            return;
        }

        IsInitialized = true;

        if (SelectedProvince is null && Provinces.Count == 1)
        {
            await SelectProvinceAsync(Provinces[0], ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Selects a supported, active province. A genuinely different province clears the lower levels (ADD-02);
    /// re-selecting the current province keeps the ward/hamlet and does not reload a settled list (ADD-09).
    /// </summary>
    public async Task SelectProvinceAsync(AddressProvinceDto? province, CancellationToken ct = default)
    {
        if (province is null || !province.IsActive || !province.IsListingSupported)
        {
            return;
        }

        var sameProvince = string.Equals(
            SelectedProvince?.ProvinceId, province.ProvinceId, StringComparison.Ordinal);
        SelectedProvince = province;

        if (sameProvince
            && WardState is AddressLoadState.Loading or AddressLoadState.Loaded or AddressLoadState.Empty)
        {
            return;
        }

        ClearFrom(AddressLevel.Ward);
        await LoadWardsAsync(province, ct, useCache: true).ConfigureAwait(false);
    }

    /// <summary>
    /// Selects an active ward of the current province. A genuinely different ward clears the hamlet (ADD-03, ADD-04);
    /// re-selecting the current ward keeps the hamlet and does not reload a settled list (ADD-09).
    /// </summary>
    public async Task SelectWardAsync(AddressWardDto? ward, CancellationToken ct = default)
    {
        if (ward is null)
        {
            ClearFrom(AddressLevel.Ward);
            return;
        }

        if (SelectedProvince is null
            || !ward.IsActive
            || !string.Equals(ward.ProvinceId, SelectedProvince.ProvinceId, StringComparison.Ordinal))
        {
            return;
        }

        var sameWard = string.Equals(
            SelectedWard?.WardId, ward.WardId, StringComparison.Ordinal);
        SelectedWard = ward;

        if (sameWard
            && HamletState is AddressLoadState.Loading or AddressLoadState.Loaded or AddressLoadState.Empty)
        {
            return;
        }

        ClearFrom(AddressLevel.Hamlet);
        await LoadHamletsAsync(ward, ct, useCache: true).ConfigureAwait(false);
    }

    /// <summary>Selects or clears the optional Hamlet/Street (ADD-05).</summary>
    public void SelectHamlet(AddressHamletDto? hamlet)
    {
        if (hamlet is null)
        {
            SelectedHamlet = null;
            return;
        }

        if (SelectedWard is null
            || !hamlet.IsActive
            || !string.Equals(hamlet.WardId, SelectedWard.WardId, StringComparison.Ordinal))
        {
            return;
        }

        SelectedHamlet = hamlet;
    }

    /// <summary>Reloads one failed level, keeping its valid parent selection (ADD-10).</summary>
    public async Task RetryAsync(AddressLevel level, CancellationToken ct = default)
    {
        switch (level)
        {
            case AddressLevel.Province:
                _provinceCache = null;
                await LoadProvincesAsync(ct, useCache: false).ConfigureAwait(false);
                break;
            case AddressLevel.Ward when SelectedProvince is not null:
                _wardCache.Remove(SelectedProvince.ProvinceId);
                await LoadWardsAsync(SelectedProvince, ct, useCache: false).ConfigureAwait(false);
                break;
            case AddressLevel.Hamlet when SelectedWard is not null:
                _hamletCache.Remove(SelectedWard.WardId);
                await LoadHamletsAsync(SelectedWard, ct, useCache: false).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>Restores stored catalog ids without guessing a missing level (ADD-11, ADD-12).</summary>
    public async Task RestoreAsync(AddressRestoreSelection selection, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(selection);

        if (!await LoadProvincesAsync(ct, useCache: true).ConfigureAwait(false))
        {
            return;
        }

        IsInitialized = true;

        if (string.IsNullOrEmpty(selection.ProvinceId))
        {
            // Legacy draft: select the single supported province but never guess a ward (ADD-12).
            if (SelectedProvince is null && Provinces.Count == 1)
            {
                SelectedProvince = Provinces[0];
            }

            ClearFrom(AddressLevel.Ward);

            if (SelectedProvince is not null)
            {
                await LoadWardsAsync(SelectedProvince, ct, useCache: true).ConfigureAwait(false);
            }

            return;
        }

        var province = FindProvince(selection.ProvinceId);
        if (province is null)
        {
            ClearFrom(AddressLevel.Province);
            return;
        }

        if (!string.Equals(SelectedProvince?.ProvinceId, province.ProvinceId, StringComparison.Ordinal))
        {
            SelectedProvince = province;
            ClearFrom(AddressLevel.Ward);
        }

        if (string.IsNullOrEmpty(selection.WardId))
        {
            ClearFrom(AddressLevel.Ward);
            await LoadWardsAsync(province, ct, useCache: true).ConfigureAwait(false);
            return;
        }

        if (!await LoadWardsAsync(province, ct, useCache: true).ConfigureAwait(false))
        {
            return;
        }

        var ward = FindWard(selection.WardId);
        if (ward is null)
        {
            ClearFrom(AddressLevel.Ward);
            return;
        }

        if (!string.Equals(SelectedWard?.WardId, ward.WardId, StringComparison.Ordinal))
        {
            SelectedWard = ward;
            ClearFrom(AddressLevel.Hamlet);
        }

        if (string.IsNullOrEmpty(selection.HamletId))
        {
            ClearFrom(AddressLevel.Hamlet);
            await LoadHamletsAsync(ward, ct, useCache: true).ConfigureAwait(false);
            return;
        }

        if (!await LoadHamletsAsync(ward, ct, useCache: true).ConfigureAwait(false))
        {
            return;
        }

        var hamlet = FindHamlet(selection.HamletId);
        if (hamlet is null)
        {
            ClearFrom(AddressLevel.Hamlet);
            return;
        }

        SelectedHamlet = hamlet;
    }

    /// <summary>Clears the selection and options at <paramref name="level"/> and below.</summary>
    public void ClearFrom(AddressLevel level)
    {
        switch (level)
        {
            case AddressLevel.Province:
                CancelRequest(ref _provinceCts, ref _provinceSequence);
                SelectedProvince = null;
                ProvinceState = AddressLoadState.Idle;
                ClearFrom(AddressLevel.Ward);
                break;
            case AddressLevel.Ward:
                CancelRequest(ref _wardCts, ref _wardSequence);
                SelectedWard = null;
                Wards.Clear();
                WardState = AddressLoadState.Idle;
                ClearFrom(AddressLevel.Hamlet);
                break;
            case AddressLevel.Hamlet:
                CancelRequest(ref _hamletCts, ref _hamletSequence);
                SelectedHamlet = null;
                Hamlets.Clear();
                HamletState = AddressLoadState.Idle;
                break;
        }
    }

    /// <summary>Drops the in-memory session cache so the next load revalidates with the server.</summary>
    public void ClearCache()
    {
        _provinceCache = null;
        _wardCache.Clear();
        _hamletCache.Clear();
    }

    /// <summary>Client-side, diacritic-insensitive filtering; never mutates the current selection.</summary>
    public IReadOnlyList<AddressPickerOption> GetOptions(AddressLevel level, string? searchText = null)
    {
        var query = NormalizeSearch(searchText);

        return level switch
        {
            AddressLevel.Province => Provinces
                .Where(p => Matches(p.Name, query))
                .Select(p => new AddressPickerOption(
                    AddressLevel.Province,
                    p.ProvinceId,
                    p.Name,
                    null,
                    string.Equals(SelectedProvince?.ProvinceId, p.ProvinceId, StringComparison.Ordinal)))
                .ToList(),
            AddressLevel.Ward => Wards
                .Where(w => Matches(w.Name, query))
                .Select(w => new AddressPickerOption(
                    AddressLevel.Ward,
                    w.WardId,
                    w.Name,
                    null,
                    string.Equals(SelectedWard?.WardId, w.WardId, StringComparison.Ordinal)))
                .ToList(),
            AddressLevel.Hamlet => Hamlets
                .Where(h => Matches(h.Name, query))
                .Select(h => new AddressPickerOption(
                    AddressLevel.Hamlet,
                    h.HamletId,
                    h.Name,
                    h.Kind == AddressSubdivisionKind.Street ? StreetBadgeKey : HamletBadgeKey,
                    string.Equals(SelectedHamlet?.HamletId, h.HamletId, StringComparison.Ordinal)))
                .ToList(),
            _ => throw new ArgumentOutOfRangeException(nameof(level), level, "Unknown address level.")
        };
    }

    private async Task<bool> LoadProvincesAsync(CancellationToken ct, bool useCache)
    {
        if (useCache && _provinceCache is { } cached)
        {
            ApplyProvinces(cached);
            ProvinceState = cached.Count == 0 ? AddressLoadState.Empty : AddressLoadState.Loaded;
            return true;
        }

        var sequence = Interlocked.Increment(ref _provinceSequence);
        var token = ResetRequest(ref _provinceCts, ct);
        ProvinceState = AddressLoadState.Loading;

        try
        {
            var result = await _gateway.ListProvincesAsync(true, token).ConfigureAwait(false);
            if (IsStale(sequence, ref _provinceSequence))
            {
                return false;
            }

            var filtered = (result ?? [])
                .Where(p => p.IsActive && p.IsListingSupported)
                .OrderBy(p => p.SortOrder)
                .ThenBy(p => p.ProvinceId, StringComparer.Ordinal)
                .ToList();

            _provinceCache = filtered;
            ApplyProvinces(filtered);
            ProvinceState = filtered.Count == 0 ? AddressLoadState.Empty : AddressLoadState.Loaded;
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception)
        {
            if (!IsStale(sequence, ref _provinceSequence))
            {
                ProvinceState = AddressLoadState.Error;
            }

            return false;
        }
    }

    private async Task<bool> LoadWardsAsync(AddressProvinceDto province, CancellationToken ct, bool useCache)
    {
        if (useCache && _wardCache.TryGetValue(province.ProvinceId, out var cached))
        {
            ApplyWards(cached);
            WardState = cached.Count == 0 ? AddressLoadState.Empty : AddressLoadState.Loaded;
            return true;
        }

        var sequence = Interlocked.Increment(ref _wardSequence);
        var token = ResetRequest(ref _wardCts, ct);
        WardState = AddressLoadState.Loading;

        try
        {
            var result = await _gateway.ListWardsAsync(province.ProvinceId, token).ConfigureAwait(false);
            if (IsStale(sequence, ref _wardSequence))
            {
                return false;
            }

            var filtered = (result ?? [])
                .Where(w => w.IsActive && string.Equals(w.ProvinceId, province.ProvinceId, StringComparison.Ordinal))
                .OrderBy(w => w.SortOrder)
                .ThenBy(w => w.WardId, StringComparer.Ordinal)
                .ToList();

            _wardCache[province.ProvinceId] = filtered;
            ApplyWards(filtered);
            WardState = filtered.Count == 0 ? AddressLoadState.Empty : AddressLoadState.Loaded;
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception)
        {
            if (!IsStale(sequence, ref _wardSequence))
            {
                WardState = AddressLoadState.Error;
            }

            return false;
        }
    }

    private async Task<bool> LoadHamletsAsync(AddressWardDto ward, CancellationToken ct, bool useCache)
    {
        if (useCache && _hamletCache.TryGetValue(ward.WardId, out var cached))
        {
            ApplyHamlets(cached);
            HamletState = cached.Count == 0 ? AddressLoadState.Empty : AddressLoadState.Loaded;
            return true;
        }

        var sequence = Interlocked.Increment(ref _hamletSequence);
        var token = ResetRequest(ref _hamletCts, ct);
        HamletState = AddressLoadState.Loading;

        try
        {
            var result = await _gateway.ListHamletsAsync(ward.WardId, null, token).ConfigureAwait(false);
            if (IsStale(sequence, ref _hamletSequence))
            {
                return false;
            }

            var filtered = (result ?? [])
                .Where(h => h.IsActive && string.Equals(h.WardId, ward.WardId, StringComparison.Ordinal))
                .OrderBy(h => h.SortOrder)
                .ThenBy(h => h.HamletId, StringComparer.Ordinal)
                .ToList();

            _hamletCache[ward.WardId] = filtered;
            ApplyHamlets(filtered);
            HamletState = filtered.Count == 0 ? AddressLoadState.Empty : AddressLoadState.Loaded;
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception)
        {
            if (!IsStale(sequence, ref _hamletSequence))
            {
                HamletState = AddressLoadState.Error;
            }

            return false;
        }
    }

    private AddressProvinceDto? FindProvince(string id) =>
        Provinces.FirstOrDefault(p => string.Equals(p.ProvinceId, id, StringComparison.Ordinal));

    private AddressWardDto? FindWard(string id) =>
        Wards.FirstOrDefault(w => string.Equals(w.WardId, id, StringComparison.Ordinal));

    private AddressHamletDto? FindHamlet(string id) =>
        Hamlets.FirstOrDefault(h => string.Equals(h.HamletId, id, StringComparison.Ordinal));

    private void ApplyProvinces(IReadOnlyList<AddressProvinceDto> items)
    {
        Provinces.Clear();
        foreach (var item in items)
        {
            Provinces.Add(item);
        }
    }

    private void ApplyWards(IReadOnlyList<AddressWardDto> items)
    {
        Wards.Clear();
        foreach (var item in items)
        {
            Wards.Add(item);
        }
    }

    private void ApplyHamlets(IReadOnlyList<AddressHamletDto> items)
    {
        Hamlets.Clear();
        foreach (var item in items)
        {
            Hamlets.Add(item);
        }
    }

    private bool IsStale(int sequence, ref int currentSequence) =>
        _disposed || sequence != Volatile.Read(ref currentSequence);

    private static CancellationToken ResetRequest(ref CancellationTokenSource? field, CancellationToken ct)
    {
        field?.Cancel();
        field?.Dispose();
        field = CancellationTokenSource.CreateLinkedTokenSource(ct);
        return field.Token;
    }

    private static void CancelRequest(ref CancellationTokenSource? field, ref int sequence)
    {
        Interlocked.Increment(ref sequence);
        field?.Cancel();
        field?.Dispose();
        field = null;
    }

    private static bool Matches(string name, string normalizedQuery) =>
        normalizedQuery.Length == 0
        || NormalizeSearch(name).Contains(normalizedQuery, StringComparison.Ordinal);

    private static string NormalizeSearch(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var decomposed = text.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);

        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(ch is 'đ' or 'Đ' ? 'd' : ch);
        }

        return builder.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelRequest(ref _provinceCts, ref _provinceSequence);
        CancelRequest(ref _wardCts, ref _wardSequence);
        CancelRequest(ref _hamletCts, ref _hamletSequence);
    }
}