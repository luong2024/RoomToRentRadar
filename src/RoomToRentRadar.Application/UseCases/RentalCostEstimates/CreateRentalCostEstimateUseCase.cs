using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.RentalCostEstimates;

public sealed class CreateRentalCostEstimateUseCase : ICreateRentalCostEstimateUseCase
{
    private readonly IRentalCostEstimateRepository _repository;
    private readonly TimeProvider _timeProvider;

    public CreateRentalCostEstimateUseCase(
        IRentalCostEstimateRepository repository,
        TimeProvider? timeProvider = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<RentalCostEstimateDto> ExecuteAsync(
        Guid tenantId,
        CreateRentalCostEstimateCommand command,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty)
        {
            throw new RequestValidationException("tenantId", "Tenant identifier cannot be empty.");
        }

        if (command is null)
        {
            throw new RequestValidationException("request", "Request body is required.");
        }

        var estimate = RentalCostEstimate.Create(
            tenantId: tenantId,
            monthlyRent: command.MonthlyRent,
            electricityCost: command.ElectricityCost,
            waterCost: command.WaterCost,
            internetCost: command.InternetCost,
            serviceFee: command.ServiceFee,
            otherMonthlyFee: command.OtherMonthlyFee,
            securityDeposit: command.SecurityDeposit,
            movingFee: command.MovingFee,
            otherUpfrontFee: command.OtherUpfrontFee,
            title: command.Title,
            roomId: command.RoomId,
            nowUtc: _timeProvider.GetUtcNow());

        var existingCount = await _repository.CountByTenantIdAsync(tenantId, cancellationToken);
        if (existingCount >= RentalCostEstimate.MaxEstimatesPerTenant)
        {
            throw new RentalCostEstimateQuotaExceededException(RentalCostEstimate.MaxEstimatesPerTenant);
        }

        var created = await _repository.CreateAsync(estimate, cancellationToken);
        return RentalCostEstimateMapper.ToDto(created);
    }
}
