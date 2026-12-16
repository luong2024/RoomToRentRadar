using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Refit;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Services;

public interface ISupportCenterApiService
{
    [Get("/api/v1/support/faq")]
    Task<IReadOnlyList<SupportFaqItemContract>> GetFaqAsync(CancellationToken cancellationToken = default);
}
