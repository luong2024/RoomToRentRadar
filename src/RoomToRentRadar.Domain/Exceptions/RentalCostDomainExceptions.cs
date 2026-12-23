namespace RoomToRentRadar.Domain.Exceptions;

public abstract class RentalCostDomainException : DomainException
{
    protected RentalCostDomainException(string message)
        : base(message)
    {
    }
}

public sealed class RentalCostValidationException : RentalCostDomainException
{
    public IReadOnlyDictionary<string, string[]> Errors { get; }

    public RentalCostValidationException(string fieldName, string errorMessage)
        : this(new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [fieldName] = [errorMessage]
        })
    {
    }

    public RentalCostValidationException(IReadOnlyDictionary<string, string[]> errors)
        : base("One or more rental cost validation errors occurred.")
    {
        Errors = errors ?? throw new ArgumentNullException(nameof(errors));
    }
}

public sealed class RentalCostEstimateNotFoundException : RentalCostDomainException
{
    public RentalCostEstimateNotFoundException(string estimateId)
        : base($"Rental cost estimate '{estimateId}' was not found.")
    {
    }

    public RentalCostEstimateNotFoundException(Guid estimateId)
        : this(estimateId.ToString("D"))
    {
    }
}

public sealed class RentalCostEstimateAccessDeniedException : RentalCostDomainException
{
    public RentalCostEstimateAccessDeniedException(Guid estimateId)
        : base($"You do not have permission to access rental cost estimate '{estimateId:D}'.")
    {
    }
}

public sealed class RentalCostEstimateQuotaExceededException : RentalCostDomainException
{
    public RentalCostEstimateQuotaExceededException(int maxAllowed)
        : base($"You cannot have more than {maxAllowed} saved rental cost estimates.")
    {
    }
}
