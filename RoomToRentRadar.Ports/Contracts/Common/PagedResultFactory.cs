namespace RoomToRentRadar.Ports.Contracts.Common;

/// <summary>
/// Factory helpers for constructing consistent <see cref="PagedResult{T}"/> instances from a <see cref="PageRequest"/>.
/// </summary>
public static class PagedResultFactory
{
    public static PagedResult<T> Create<T>(
        IReadOnlyList<T> items,
        int totalCount,
        PageRequest page)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentOutOfRangeException.ThrowIfNegative(totalCount);

        return new PagedResult<T>(
            Items: items,
            TotalCount: totalCount,
            PageNumber: page.PageNumber,
            PageSize: page.PageSize);
    }

    public static PagedResult<T> Empty<T>(PageRequest page)
    {
        ArgumentNullException.ThrowIfNull(page);

        return new PagedResult<T>(
            Items: Array.Empty<T>(),
            TotalCount: 0,
            PageNumber: page.PageNumber,
            PageSize: page.PageSize);
    }
}
