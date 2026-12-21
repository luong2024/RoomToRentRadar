using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

using RoomToRentRadar.Application.UseCases.HouseRules;
using RoomToRentRadar.Application.UseCases.RoomListings;

namespace RoomToRentRadar.Application.UseCases;

public class GetRoomDetailsUseCase : IGetRoomDetailsUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IHouseRulesRepository _houseRulesRepository;
    private readonly RoomDetailsMapper _mapper;
    private readonly RoomDetailsQueryValidator _queryValidator;
    private readonly IListingGallerySyncService? _gallerySyncService;

    public GetRoomDetailsUseCase(
        IRoomRepository roomRepository,
        IHouseRulesRepository houseRulesRepository)
        : this(roomRepository, houseRulesRepository, new RoomDetailsMapper(), new RoomDetailsQueryValidator(), null)
    {
    }

    public GetRoomDetailsUseCase(
        IRoomRepository roomRepository,
        IHouseRulesRepository houseRulesRepository,
        RoomDetailsMapper mapper,
        RoomDetailsQueryValidator queryValidator,
        IListingGallerySyncService? gallerySyncService = null)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _houseRulesRepository = houseRulesRepository ?? throw new ArgumentNullException(nameof(houseRulesRepository));
        _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
        _queryValidator = queryValidator ?? throw new ArgumentNullException(nameof(queryValidator));
        _gallerySyncService = gallerySyncService;
    }

    public async Task<RoomDetailsDto> ExecuteAsync(string roomId, bool isUserAuthenticated, CancellationToken cancellationToken = default)
    {
        _queryValidator.Validate(roomId);

        var room = await _roomRepository.GetByIdAsync(roomId, cancellationToken);
        if (room is null ||
            room.ModerationStatus is ModerationStatus.Unpublished or ModerationStatus.Rejected or ModerationStatus.Removed ||
            room.RequiresAdminApproval)
        {
            throw new NotFoundException($"Room '{roomId}' was not found.");
        }

        IReadOnlyList<RoomPhoto>? galleryPhotos = null;
        var isPubliclyVisible = room.IsDisplayable;
        if (isPubliclyVisible && _gallerySyncService is not null)
        {
            galleryPhotos = await _gallerySyncService.ResolveEffectiveGalleryAsync(room, cancellationToken);
        }

        var dto = _mapper.ToDetails(room, isUserAuthenticated, galleryPhotos);

        var structuredRules = await _houseRulesRepository.GetByRoomIdAsync(room.Id, cancellationToken);
        if (structuredRules is not null)
        {
            dto.StructuredHouseRules = structuredRules.ToDto(room.LandlordId, maskUserIdentifiers: !isPubliclyVisible);
            dto.HouseRules = structuredRules.CurrentPolicy.ToSummaryLines().ToList();
        }
        else
        {
            dto.StructuredHouseRules = HouseRulesMappingExtensions.CreateLegacyFallbackDto(room, maskUserIdentifiers: !isPubliclyVisible);
        }

        if (!dto.IsAvailable)
        {
            var similar = await _roomRepository.GetSimilarRoomsAsync(room.Id, room.Price, room.Area, cancellationToken);
            dto.SimilarRooms = similar
                .Where(r => r.IsDisplayable && r.Id != room.Id)
                .Select(_mapper.ToSimilarRoom)
                .ToList();
        }

        return dto;
    }
}
