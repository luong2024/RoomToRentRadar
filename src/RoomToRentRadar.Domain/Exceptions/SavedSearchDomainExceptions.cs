namespace RoomToRentRadar.Domain.Exceptions;

public abstract class SavedSearchDomainException : DomainException
{
    protected SavedSearchDomainException(string message)
        : base(message)
    {
    }
}

public sealed class InvalidSavedSearchException : SavedSearchDomainException
{
    public InvalidSavedSearchException(string message)
        : base(message)
    {
    }
}

public sealed class SavedSearchNotFoundException : SavedSearchDomainException
{
    public SavedSearchNotFoundException(Guid savedSearchId)
        : base($"Saved search '{savedSearchId:D}' was not found.")
    {
    }
}

public sealed class SavedSearchAccessDeniedException : SavedSearchDomainException
{
    public SavedSearchAccessDeniedException(Guid savedSearchId)
        : base($"You do not have permission to access saved search '{savedSearchId:D}'.")
    {
    }
}

public sealed class SavedSearchQuotaExceededException : SavedSearchDomainException
{
    public SavedSearchQuotaExceededException(int maxAllowed)
        : base($"You cannot have more than {maxAllowed} saved searches.")
    {
    }
}

public sealed class AlertDailyLimitExceededException : SavedSearchDomainException
{
    public AlertDailyLimitExceededException(int dailyLimit)
        : base($"Daily alert limit of {dailyLimit} has already been reached for this saved search.")
    {
    }
}
