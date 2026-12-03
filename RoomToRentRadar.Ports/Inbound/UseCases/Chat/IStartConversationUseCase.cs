using RoomToRentRadar.Ports.Contracts.Responses.Chat;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Chat;

/// <summary>Result of starting or resuming a conversation (<c>201 Created</c> vs <c>200 OK</c>).</summary>
public sealed record StartConversationResult(ConversationDto Conversation, bool Created);

/// <summary>Starts or resumes a student-landlord conversation for an available listing (US14 AC1, BR-CHT-01, <c>operationId: startConversation</c>).</summary>
public interface IStartConversationUseCase
{
    Task<StartConversationResult> ExecuteAsync(string studentId, string roomId, CancellationToken ct = default);
}
