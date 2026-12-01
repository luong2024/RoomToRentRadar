using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Ports.Contracts.Common;

/// <summary>
/// Normalized offset-paging parameters aligned with <c>docs/api/openapi.yaml</c> and ADR-012 §4.
/// </summary>
public sealed record PageRequest
{
    public const int DefaultPageNumber = 1;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;

    public int PageNumber { get; }
    public int PageSize { get; }

    public long Skip => ((long)PageNumber - 1) * PageSize;
    public int Take => PageSize;

    private PageRequest(int pageNumber, int pageSize)
    {
        PageNumber = pageNumber;
        PageSize = pageSize;
    }

    /// <summary>
    /// Clamps <paramref name="pageNumber"/> to at least 1 and <paramref name="pageSize"/> to [1, <paramref name="maxPageSize"/>].
    /// </summary>
    public static PageRequest Normalize(
        int pageNumber = DefaultPageNumber,
        int pageSize = DefaultPageSize,
        int maxPageSize = MaxPageSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPageSize, 1);

        var safePage = Math.Max(pageNumber, DefaultPageNumber);
        var safeSize = Math.Clamp(pageSize, 1, maxPageSize);
        return new PageRequest(safePage, safeSize);
    }

    /// <summary>
    /// Strictly validates <paramref name="pageNumber"/> and <paramref name="pageSize"/>, throwing
    /// <see cref="DomainValidationException"/> with <see cref="ProblemCodes.ValidationFailed"/> when out of range.
    /// </summary>
    public static PageRequest Validate(
        int pageNumber = DefaultPageNumber,
        int pageSize = DefaultPageSize,
        int maxPageSize = MaxPageSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPageSize, 1);

        if (pageNumber < DefaultPageNumber)
        {
            throw new DomainValidationException(
                $"pageNumber must be at least {DefaultPageNumber}.",
                ProblemCodes.ValidationFailed);
        }

        if (pageSize < 1 || pageSize > maxPageSize)
        {
            throw new DomainValidationException(
                $"pageSize must be between 1 and {maxPageSize}.",
                ProblemCodes.ValidationFailed);
        }

        return new PageRequest(pageNumber, pageSize);
    }
}
