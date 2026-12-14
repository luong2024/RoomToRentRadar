using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Services;

public interface ISupportCenterService
{
    Task<SupportChatResponseContract> AskChatAsync(
        string message,
        IReadOnlyList<SupportChatTurnContract>? history = null,
        CancellationToken cancellationToken = default);

    Task<SupportFeedbackResponseContract> SubmitFeedbackAsync(
        string email,
        string content,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SupportFaqItemContract>> GetFaqAsync(
        CancellationToken cancellationToken = default);

    Task<SupportContactInfoContract> GetContactsAsync(
        CancellationToken cancellationToken = default);
}
