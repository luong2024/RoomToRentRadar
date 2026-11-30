using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Application.UseCases.Rooms;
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
    private readonly ICurrentUserContextPort _currentUserContext;
    private readonly IPhotoStoragePort _photoStorage;

    public ListMyFavouritesUseCase(
        IFavouriteRepository favouriteRepository,
        ICampusRepository campusRepository,
        IUserRepository userRepository,
        ICurrentUserContextPort currentUserContext,
        IPhotoStoragePort photoStorage)
    {
        _favouriteRepository = favouriteRepository ?? throw new ArgumentNullException(nameof(favouriteRepository));
        _campusRepository = campusRepository ?? throw new ArgumentNullException(nameof(campusRepository));
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _currentUserContext = currentUserContext ?? throw new ArgumentNullException(nameof(currentUserContext));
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

        var safePageNumber = Math.Max(pageNumber, 1);
        var safePageSize = Math.Clamp(pageSize, 1, RoomSearchRequest.MaxPageSize);

        var campus = await RoomQueryHelper.ResolveCampusAsync(
            campusId,
            _campusRepository,
            _userRepository,
            _currentUserContext,
            ct).ConfigureAwait(false);

        var page = await _favouriteRepository
            .ListByUserAsync(userId.Trim(), safePageNumber, safePageSize, ct)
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
}
