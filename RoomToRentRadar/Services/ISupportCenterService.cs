using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Services;

public interface ISupportCenterService
{
    Task<IReadOnlyList<SupportFaqItemContract>> GetFaqAsync(CancellationToken cancellationToken = default);
}
