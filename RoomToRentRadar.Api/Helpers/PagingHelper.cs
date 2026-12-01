using RoomToRentRadar.Ports.Contracts.Common;

namespace RoomToRentRadar.Api.Helpers;

/// <summary>
/// Shared API helper for normalizing, validating, and wrapping offset-paged responses (ADR-012 §4).
/// </summary>
public static class PagingHelper
{
    public static PageRequest Normalize(
        int? pageNumber = null,
        int? pageSize = null,
        int maxPageSize = PageRequest.MaxPageSize) =>
        PageRequest.Normalize(
            pageNumber ?? PageRequest.DefaultPageNumber,
            pageSize ?? PageRequest.DefaultPageSize,
            maxPageSize);

    public static PageRequest ValidateOrThrow(
        int? pageNumber = null,
        int? pageSize = null,
        int maxPageSize = PageRequest.MaxPageSize) =>
        PageRequest.Validate(
            pageNumber ?? PageRequest.DefaultPageNumber,
            pageSize ?? PageRequest.DefaultPageSize,
            maxPageSize);

    public static PagedResult<T> ToPagedResult<T>(
        IReadOnlyList<T> items,
        int totalCount,
        PageRequest page) =>
        PagedResultFactory.Create(items, totalCount, page);
}
