namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>
/// ADR-014: a least recently used cache for values that hold native memory, such as the drawn shape of a
/// price pin. The value beyond the capacity that was used longest ago is disposed.
/// </summary>
public sealed class BoundedResourceCache<TKey, TValue>
    where TKey : notnull
    where TValue : IDisposable
{
    private readonly int _capacity;
    private readonly object _gate = new();
    private readonly Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value)>> _entries = [];
    // The most recently used first.
    private readonly LinkedList<(TKey Key, TValue Value)> _order = new();

    public BoundedResourceCache(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _capacity = capacity;
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// Passes the value for the key to <paramref name="use"/>, creating it first when needed. The value is
    /// used under the lock, so another thread cannot evict and dispose it in the middle.
    /// </summary>
    public void Use(TKey key, Func<TKey, TValue> create, Action<TValue> use)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
            }
            else
            {
                node = _order.AddFirst((key, create(key)));
                _entries.Add(key, node);
                if (_entries.Count > _capacity)
                {
                    var oldest = _order.Last!.Value;
                    _order.RemoveLast();
                    _entries.Remove(oldest.Key);
                    oldest.Value.Dispose();
                }
            }

            use(node.Value.Value);
        }
    }
}
