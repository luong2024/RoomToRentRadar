using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace RoomToRentRadar.Api.Services.Concurrency;

/// <summary>
/// Cung cấp khóa bất đồng bộ theo khóa định danh (ví dụ userId hoặc listingId) gắn với vòng đời repository.
/// </summary>
internal static class KeyedAsyncLock<TOwner> where TOwner : class
{
    private static readonly ConditionalWeakTable<TOwner, ConcurrentDictionary<string, SemaphoreSlim>> Locks = new();

    public static SemaphoreSlim GetLock(TOwner owner, string key)
    {
        var table = Locks.GetValue(
            owner,
            static _ => new ConcurrentDictionary<string, SemaphoreSlim>(StringComparer.OrdinalIgnoreCase));
        return table.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));
    }
}
