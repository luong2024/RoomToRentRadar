using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

using RoomToRentRadar.Application.UseCases.HouseRules;

namespace RoomToRentRadar.Application.UseCases;

public class GetRoomDetailsUseCase : IGetRoomDetailsUseCase
{
    private readonly IRoomRepository _roomRepository;
    private readonly IHouseRulesRepository _houseRulesRepository;
    private readonly RoomDetailsMapper _mapper;
    private readonly RoomDetailsQueryValidator _queryValidator;

    public GetRoomDetailsUseCase(
        IRoomRepository roomRepository,
        IHouseRulesRepository houseRulesRepository)
        : this(roomRepository, houseRulesRepository, new RoomDetailsMapper(), new RoomDetailsQueryValidator())
    {
    }

    public GetRoomDetailsUseCase(
        IRoomRepository roomRepository,
        IHouseRulesRepository houseRulesRepository,
        RoomDetailsMapper mapper,
        RoomDetailsQueryValidator queryValidator)
    {
        _roomRepository = roomRepository ?? throw new ArgumentNullException(nameof(roomRepository));
        _houseRulesRepository = houseRulesRepository ?? throw new ArgumentNullException(nameof(houseRulesRepository));
        _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
        _queryValidator = queryValidator ?? throw new ArgumentNullException(nameof(queryValidator));
    }

    public async Task<RoomDetailsDto> ExecuteAsync(string roomId, bool isUserVerified, CancellationToken cancellationToken = default)
    {
        _queryValidator.Validate(roomId);

        var room = await _roomRepository.GetByIdAsync(roomId, cancellationToken);
        if (room is null)
        {
            throw new NotFoundException($"Không tìm thấy phòng với ID '{roomId}'.");
        }

        var dto = _mapper.ToDetails(room, isUserVerified);

        var structuredRules = await _houseRulesRepository.GetByRoomIdAsync(room.Id, cancellationToken);
        if (structuredRules is not null)
        {
            dto.StructuredHouseRules = structuredRules.ToDto(room.LandlordId);
            dto.HouseRules = structuredRules.CurrentPolicy.ToSummaryLines().ToList();
        }
        else
        {
            dto.StructuredHouseRules = HouseRulesMappingExtensions.CreateLegacyFallbackDto(room);
        }

        if (!dto.IsAvailable)
        {
            var similar = await _roomRepository.GetSimilarRoomsAsync(room.Id, room.Price, room.Area, cancellationToken);
            dto.SimilarRooms = similar
                .Where(r => r.Status == RoomStatus.Available && r.Id != room.Id)
                .Select(_mapper.ToSimilarRoom)
                .ToList();
        }

        return dto;
    }
}
