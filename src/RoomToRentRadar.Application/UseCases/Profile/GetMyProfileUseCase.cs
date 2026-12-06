using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.UseCases.Profile;

public sealed class GetMyProfileUseCase : IGetMyProfileUseCase
{
    private readonly IUserProfileRepository _repository;
    private readonly IKycDocumentStorageService? _kycStorage;
    private readonly TimeProvider _timeProvider;

    public GetMyProfileUseCase(
        IUserProfileRepository repository,
        IKycDocumentStorageService? kycStorage = null,
        TimeProvider? timeProvider = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _kycStorage = kycStorage;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<UserProfileDto> ExecuteAsync(Guid userId, string role, CancellationToken cancellationToken = default)
    {
        var existing = await _repository.GetByUserIdAsync(userId, cancellationToken);
        if (existing is null)
        {
            var parsedRole = UserRoleExtensions.ParseRole(role);
            var newProfile = UserProfile.CreateDefault(userId, parsedRole, _timeProvider.GetUtcNow());
            try
            {
                await _repository.AddAsync(newProfile, cancellationToken);
                existing = newProfile;
            }
            catch (ConcurrencyConflictException)
            {
                // A concurrent operation created the profile. Re-read the saved profile safely.
                existing = await _repository.GetByUserIdAsync(userId, cancellationToken)
                    ?? throw new ConcurrencyConflictException($"Failed to resolve concurrent profile creation for user '{userId}'.");
            }
        }

        return await UserProfileMapper.MapToDtoAsync(existing, _kycStorage, cancellationToken);
    }

    public static Task<UserProfileDto> MapToDtoAsync(
        UserProfile p,
        IKycDocumentStorageService? kycStorage = null,
        CancellationToken cancellationToken = default) =>
        UserProfileMapper.MapToDtoAsync(p, kycStorage, cancellationToken);

}
