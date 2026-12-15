using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Inbound.UseCases.Reports;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Reports;

public sealed class GetReportDetailUseCase : IGetReportDetailUseCase
{
    public const int DefaultMaxChatMessages = 10;

    private readonly IListingReportRepository _reportRepository;
    private readonly IPhotoStoragePort _photoStorage;
    private readonly IClock _clock;

    public GetReportDetailUseCase(
        IListingReportRepository reportRepository,
        IPhotoStoragePort photoStorage,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(reportRepository);
        ArgumentNullException.ThrowIfNull(photoStorage);
        ArgumentNullException.ThrowIfNull(clock);

        _reportRepository = reportRepository;
        _photoStorage = photoStorage;
        _clock = clock;
    }

    public async Task<ReportDetailDto> ExecuteAsync(string reportId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reportId))
        {
            throw new DomainValidationException("Report id is required.", ProblemCodes.ValidationFailed);
        }

        var normalizedId = reportId.Trim();
        var row = await _reportRepository
            .GetFullDetailByIdAsync(normalizedId, DefaultMaxChatMessages, ct)
            .ConfigureAwait(false)
            ?? throw new EntityNotFoundException(
                ProblemCodes.NotFound,
                $"Report '{normalizedId}' was not found.");

        return ReportMapper.ToDetailDto(row, _photoStorage, _clock.UtcNow);
    }
}
