using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Refit;
using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Services;

public interface ILandlordListingApiService
{
    [Post("/api/v1/landlord/listings")]
    Task<CreateListingResponseContract> CreateListingAsync(
        [Body] MultipartFormDataContent content,
        [Header("X-User-Id")] string landlordId = "landlord-ictu-01",
        CancellationToken cancellationToken = default);
}
