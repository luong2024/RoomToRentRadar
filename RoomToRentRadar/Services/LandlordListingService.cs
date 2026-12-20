using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Services;

public sealed class LandlordListingService(ILandlordListingApiService api, IAuthSessionService session) : ILandlordListingService
{
    public static Task<MultipartFormDataContent> BuildMultipartContentAsync(
        CreateListingRequestContract request, CancellationToken cancellationToken = default)
        => CreateListingMultipartBuilder.BuildAsync(request, cancellationToken);

    public async Task<CreateListingSubmitResult> SubmitListingAsync(
        CreateListingRequestContract request, CancellationToken cancellationToken = default)
    {
        if (session.UserRole != "Landlord") throw new UnauthorizedAccessException("Cần đăng nhập bằng tài khoản chủ trọ.");
        using var content = await BuildMultipartContentAsync(request, cancellationToken);
        var response = await api.CreateListingAsync(content, cancellationToken: cancellationToken);
        return new CreateListingSubmitResult(response, IsFromLiveApi: true);
    }
}
