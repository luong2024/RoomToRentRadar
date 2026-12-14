using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Inbound.UseCases.Landlord;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Landlord;

/// <summary>
/// <c>operationId: resubmitListing</c> (UC-33, BR-LST-04): retired with UC-41 (ADR-011 Addendum
/// 2026-12-08), so every call returns <c>409 INVALID_STATE_TRANSITION</c> without mutating state.
/// </summary>
public sealed class ResubmitListingUseCase : IResubmitListingUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IRoomPhotoRepository _photoRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPhotoStoragePort _storage;

    public ResubmitListingUseCase(
        IRoomRepository roomRepository,
        IRoomPhotoRepository photoRepository,
        IUnitOfWork unitOfWork,
        IPhotoStoragePort storage)
    {
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(photoRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(storage);

        _roomRepository = roomRepository;
        _photoRepository = photoRepository;
        _unitOfWork = unitOfWork;
        _storage = storage;
    }

    public Task<MyListingDetailDto> ExecuteAsync(
        TransitionMyListingCommand command,
        CancellationToken ct = default) =>
        LandlordListingTransition.ExecuteAsync(
            command,
            (Room room) => room.Resubmit(),
            _roomRepository,
            _photoRepository,
            _unitOfWork,
            _storage,
            ct);
}
