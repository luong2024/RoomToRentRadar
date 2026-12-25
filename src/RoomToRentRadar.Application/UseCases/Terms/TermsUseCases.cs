using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.Authentication;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Terms;

public sealed class GetCurrentTermsUseCase : IGetCurrentTermsUseCase
{
    private readonly ITermsProvider _termsProvider;

    public GetCurrentTermsUseCase(ITermsProvider termsProvider)
    {
        ArgumentNullException.ThrowIfNull(termsProvider);
        _termsProvider = termsProvider;
    }

    public CurrentLegalDocumentsDto Execute()
    {
        var current = _termsProvider.GetCurrentTerms();
        return new CurrentLegalDocumentsDto(
            Terms: MapDocument(current.Terms),
            Privacy: MapDocument(current.Privacy));
    }

    private static LegalDocumentDto MapDocument(LegalDocumentSnapshot snapshot) =>
        new(
            DocumentType: snapshot.DocumentType.ToWireName(),
            Version: snapshot.Version,
            EffectiveAtUtc: snapshot.EffectiveAtUtc,
            Title: snapshot.Title,
            Summary: snapshot.Summary,
            Content: snapshot.Content,
            Url: snapshot.Url,
            DocumentHash: snapshot.DocumentHash);
}

public sealed class GetMyTermsStatusUseCase : IGetMyTermsStatusUseCase
{
    private readonly IUserReader _userReader;
    private readonly ITermsProvider _termsProvider;

    public GetMyTermsStatusUseCase(IUserReader userReader, ITermsProvider termsProvider)
    {
        ArgumentNullException.ThrowIfNull(userReader);
        ArgumentNullException.ThrowIfNull(termsProvider);
        _userReader = userReader;
        _termsProvider = termsProvider;
    }

    public async Task<TermsStatusResult> ExecuteAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new AuthenticationFailedException("Authenticated user identifier is missing.");
        }

        var user = await _userReader.GetByIdAsync(userId, cancellationToken)
            ?? throw new NotFoundException("User account was not found.");

        user.EnsureActive();
        var current = _termsProvider.GetCurrentTerms();

        return BuildStatus(user, current);
    }

    internal static TermsStatusResult BuildStatus(User user, LegalDocumentsSnapshot current)
    {
        var requiresTerms = user.RequiresTermsAcceptance(current.Terms.Version);
        var requiresPrivacy = user.RequiresPrivacyAcceptance(current.Privacy.Version);
        return new TermsStatusResult(
            UserId: user.Id,
            CurrentTermsVersion: current.Terms.Version,
            AcceptedTermsVersion: user.AcceptedTermsVersion,
            TermsAcceptedAtUtc: user.TermsAcceptedAt,
            RequiresTermsAcceptance: requiresTerms,
            CurrentPrivacyVersion: current.Privacy.Version,
            AcceptedPrivacyVersion: user.AcceptedPrivacyVersion,
            PrivacyAcceptedAtUtc: user.PrivacyAcceptedAt,
            RequiresPrivacyAcceptance: requiresPrivacy,
            RequiresLegalAcceptance: requiresTerms || requiresPrivacy);
    }
}

public sealed class AcceptTermsUseCase : IAcceptTermsUseCase
{
    private const int MaxSyncRetryAttempts = 3;

    private readonly IUserRepository _userRepository;
    private readonly ITermsAcceptanceRepository _termsAcceptanceRepository;
    private readonly ITermsProvider _termsProvider;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public AcceptTermsUseCase(
        IUserRepository userRepository,
        ITermsAcceptanceRepository termsAcceptanceRepository,
        ITermsProvider termsProvider,
        IUnitOfWork unitOfWork,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(termsAcceptanceRepository);
        ArgumentNullException.ThrowIfNull(termsProvider);
        ArgumentNullException.ThrowIfNull(unitOfWork);

        _userRepository = userRepository;
        _termsAcceptanceRepository = termsAcceptanceRepository;
        _termsProvider = termsProvider;
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<AcceptTermsResult> ExecuteAsync(
        AcceptTermsCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.UserId == Guid.Empty)
        {
            throw new AuthenticationFailedException("Authenticated user identifier is missing.");
        }

        var utcNow = _timeProvider.GetUtcNow();

        for (var attempt = 1; attempt <= MaxSyncRetryAttempts; attempt++)
        {
            // Always re-read the authoritative legal snapshot on every attempt so a hot-reload
            // from V1 -> V2 during retry rejects stale V1 commands instead of downgrading User.
            var current = _termsProvider.GetCurrentTerms();

            try
            {
                return await _unitOfWork.ExecuteInTransactionAsync(async ct =>
                {
                    var user = await _userRepository.GetByIdAsync(command.UserId, ct)
                        ?? throw new NotFoundException("User account was not found.");
                    user.EnsureActive();

                    // D1: Admin accounts are exempt from the legal re-acceptance gate.
                    if (user.Role == UserRole.Admin)
                    {
                        return new AcceptTermsResult(
                            GetMyTermsStatusUseCase.BuildStatus(user, current),
                            Array.Empty<TermsAcceptanceResult>());
                    }

                    var needTerms = user.RequiresTermsAcceptance(current.Terms.Version);
                    var needPrivacy = user.RequiresPrivacyAcceptance(current.Privacy.Version);

                    LegalAcceptanceValidator.ValidateReAcceptance(
                        needTerms,
                        needPrivacy,
                        command.TermsAccepted,
                        command.TermsVersion,
                        command.TermsDocumentHash,
                        command.PrivacyAccepted,
                        command.PrivacyVersion,
                        command.PrivacyDocumentHash,
                        current);

                    var targets = new List<LegalDocumentSnapshot>(2);
                    if (needTerms || command.TermsAccepted)
                    {
                        targets.Add(current.Terms);
                    }

                    if (needPrivacy || command.PrivacyAccepted)
                    {
                        targets.Add(current.Privacy);
                    }

                    if (targets.Count == 0)
                    {
                        return new AcceptTermsResult(
                            GetMyTermsStatusUseCase.BuildStatus(user, current),
                            Array.Empty<TermsAcceptanceResult>());
                    }

                    // Step 1: Durably persist immutable audit records FIRST (never grant access on
                    // UserDocument before the corresponding audit record exists in storage).
                    var recorded = new List<TermsAcceptanceResult>(targets.Count);
                    var resolvedRecords = new List<(LegalDocumentSnapshot Doc, TermsAcceptanceRecord Record)>(targets.Count);
                    var auditAdded = false;

                    foreach (var doc in targets)
                    {
                        var existing = await _termsAcceptanceRepository.GetByUserDocumentAndVersionAsync(
                            user.Id,
                            doc.DocumentType,
                            doc.Version,
                            ct);

                        TermsAcceptanceRecord effectiveRecord;
                        if (existing is not null)
                        {
                            if (!string.IsNullOrWhiteSpace(existing.DocumentHash) &&
                                !string.Equals(existing.DocumentHash, doc.DocumentHash, StringComparison.OrdinalIgnoreCase))
                            {
                                var mismatchField = doc.DocumentType == LegalDocumentType.PrivacyPolicy
                                    ? LegalAcceptanceValidator.PrivacyDocumentHashField
                                    : LegalAcceptanceValidator.TermsDocumentHashField;
                                throw new LegalVersionMismatchException(
                                    current.Terms.Version,
                                    current.Privacy.Version,
                                    new Dictionary<string, string[]>(StringComparer.Ordinal)
                                    {
                                        [mismatchField] = ["Stored acceptance hash does not match current document content. Please review and accept the latest version."]
                                    },
                                    currentTermsDocumentHash: current.Terms.DocumentHash,
                                    currentPrivacyDocumentHash: current.Privacy.DocumentHash);
                            }

                            effectiveRecord = existing;
                        }
                        else
                        {
                            effectiveRecord = TermsAcceptanceRecord.Create(
                                user.Id,
                                doc.DocumentType,
                                doc.Version,
                                utcNow,
                                TermsAcceptanceSource.ReAcceptance,
                                doc.DocumentHash);
                            await _termsAcceptanceRepository.AddAsync(effectiveRecord, ct);
                            auditAdded = true;
                        }

                        resolvedRecords.Add((doc, effectiveRecord));
                        recorded.Add(MapAcceptance(effectiveRecord));
                    }

                    if (auditAdded)
                    {
                        await _unitOfWork.SaveChangesAsync(ct);
                    }

                    // Step 2: Only after audit records are durably stored, update UserDocument.
                    var userModified = false;
                    foreach (var (doc, effectiveRecord) in resolvedRecords)
                    {
                        if (doc.DocumentType == LegalDocumentType.TermsOfService &&
                            !user.HasAcceptedTermsVersion(doc.Version))
                        {
                            user.AcceptTerms(doc.Version, effectiveRecord.AcceptedAt, updatedAtUtc: utcNow);
                            userModified = true;
                        }
                        else if (doc.DocumentType == LegalDocumentType.PrivacyPolicy &&
                                 !user.HasAcceptedPrivacyVersion(doc.Version))
                        {
                            user.AcceptPrivacy(doc.Version, effectiveRecord.AcceptedAt, updatedAtUtc: utcNow);
                            userModified = true;
                        }
                    }

                    if (userModified)
                    {
                        _userRepository.Update(user);
                        await _unitOfWork.SaveChangesAsync(ct);
                    }

                    return new AcceptTermsResult(
                        GetMyTermsStatusUseCase.BuildStatus(user, current),
                        recorded);
                }, cancellationToken);
            }
            catch (TermsRecordAlreadyExistsException) when (attempt < MaxSyncRetryAttempts)
            {
                // Concurrent acceptance created the deterministic record first.
                // Retry with fresh snapshot and fresh User ETag to sync UserDocument safely.
            }
            catch (ConcurrencyConflictException) when (attempt < MaxSyncRetryAttempts)
            {
                // Another update (e.g. LastLoginAt) bumped User ETag; retry with fresh snapshot and ETag.
            }
        }

        throw new ConcurrencyConflictException(
            "Unable to synchronize legal acceptance state due to concurrent updates. Please retry.");
    }

    private static TermsAcceptanceResult MapAcceptance(TermsAcceptanceRecord record) =>
        new(
            UserId: record.UserId,
            DocumentType: record.DocumentType.ToWireName(),
            Version: record.TermsVersion,
            AcceptedAtUtc: record.AcceptedAt,
            Source: record.Source.ToWireName());
}
