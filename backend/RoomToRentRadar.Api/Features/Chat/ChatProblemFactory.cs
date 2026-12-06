using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Ports.Models.Chat;
using RoomToRentRadar.Ports.Models.Common;

namespace RoomToRentRadar.Api.Features.Chat;

public static class ChatProblemFactory
{
    public static ProblemDetails FromApplicationError(ApplicationError error) =>
        error.Code switch
        {
            ChatErrorCodes.ListingNotFound => Create(
                StatusCodes.Status404NotFound,
                "Listing not found",
                error),
            ChatErrorCodes.ListingUnavailable => Create(
                StatusCodes.Status409Conflict,
                "Listing unavailable",
                error),
            ChatErrorCodes.ConversationNotFound => Create(
                StatusCodes.Status404NotFound,
                "Conversation not found",
                error),
            ChatErrorCodes.ConversationForbidden => Create(
                StatusCodes.Status403Forbidden,
                "Conversation forbidden",
                error),
            ChatErrorCodes.CannotChatOwnListing => Create(
                StatusCodes.Status422UnprocessableEntity,
                "Cannot chat on own listing",
                error),
            ChatErrorCodes.ConversationClosed => Create(
                StatusCodes.Status409Conflict,
                "Conversation closed",
                error),
            ChatErrorCodes.InvalidMessage or ChatErrorCodes.InvalidHandoffReason => Create(
                StatusCodes.Status400BadRequest,
                "Invalid chat request",
                error),
            ChatErrorCodes.RateLimited => RateLimitedProblem(),
            _ => Create(
                StatusCodes.Status400BadRequest,
                "Chat error",
                error)
        };

    public static ProblemDetails RateLimitedProblem()
    {
        var problem = new ProblemDetails
        {
            Type = "https://tools.ietf.org/html/rfc6585#section-4",
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too many chat requests",
            Detail = "Chat messages are rate limited per user. Retry after a short delay."
        };
        problem.Extensions["code"] = ChatErrorCodes.RateLimited;
        return problem;
    }

    private static ProblemDetails Create(int status, string title, ApplicationError error)
    {
        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = error.Message
        };
        problem.Extensions["code"] = error.Code;
        return problem;
    }
}
