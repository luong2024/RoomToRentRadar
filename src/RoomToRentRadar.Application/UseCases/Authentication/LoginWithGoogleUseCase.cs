using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Authentication;

public sealed class LoginWithGoogleUseCase : ILoginWithGoogleUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly ITermsAcceptanceRepository _termsAcceptanceRepository;
    private readonly ITermsProvider _termsProvider;
    private readonly IGoogleIdentityVerifier _googleIdentityVerifier;
    private readonly ITokenService _tokenService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public LoginWithGoogleUseCase(
        IUserRepository userRepository,
        IRefreshTokenRepository refreshTokenRepository,
        ITermsAcceptanceRepository termsAcceptanceRepository,
        ITermsProvider termsProvider,
        IGoogleIdentityVerifier googleIdentityVerifier,
        ITokenService tokenService,
        IUnitOfWork unitOfWork,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(termsAcceptanceRepository);
        ArgumentNullException.ThrowIfNull(termsProvider);

        _userRepository = userRepository;
        _refreshTokenRepository = refreshTokenRepository;
        _termsAcceptanceRepository = termsAcceptanceRepository;
        _termsProvider = termsProvider;
        _googleIdentityVerifier = googleIdentityVerifier;
        _tokenService = tokenService;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<AuthenticationResult> ExecuteAsync(
        LoginWithGoogleCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.IdToken))
        {
            throw new RequestValidationException("idToken", "Google ID token is required.");
        }

        var verifiedIdentity = await _googleIdentityVerifier.VerifyIdTokenAsync(command.IdToken, cancellationToken);

        if (string.IsNullOrWhiteSpace(verifiedIdentity.Subject))
        {
            throw new InvalidGoogleTokenException("Verified Google ID token is missing the subject identifier.");
        }

        if (!verifiedIdentity.EmailVerified)
        {
            throw new InvalidGoogleTokenException("Google account email address is not verified.");
        }

        var email = EmailAddress.Create(verifiedIdentity.Email);
        var utcNow = _timeProvider.GetUtcNow();
        var currentLegalDocs = _termsProvider.GetCurrentTerms();

        var existingUser = await _userRepository.GetByExternalLoginAsync(
            UserExternalLogin.GoogleProvider,
            verifiedIdentity.Subject,
            cancellationToken);

        if (existingUser is not null)
        {
            existingUser.EnsureActive();

            return await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                existingUser.RecordSuccessfulLogin(utcNow);
                _userRepository.Update(existingUser);

                return await IssueTokensForUserAsync(existingUser, currentLegalDocs, utcNow, ct);
            }, cancellationToken);
        }

        if (await _userRepository.ExistsByEmailAsync(email, cancellationToken))
        {
            throw new ExternalIdentityConflictException();
        }

        var validationErrors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        UserRole? parsedRole = null;

        if (string.IsNullOrWhiteSpace(command.Role))
        {
            validationErrors["role"] = ["Role (STUDENT or LANDLORD) is required when registering with Google for the first time."];
        }
        else
        {
            try
            {
                parsedRole = UserRoleExtensions.ParseSelfRegistrationRole(command.Role);
            }
            catch (DomainException ex)
            {
                validationErrors["role"] = [ex.Message];
            }
        }

        LegalAcceptanceValidator.CollectRegistrationErrors(
            command.TermsAccepted,
            command.TermsVersion,
            command.TermsDocumentHash,
            command.PrivacyAccepted,
            command.PrivacyVersion,
            command.PrivacyDocumentHash,
            command.AgeConfirmed,
            currentLegalDocs,
            validationErrors,
            out var hasVersionMismatch);

        if (validationErrors.Count > 0)
        {
            if (hasVersionMismatch)
            {
                throw new LegalVersionMismatchException(
                    currentLegalDocs.Terms.Version,
                    currentLegalDocs.Privacy.Version,
                    validationErrors,
                    currentTermsDocumentHash: currentLegalDocs.Terms.DocumentHash,
                    currentPrivacyDocumentHash: currentLegalDocs.Privacy.DocumentHash);
            }

            throw new RequestValidationException(validationErrors);
        }

        var role = parsedRole!.Value;

        return await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var newUser = User.RegisterGoogleUser(email, verifiedIdentity.Subject, role, utcNow);
            newUser.AcceptTerms(currentLegalDocs.Terms.Version, utcNow);
            newUser.AcceptPrivacy(currentLegalDocs.Privacy.Version, utcNow);
            newUser.ConfirmAge18Plus(utcNow);

            var termsRecord = TermsAcceptanceRecord.Create(
                newUser.Id,
                LegalDocumentType.TermsOfService,
                currentLegalDocs.Terms.Version,
                utcNow,
                TermsAcceptanceSource.GoogleRegister,
                currentLegalDocs.Terms.DocumentHash);
            var privacyRecord = TermsAcceptanceRecord.Create(
                newUser.Id,
                LegalDocumentType.PrivacyPolicy,
                currentLegalDocs.Privacy.Version,
                utcNow,
                TermsAcceptanceSource.GoogleRegister,
                currentLegalDocs.Privacy.DocumentHash);
            var ageRecord = TermsAcceptanceRecord.Create(
                newUser.Id,
                LegalDocumentType.AgeConfirmation18Plus,
                LegalDocumentTypeExtensions.AgeConfirmationVersion,
                utcNow,
                TermsAcceptanceSource.GoogleRegister,
                documentHash: null);

            // Persist immutable audit records FIRST before creating the User and issuing tokens.
            await _termsAcceptanceRepository.AddAsync(termsRecord, ct);
            await _termsAcceptanceRepository.AddAsync(privacyRecord, ct);
            await _termsAcceptanceRepository.AddAsync(ageRecord, ct);
            await _unitOfWork.SaveChangesAsync(ct);

            await _userRepository.AddAsync(newUser, ct);

            return await IssueTokensForUserAsync(newUser, currentLegalDocs, utcNow, ct);
        }, cancellationToken);
    }

    private Task<AuthenticationResult> IssueTokensForUserAsync(
        User user,
        LegalDocumentsSnapshot currentLegalDocs,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken) =>
        AuthTokenSessionHelper.IssueSessionAsync(
            user,
            _refreshTokenRepository,
            _tokenService,
            _unitOfWork,
            utcNow,
            cancellationToken,
            currentLegalDocs);
}
