using System.Net.Http.Headers;
using RoomToRentRadar.Models.Profile;
using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Core.Interfaces;

namespace RoomToRentRadar.Services.Profile;

public sealed class ProfileService(IApiClient apiClient, HttpClient? uploadHttpClient = null, IAuthenticationSessionService? sessionService = null) : IProfileService
{
    private static readonly HttpClient DefaultUploadHttpClient = new() { Timeout = ApiClient.DefaultMultipartTimeout };
    private readonly HttpClient _uploadHttpClient = uploadHttpClient ?? DefaultUploadHttpClient;

    public Task<ProfileApiDto?> GetMyProfileAsync(CancellationToken cancellationToken = default) =>
        apiClient.GetAsync<ProfileApiDto>("api/v1/profiles/me", cancellationToken);

    public async Task<ProfileApiDto?> UpdateAsync(ProfileApiDto profile, string? newAvatarData, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        using var sessionScope = sessionService is null ? null : new RequestSessionScope(sessionService, profile.UserId, cancellationToken);
        cancellationToken = sessionScope?.Token ?? cancellationToken;
        var avatarUrl = newAvatarData ?? profile.AvatarUrl;
        if (string.Equals(profile.Role, "LANDLORD", StringComparison.OrdinalIgnoreCase))
        {
            return await UpdateLandlordAsync(profile, avatarUrl, sessionScope, cancellationToken);
        }

        return await (profile.Role.ToUpperInvariant() switch
        {
            "STUDENT" => apiClient.PutAsync<UpdateTenantProfileRequest, ProfileApiDto>("api/v1/profiles/me/tenant",
                new(profile.FullName, profile.PhoneNumber, avatarUrl, profile.Bio, profile.Tenant?.StudentId,
                    profile.Tenant?.University, profile.Tenant?.Faculty, profile.Tenant?.DateOfBirth, null, null, null, profile.Tenant?.MaxBudget), cancellationToken),
            "ADMIN" => apiClient.PutAsync<UpdateAdminProfileRequest, ProfileApiDto>("api/v1/profiles/me/admin",
                new(profile.FullName, profile.PhoneNumber, profile.Admin?.StaffCode ?? string.Empty,
                    profile.Admin?.Department ?? string.Empty, profile.Admin?.Title ?? string.Empty, avatarUrl, profile.Bio), cancellationToken),
            _ => throw new InvalidOperationException("The current account role is not supported.")
        });
    }

    private async Task<ProfileApiDto?> UpdateLandlordAsync(ProfileApiDto profile, string? avatarUrl, RequestSessionScope? sessionScope, CancellationToken cancellationToken)
    {
        var landlord = profile.Landlord;
        var hasKycInput = landlord?.IdentityFrontDocument is not null || landlord?.IdentityBackDocument is not null ||
            !string.IsNullOrWhiteSpace(landlord?.CitizenIdNumber) || landlord?.CitizenIdIssueDate is not null;

        string? frontBlobName = null;
        string? backBlobName = null;
        if (hasKycInput)
        {
            if (landlord?.IdentityFrontDocument is null || landlord.IdentityBackDocument is null ||
                string.IsNullOrWhiteSpace(landlord.CitizenIdNumber) || !landlord.CitizenIdIssueDate.HasValue)
            {
                throw new InvalidOperationException("Enter the citizen ID number and issue date, then select both sides of the ID card.");
            }

            var frontUpload = await CreateKycUploadUrlAsync("front", landlord.IdentityFrontDocument.ContentType, cancellationToken);
            sessionScope?.ThrowIfChanged();
            var backUpload = await CreateKycUploadUrlAsync("back", landlord.IdentityBackDocument.ContentType, cancellationToken);
            sessionScope?.ThrowIfChanged();
            await Task.WhenAll(
                UploadKycDocumentAsync(frontUpload, landlord.IdentityFrontDocument, cancellationToken),
                UploadKycDocumentAsync(backUpload, landlord.IdentityBackDocument, cancellationToken));
            sessionScope?.ThrowIfChanged();
            frontBlobName = frontUpload.BlobName;
            backBlobName = backUpload.BlobName;
        }

        sessionScope?.ThrowIfChanged();
        return await apiClient.PutAsync<UpdateLandlordProfileRequest, ProfileApiDto>("api/v1/profiles/me/landlord",
            new(profile.FullName, profile.PhoneNumber, avatarUrl, profile.Bio, landlord?.BusinessName,
                landlord?.Address, hasKycInput ? landlord!.CitizenIdNumber!.Trim() : null,
                hasKycInput ? landlord!.CitizenIdIssueDate : null, frontBlobName, backBlobName, null, null, null, landlord?.DateOfBirth), cancellationToken);
    }

    private async Task<KycUploadUrlResponse> CreateKycUploadUrlAsync(string side, string contentType, CancellationToken cancellationToken)
    {
        var upload = await apiClient.PostAsync<CreateKycUploadUrlRequest, KycUploadUrlResponse>(
            "api/v1/profiles/me/landlord/kyc-upload-url", new(side, contentType), cancellationToken);
        return upload ?? throw new InvalidOperationException("The KYC upload URL request returned no data.");
    }

    private async Task UploadKycDocumentAsync(KycUploadUrlResponse upload, KycDocumentInput document, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, upload.UploadUrl)
        {
            Content = new ByteArrayContent(document.Content)
        };
        request.Headers.Add("x-ms-blob-type", "BlockBlob");
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(document.ContentType);

        using var response = await _uploadHttpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}
