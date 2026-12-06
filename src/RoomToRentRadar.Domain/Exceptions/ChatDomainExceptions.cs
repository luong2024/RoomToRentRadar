namespace RoomToRentRadar.Domain.Exceptions;

public sealed class InvalidConversationException : DomainException
{
    public InvalidConversationException(string message) : base(message) { }
}

public sealed class ConversationAccessDeniedException : DomainException
{
    public ConversationAccessDeniedException(string message) : base(message) { }
}

public sealed class InvalidMessageException : DomainException
{
    public InvalidMessageException(string message) : base(message) { }
}
