namespace RoomToRentRadar.Models.Profile;

public sealed class ProfileApiDto
{
    public Guid UserId { get; set; }
    public string Role { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string? AvatarUrl { get; set; }
    public string? Bio { get; set; }
    public TenantProfileDto? Tenant { get; set; }
    public LandlordProfileDto? Landlord { get; set; }
    public AdminProfileDto? Admin { get; set; }
}

public sealed class TenantProfileDto
{
    public string? StudentId { get; set; }
    public string? University { get; set; }
    public string? Faculty { get; set; }
    public decimal? MaxBudget { get; set; }
    public DateOnly? DateOfBirth { get; set; }
}

public sealed class LandlordProfileDto
{
    public string? BusinessName { get; set; }
    public string? Address { get; set; }
    public string? VerificationStatus { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string? IdentityFrontPhotoUrl { get; set; }
    public string? IdentityBackPhotoUrl { get; set; }

    // These fields are populated only while the landlord is submitting a new KYC request.
    // The API deliberately does not return the unmasked values on later profile reads.
    public string? CitizenIdNumber { get; set; }
    public DateOnly? CitizenIdIssueDate { get; set; }
    public KycDocumentInput? IdentityFrontDocument { get; set; }
    public KycDocumentInput? IdentityBackDocument { get; set; }
}

public sealed record KycDocumentInput(byte[] Content, string ContentType);

public sealed record CreateKycUploadUrlRequest(string DocumentSide, string ContentType);

public sealed record KycUploadUrlResponse(string BlobName, string UploadUrl, DateTimeOffset ExpiresAt);

public sealed class AdminProfileDto
{
    public string? StaffCode { get; set; }
    public string? Department { get; set; }
    public string? Title { get; set; }
}

public sealed record UpdateTenantProfileRequest(string FullName, string? PhoneNumber, string? AvatarUrl, string? Bio,
    string? StudentId, string? University, string? Faculty, DateOnly? DateOfBirth, string? Gender,
    string? EmergencyContactName, string? EmergencyContactPhone, decimal? MaxBudget);

public sealed record UpdateLandlordProfileRequest(string FullName, string? PhoneNumber, string? AvatarUrl, string? Bio,
    string? BusinessName, string? Address, string? CitizenIdNumber, DateOnly? CitizenIdIssueDate,
    string? IdentityFrontBlobName, string? IdentityBackBlobName, string? BankName, string? BankAccountNumber, string? BankAccountHolder, DateOnly? DateOfBirth = null);

public sealed record UpdateAdminProfileRequest(string FullName, string? PhoneNumber, string StaffCode, string Department,
    string Title, string? AvatarUrl, string? Bio);
