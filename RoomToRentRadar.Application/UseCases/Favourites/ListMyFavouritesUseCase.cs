using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;
using RoomToRentRadar.Ports.Inbound.UseCases.Favourites;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Favourites;

/// <summary>
/// Lists the authenticated user's saved rooms with current price and availability
/// (US06 AC2–AC3, UC-11, BR-FAV-04, <c>operationId: listMyFavourites</c>).
/// </summary>
public sealed class ListMyFavouritesUseCase : IListMyFavouritesUseCase
{
    private readonly IFavouriteRepository _favouriteRepository;
    private readonly ICampusRepository _campusRepository;
    private readonly IUserRepository _userRepository;
    private readonly IPhotoStoragePort _photoStorage;

    public ListMyFavouritesUseCase(
        IFavouriteRepository favouriteRepository,
        ICampusRepository campusRepository,
        IUserRepository userRepository,
        IPhotoStoragePort photoStorage)
    {
        _favouriteRepository = favouriteRepository ?? throw new ArgumentNullException(nameof(favouriteRepository));
        _campusRepository = campusRepository ?? throw new ArgumentNullException(nameof(campusRepository));
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _photoStorage = photoStorage ?? throw new ArgumentNullException(nameof(photoStorage));
    }

    public async Task<PagedResult<FavouriteDto>> ExecuteAsync(
        string userId,
        string? campusId = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        var normalizedUserId = userId.Trim();
        var safePageNumber = Math.Max(pageNumber, 1);
        var safePageSize = Math.Clamp(pageSize, 1, RoomSearchRequest.MaxPageSize);

        var campus = await ResolveCampusForUserAsync(normalizedUserId, campusId, ct).ConfigureAwait(false);

        var page = await _favouriteRepository
            .ListByUserAsync(normalizedUserId, safePageNumber, safePageSize, ct)
            .ConfigureAwait(false);

        var items = page.Items
            .Select(row => FavouriteMapper.ToDto(row, campus, _photoStorage))
            .ToList();

        return new PagedResult<FavouriteDto>(
            Items: items,
            TotalCount: page.TotalCount,
            PageNumber: page.PageNumber,
            PageSize: page.PageSize);
    }

    // BR-CMP-02: resolve profile campus using the explicit userId argument rather than ambient HTTP context.
    private async Task<Campus> ResolveCampusForUserAsync(
        string userId,
        string? campusId,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(campusId))
        {
            return await _campusRepository.GetByIdAsync(campusId.Trim(), ct).ConfigureAwait(false)
                ?? throw new DomainValidationException(
                    $"Campus with ID '{campusId}' was not found.",
                    ProblemCodes.CampusNotFound);
        }

        var user = await _userRepository.GetByIdAsync(userId, ct).ConfigureAwait(false);
        if (user is not null && !string.IsNullOrWhiteSpace(user.SelectedCampusId))
        {
            var profileCampus = await _campusRepository.GetByIdAsync(user.SelectedCampusId, ct).ConfigureAwait(false);
            if (profileCampus is not null)
            {
                return profileCampus;
            }
        }

        return await _campusRepository.GetDefaultCampusAsync(ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Default campus (ICTU) is not configured.");
    }
}
