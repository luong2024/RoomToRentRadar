using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Refit;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Services;

public interface ISupportCenterApiService
{
    [Post("/api/v1/support/chat")]
    Task<SupportChatResponseContract> AskChatAsync(
        [Body] SupportChatRequestContract request,
        CancellationToken cancellationToken = default);

    [Post("/api/v1/support/feedback")]
    Task<SupportFeedbackResponseContract> SubmitFeedbackAsync(
        [Body] SupportFeedbackRequestContract request,
        CancellationToken cancellationToken = default);

    [Get("/api/v1/support/faq")]
    Task<IReadOnlyList<SupportFaqItemContract>> GetFaqAsync(
        CancellationToken cancellationToken = default);

    [Get("/api/v1/support/contacts")]
    Task<SupportContactInfoContract> GetContactsAsync(
        CancellationToken cancellationToken = default);
}
