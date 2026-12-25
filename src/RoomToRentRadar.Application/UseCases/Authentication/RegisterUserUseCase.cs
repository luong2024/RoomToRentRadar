using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.Validators;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.UseCases.Authentication;

public sealed class RegisterUserUseCase : IRegisterUserUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly ITermsAcceptanceRepository _termsAcceptanceRepository;
    private readonly ITermsProvider _termsProvider;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public RegisterUserUseCase(
        IUserRepository userRepository,
        ITermsAcceptanceRepository termsAcceptanceRepository,
        ITermsProvider termsProvider,
        IPasswordHasher passwordHasher,
        IUnitOfWork unitOfWork,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(termsAcceptanceRepository);
        ArgumentNullException.ThrowIfNull(termsProvider);
        ArgumentNullException.ThrowIfNull(passwordHasher);
        ArgumentNullException.ThrowIfNull(unitOfWork);

        _userRepository = userRepository;
        _termsAcceptanceRepository = termsAcceptanceRepository;
        _termsProvider = termsProvider;
        _passwordHasher = passwordHasher;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<RegisterUserResult> ExecuteAsync(
        RegisterUserCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var email = EmailAddress.Create(command.Email);
        var role = UserRoleExtensions.ParseSelfRegistrationRole(command.Role);
        PasswordPolicyValidator.Validate(command.Password);

        var currentDocs = _termsProvider.GetCurrentTerms();
        LegalAcceptanceValidator.ValidateRegistration(
            command.TermsAccepted,
            command.TermsVersion,
            command.TermsDocumentHash,
            command.PrivacyAccepted,
            command.PrivacyVersion,
            command.PrivacyDocumentHash,
            command.AgeConfirmed,
            currentDocs);

        if (await _userRepository.ExistsByEmailAsync(email, cancellationToken))
        {
            throw new DuplicateEmailException();
        }

        var passwordHash = _passwordHasher.HashPassword(command.Password);
        var utcNow = _timeProvider.GetUtcNow();

        var user = User.RegisterLocalUser(email, passwordHash, role, utcNow);
        user.AcceptTerms(currentDocs.Terms.Version, utcNow);
        user.AcceptPrivacy(currentDocs.Privacy.Version, utcNow);
        user.ConfirmAge18Plus(utcNow);

        var termsRecord = TermsAcceptanceRecord.Create(
            user.Id,
            LegalDocumentType.TermsOfService,
            currentDocs.Terms.Version,
            utcNow,
            TermsAcceptanceSource.LocalRegister,
            currentDocs.Terms.DocumentHash);
        var privacyRecord = TermsAcceptanceRecord.Create(
            user.Id,
            LegalDocumentType.PrivacyPolicy,
            currentDocs.Privacy.Version,
            utcNow,
            TermsAcceptanceSource.LocalRegister,
            currentDocs.Privacy.DocumentHash);
        var ageRecord = TermsAcceptanceRecord.Create(
            user.Id,
            LegalDocumentType.AgeConfirmation18Plus,
            LegalDocumentTypeExtensions.AgeConfirmationVersion,
            utcNow,
            TermsAcceptanceSource.LocalRegister,
            documentHash: null);

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            // Persist immutable audit records FIRST so a partial failure can never create
            // an account with granted legal-acceptance flags lacking audit evidence.
            await _termsAcceptanceRepository.AddAsync(termsRecord, ct);
            await _termsAcceptanceRepository.AddAsync(privacyRecord, ct);
            await _termsAcceptanceRepository.AddAsync(ageRecord, ct);
            await _unitOfWork.SaveChangesAsync(ct);

            await _userRepository.AddAsync(user, ct);
            await _unitOfWork.SaveChangesAsync(ct);
        }, cancellationToken);

        return new RegisterUserResult(
            user.Id,
            user.Email.Value,
            user.Role.ToRoleName(),
            user.CreatedAt);
    }
}
