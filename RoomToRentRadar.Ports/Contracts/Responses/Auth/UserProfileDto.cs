using RoomToRentRadar.Domain.Aggregates;

namespace RoomToRentRadar.Ports.Contracts.Responses.Auth;

public record UserProfileDto(
    string Id,
    string Email,
    string FullName,
    string Role,
    string AuthProvider,
    string? PhoneNumber,
    string? StudentCode,
    bool IsVerified,
    DateTime CreatedAtUtc,
    // BR-CMP-02 / BR-I18N-02: defaults keep legacy callers and cached profile JSON working.
    string SelectedCampusId = User.DefaultSelectedCampusId,
    string PreferredLanguage = User.DefaultPreferredLanguage,
    // BR-AUTH-08: nullable for legacy/seeded accounts.
    DateTime? TermsAcceptedAtUtc = null,
    string? TermsVersion = null,
    // BR-AUTH-09: true for verified/Google/legacy/seeded accounts; separate from landlord IsVerified.
    bool IsEmailVerified = true
);

