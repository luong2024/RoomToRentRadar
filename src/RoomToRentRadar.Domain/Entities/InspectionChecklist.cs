using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// Tenant-owned inspection notes for one room (US18).
/// </summary>
public sealed class InspectionChecklist
{
    public const int MaxRoomIdLength = 128;
    public const int MaxNoteLength = 500;

    private static readonly char[] ForbiddenRoomIdCharacters = ['/', '\\', '?', '#'];

    private readonly List<InspectionChecklistItem> _items;

    private InspectionChecklist(
        string id,
        Guid tenantId,
        string roomId,
        IEnumerable<InspectionChecklistItem> items,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        string? etag)
    {
        Id = id;
        TenantId = tenantId;
        RoomId = roomId;
        _items = NormalizeStoredItems(items);
        CreatedAtUtc = createdAtUtc.ToUniversalTime();
        UpdatedAtUtc = updatedAtUtc.ToUniversalTime();
        ETag = etag;
    }

    public string Id { get; }

    public Guid TenantId { get; }

    public string RoomId { get; }

    public IReadOnlyList<InspectionChecklistItem> Items => _items;

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public string? ETag { get; private set; }

    public static string BuildId(Guid tenantId, string roomId)
    {
        EnsureTenantId(tenantId);
        var normalizedRoomId = NormalizeRoomId(roomId);
        return $"inspection:{tenantId:N}:{normalizedRoomId}";
    }

    public static InspectionChecklist CreateDefault(
        Guid tenantId,
        string roomId,
        DateTimeOffset utcNow)
    {
        var normalizedRoomId = NormalizeRoomId(roomId);
        var normalizedUtcNow = utcNow.ToUniversalTime();

        return new InspectionChecklist(
            id: BuildId(tenantId, normalizedRoomId),
            tenantId: tenantId,
            roomId: normalizedRoomId,
            items: InspectionChecklistCatalog.CreateDefaultItems(),
            createdAtUtc: normalizedUtcNow,
            updatedAtUtc: normalizedUtcNow,
            etag: null);
    }

    public static InspectionChecklist Rehydrate(
        string id,
        Guid tenantId,
        string roomId,
        IEnumerable<InspectionChecklistItem> items,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        string? etag = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        EnsureTenantId(tenantId);

        var normalizedRoomId = NormalizeRoomId(roomId);
        var expectedId = BuildId(tenantId, normalizedRoomId);
        if (!string.Equals(id.Trim(), expectedId, StringComparison.Ordinal))
        {
            throw new InspectionChecklistDomainException("Inspection checklist identifier does not match its tenant and room.");
        }

        return new InspectionChecklist(
            id: expectedId,
            tenantId: tenantId,
            roomId: normalizedRoomId,
            items: items ?? throw new ArgumentNullException(nameof(items)),
            createdAtUtc: createdAtUtc,
            updatedAtUtc: updatedAtUtc,
            etag: string.IsNullOrWhiteSpace(etag) ? null : etag.Trim());
    }

    public void Apply(
        IEnumerable<InspectionChecklistItem> updates,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(updates);

        var updateItems = NormalizeUpdates(updates);
        var existingByCode = _items.ToDictionary(item => item.Code, StringComparer.Ordinal);
        foreach (var item in updateItems)
        {
            existingByCode[item.Code] = item;
        }

        _items.Clear();
        _items.AddRange(InspectionChecklistCatalog.Codes.Select(code => existingByCode[code]));
        UpdatedAtUtc = utcNow.ToUniversalTime();
    }

    public void SetETag(string? etag)
    {
        ETag = string.IsNullOrWhiteSpace(etag) ? null : etag.Trim();
    }

    private static List<InspectionChecklistItem> NormalizeStoredItems(
        IEnumerable<InspectionChecklistItem> items)
    {
        var normalized = NormalizeProvidedItems(items);
        var byCode = normalized.ToDictionary(item => item.Code, StringComparer.Ordinal);

        return InspectionChecklistCatalog.Codes
            .Select(code => byCode.TryGetValue(code, out var item)
                ? item
                : InspectionChecklistCatalog.CreateDefaultItem(code))
            .ToList();
    }

    private static List<InspectionChecklistItem> NormalizeUpdates(
        IEnumerable<InspectionChecklistItem> updates) =>
        NormalizeProvidedItems(updates);

    private static List<InspectionChecklistItem> NormalizeProvidedItems(
        IEnumerable<InspectionChecklistItem> items)
    {
        var normalized = new List<InspectionChecklistItem>();
        var seenCodes = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in items)
        {
            ArgumentNullException.ThrowIfNull(item);
            var normalizedItem = InspectionChecklistItem.Create(item.Code, item.IsCompleted, item.Note);
            if (!seenCodes.Add(normalizedItem.Code))
            {
                throw new InspectionChecklistDomainException(
                    $"Inspection checklist contains duplicate item code '{normalizedItem.Code}'.");
            }

            normalized.Add(normalizedItem);
        }

        return normalized;
    }

    private static Guid EnsureTenantId(Guid tenantId)
    {
        if (tenantId == Guid.Empty)
        {
            throw new InspectionChecklistDomainException("Tenant identifier is required.");
        }

        return tenantId;
    }

    private static string NormalizeRoomId(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new InspectionChecklistDomainException("Room identifier is required.");
        }

        var normalized = roomId.Trim();
        if (normalized.Length > MaxRoomIdLength)
        {
            throw new InspectionChecklistDomainException(
                $"Room identifier must not exceed {MaxRoomIdLength} characters.");
        }

        if (normalized.IndexOfAny(ForbiddenRoomIdCharacters) >= 0)
        {
            throw new InspectionChecklistDomainException("Room identifier contains unsupported characters.");
        }

        return normalized;
    }
}

public sealed record InspectionChecklistItem(
    string Code,
    string Label,
    bool IsCompleted,
    string? Note)
{
    public static InspectionChecklistItem Create(
        string code,
        bool isCompleted,
        string? note)
    {
        var normalizedCode = InspectionChecklistCatalog.NormalizeCode(code);
        var normalizedNote = NormalizeNote(note);
        return new InspectionChecklistItem(
            normalizedCode,
            InspectionChecklistCatalog.GetLabel(normalizedCode),
            isCompleted,
            normalizedNote);
    }

    private static string? NormalizeNote(string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
        {
            return null;
        }

        var normalized = note.Trim();
        if (normalized.Length > InspectionChecklist.MaxNoteLength)
        {
            throw new InspectionChecklistDomainException(
                $"Inspection note must not exceed {InspectionChecklist.MaxNoteLength} characters.");
        }

        return normalized;
    }
}

public static class InspectionChecklistCatalog
{
    private static readonly IReadOnlyDictionary<string, string> Definitions =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["locks"] = "Locks",
            ["lighting"] = "Lighting",
            ["water_supply"] = "Water supply",
            ["ventilation"] = "Ventilation"
        };

    public static IReadOnlyList<string> Codes => Definitions.Keys.ToArray();

    public static IReadOnlyList<InspectionChecklistItem> CreateDefaultItems() =>
        Definitions.Keys.Select(CreateDefaultItem).ToList();

    public static InspectionChecklistItem CreateDefaultItem(string code)
    {
        var normalizedCode = NormalizeCode(code);
        return new InspectionChecklistItem(
            normalizedCode,
            Definitions[normalizedCode],
            IsCompleted: false,
            Note: null);
    }

    public static string GetLabel(string code)
    {
        var normalizedCode = NormalizeCode(code);
        return Definitions[normalizedCode];
    }

    public static string NormalizeCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new InspectionChecklistDomainException("Inspection item code is required.");
        }

        var normalizedCode = code.Trim().ToLowerInvariant();
        if (!Definitions.ContainsKey(normalizedCode))
        {
            throw new InspectionChecklistDomainException(
                $"Inspection item code '{code.Trim()}' is not supported.");
        }

        return normalizedCode;
    }
}
