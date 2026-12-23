using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Application.UseCases.HouseRules;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomStatus = RoomToRentRadar.Domain.Entities.RoomStatus;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.Tests;

public class HouseRulesUseCasesTests
{
    private FakeRoomRepository _roomRepo = null!;
    private FakeHouseRulesRepository _houseRulesRepo = null!;

    [SetUp]
    public void SetUp()
    {
        _roomRepo = new FakeRoomRepository();
        _houseRulesRepo = new FakeHouseRulesRepository();
    }

    [Test]
    public async Task GetRoomHouseRules_WhenNoStructuredRulesExist_ShouldReturnLegacyFallback()
    {
        var room = new Room
        {
            Id = "room-legacy",
            HouseRules = ["No smoking", "Curfew 23:00"]
        };
        _roomRepo.Seed(room);

        var useCase = new GetRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo);

        var result = await useCase.ExecuteAsync("room-legacy");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsLegacyFallback, Is.True);
            Assert.That(result.Version, Is.EqualTo(0));
            Assert.That(result.AdditionalRules, Is.EqualTo(new[] { "No smoking", "Curfew 23:00" }));
        });
    }

    [Test]
    public async Task UpdateRoomHouseRules_WhenExpectedVersionMismatches_ShouldThrowConcurrencyConflict()
    {
        var landlordId = Guid.NewGuid();
        var room = new Room { Id = "room-1", LandlordId = landlordId };
        _roomRepo.Seed(room);

        var policy = HouseRulesPolicy.Create("22:00", "No guests", "Electric only", "1 bike");
        var (existing, rev1) = RoomHouseRules.CreateInitial("room-1", landlordId, policy, landlordId, false, null, DateTimeOffset.UtcNow);
        await _houseRulesRepo.SaveAsync(existing, rev1);

        var useCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);

        var cmd = new UpdateHouseRulesCommand(
            "room-1",
            landlordId,
            UserRoleExtensions.LandlordRoleName,
            ExpectedVersion: 99,
            "23:00",
            "Guests until 21:00",
            "Allowed",
            "1 bike",
            null,
            "Update");

        Assert.ThrowsAsync<ConcurrencyConflictException>(() => useCase.ExecuteAsync(cmd));
    }

    [Test]
    public void UpdateRoomHouseRules_WhenDifferentLandlord_ShouldThrowOwnershipException()
    {
        var ownerId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        _roomRepo.Seed(new Room { Id = "room-1", LandlordId = ownerId });

        var useCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);

        var cmd = new UpdateHouseRulesCommand(
            "room-1",
            otherId,
            UserRoleExtensions.LandlordRoleName,
            ExpectedVersion: null,
            "23:00",
            "Guests until 21:00",
            "Allowed",
            "1 bike",
            null,
            null);

        Assert.ThrowsAsync<HouseRulesOwnershipException>(() => useCase.ExecuteAsync(cmd));
    }

    [Test]
    public async Task UpdateRoomHouseRules_WhenPolicyUnchanged_ShouldNotIncrementVersionOrSave()
    {
        var landlordId = Guid.NewGuid();
        var room = new Room { Id = "room-1", LandlordId = landlordId };
        _roomRepo.Seed(room);

        var policy = HouseRulesPolicy.Create("22:00", "No guests", "Electric only", "1 bike", ["No pets"]);
        var (existing, rev1) = RoomHouseRules.CreateInitial("room-1", landlordId, policy, landlordId, false, null, DateTimeOffset.UtcNow);
        await _houseRulesRepo.SaveAsync(existing, rev1);

        var useCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);

        var cmd = new UpdateHouseRulesCommand(
            "room-1",
            landlordId,
            UserRoleExtensions.LandlordRoleName,
            ExpectedVersion: 1,
            " 22:00 ",
            "No guests",
            "Electric only",
            "1 bike",
            ["No pets"],
            "No actual change");

        var result = await useCase.ExecuteAsync(cmd);
        var history = await _houseRulesRepo.GetRevisionsByRoomIdAsync("room-1");

        Assert.Multiple(() =>
        {
            Assert.That(result.Version, Is.EqualTo(1));
            Assert.That(result.LandlordId, Is.EqualTo(landlordId));
            Assert.That(history, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenLandlordReassigned_OldLandlordRejectedNewLandlordSucceeds_AndHistoryPreserved()
    {
        var landlordA = Guid.NewGuid();
        var landlordB = Guid.NewGuid();
        var room = new Room { Id = "room-reassign", LandlordId = landlordA };
        _roomRepo.Seed(room);

        var initialPolicy = HouseRulesPolicy.Create("22:00", "No guests", "Electric only", "1 bike");
        var (existing, rev1) = RoomHouseRules.CreateInitial("room-reassign", landlordA, initialPolicy, landlordA, false, "v1", DateTimeOffset.UtcNow.AddHours(-1));
        await _houseRulesRepo.SaveAsync(existing, rev1);

        // Simulate admin reassigning room ownership from Landlord A to Landlord B
        room.LandlordId = landlordB;

        var updateUseCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);
        var getUseCase = new GetRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo);

        // Old landlord A must be rejected
        Assert.ThrowsAsync<HouseRulesOwnershipException>(() => updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
            "room-reassign",
            landlordA,
            UserRoleExtensions.LandlordRoleName,
            ExpectedVersion: 1,
            "23:00",
            "No guests",
            "Electric only",
            "1 bike",
            [],
            "Old landlord attempt")));

        // New landlord B can update without losing version history
        var updated = await updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
            "room-reassign",
            landlordB,
            UserRoleExtensions.LandlordRoleName,
            ExpectedVersion: 1,
            "23:00",
            "Guests until 21:00",
            "Electric only",
            "1 bike",
            [],
            "New landlord update"));

        var fetched = await getUseCase.ExecuteAsync("room-reassign");
        var history = await _houseRulesRepo.GetRevisionsByRoomIdAsync("room-reassign");

        Assert.Multiple(() =>
        {
            Assert.That(updated.Version, Is.EqualTo(2));
            Assert.That(updated.LandlordId, Is.EqualTo(landlordB));
            Assert.That(fetched.LandlordId, Is.EqualTo(landlordB));
            Assert.That(history.Select(h => h.Version), Is.EqualTo(new[] { 2, 1 }));
        });
    }

    [Test]
    public async Task ExecuteAsync_WhenAdminCreatesRulesBeforeLandlordAssigned_AssignedLandlordCanUpdate()
    {
        var adminId = Guid.NewGuid();
        var landlordB = Guid.NewGuid();
        var room = new Room { Id = "room-unassigned", LandlordId = null };
        _roomRepo.Seed(room);

        var updateUseCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);

        var initial = await updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
            "room-unassigned",
            adminId,
            UserRoleExtensions.AdminRoleName,
            ExpectedVersion: 0,
            "22:00",
            "No guests",
            "Electric only",
            "1 bike",
            [],
            "Initial admin rules"));

        Assert.That(initial.LandlordId, Is.Null);

        // Admin subsequently assigns Landlord B
        room.LandlordId = landlordB;

        var updated = await updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
            "room-unassigned",
            landlordB,
            UserRoleExtensions.LandlordRoleName,
            ExpectedVersion: 1,
            "23:00",
            "Guests until 21:00",
            "Electric only",
            "1 bike",
            [],
            "Landlord B update"));

        Assert.Multiple(() =>
        {
            Assert.That(updated.Version, Is.EqualTo(2));
            Assert.That(updated.LandlordId, Is.EqualTo(landlordB));
        });
    }

    [Test]
    public async Task UpdateRoomHouseRules_WithExpandedStructuredFields_SyncsRoomRentalRulesAndCreatesNewVersion()
    {
        var landlordId = Guid.NewGuid();
        var room = new Room { Id = "room-expanded", LandlordId = landlordId };
        _roomRepo.Seed(room);

        var updateUseCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);
        var historyUseCase = new GetHouseRulesHistoryUseCase(_roomRepo, _houseRulesRepo);

        var v1 = await updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
            "room-expanded",
            landlordId,
            UserRoleExtensions.LandlordRoleName,
            ExpectedVersion: null,
            "22:00 - 06:00",
            "Allowed until 21:30",
            "Electric stove",
            "1 motorbike",
            ["Keep clean"],
            "Initial rules",
            AccessHoursType: AccessHoursType.Curfew,
            CurfewTime: "23:00",
            LivesWithLandlord: false,
            AllowsPets: false,
            AllowsCooking: true,
            VisitorPolicy: VisitorPolicy.Conditional,
            VisitorConditions: "Before 21:30",
            TenantGenderPreference: TenantGenderPreference.Female,
            MinimumLeaseMonths: 6,
            PaymentCycleMonths: 1,
            HasRentalContract: true));

        // Same payload is idempotent (no new version)
        var v1Again = await updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
            "room-expanded",
            landlordId,
            UserRoleExtensions.LandlordRoleName,
            ExpectedVersion: 1,
            "22:00 - 06:00",
            "Allowed until 21:30",
            "Electric stove",
            "1 motorbike",
            ["Keep clean"],
            "No-op",
            AccessHoursType: AccessHoursType.Curfew,
            CurfewTime: "23:00",
            LivesWithLandlord: false,
            AllowsPets: false,
            AllowsCooking: true,
            VisitorPolicy: VisitorPolicy.Conditional,
            VisitorConditions: "Before 21:30",
            TenantGenderPreference: TenantGenderPreference.Female,
            MinimumLeaseMonths: 6,
            PaymentCycleMonths: 1,
            HasRentalContract: true));

        // Changing only PaymentCycleMonths creates v2
        var v2 = await updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
            "room-expanded",
            landlordId,
            UserRoleExtensions.LandlordRoleName,
            ExpectedVersion: 1,
            "22:00 - 06:00",
            "Allowed until 21:30",
            "Electric stove",
            "1 motorbike",
            ["Keep clean"],
            "Quarterly payment",
            AccessHoursType: AccessHoursType.Curfew,
            CurfewTime: "23:00",
            LivesWithLandlord: false,
            AllowsPets: false,
            AllowsCooking: true,
            VisitorPolicy: VisitorPolicy.Conditional,
            VisitorConditions: "Before 21:30",
            TenantGenderPreference: TenantGenderPreference.Female,
            MinimumLeaseMonths: 6,
            PaymentCycleMonths: 3,
            HasRentalContract: true));

        var history = await historyUseCase.ExecuteAsync("room-expanded");

        Assert.Multiple(() =>
        {
            Assert.That(v1.Version, Is.EqualTo(1));
            Assert.That(v1Again.Version, Is.EqualTo(1));
            Assert.That(v2.Version, Is.EqualTo(2));
            Assert.That(v2.PaymentCycleMonths, Is.EqualTo(3));
            Assert.That(room.RentalRules?.PaymentCycleMonths, Is.EqualTo(3));
            Assert.That(room.RentalRules?.CurfewTime, Is.EqualTo(new TimeOnly(23, 0)));
            Assert.That(history, Has.Count.EqualTo(2));
            Assert.That(history[0].PaymentCycleMonths, Is.EqualTo(3));
            Assert.That(history[1].PaymentCycleMonths, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task GetRoomHouseRules_WhenLegacyRoomHasRentalRules_MapsFallbackStructuredFields()
    {
        var room = new Room
        {
            Id = "room-legacy-rental",
            LandlordId = Guid.NewGuid(),
            RentalRules = RentalRules.Create(
                accessHoursType: AccessHoursType.Unrestricted,
                allowsPets: true,
                minimumLeaseMonths: 12,
                paymentCycleMonths: 1)
        };
        _roomRepo.Seed(room);

        var getUseCase = new GetRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo);
        var result = await getUseCase.ExecuteAsync("room-legacy-rental");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsLegacyFallback, Is.True);
            Assert.That(result.AccessHoursType, Is.EqualTo(AccessHoursType.Unrestricted));
            Assert.That(result.AllowsPets, Is.True);
            Assert.That(result.MinimumLeaseMonths, Is.EqualTo(12));
            Assert.That(result.PaymentCycleMonths, Is.EqualTo(1));
        });
    }

    [Test]
    public void UpdateRoomHouseRules_WithInvalidCurfewTimeFormat_ThrowsHouseRulesValidationException()
    {
        var landlordId = Guid.NewGuid();
        _roomRepo.Seed(new Room { Id = "room-bad-time", LandlordId = landlordId });

        var updateUseCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);

        Assert.ThrowsAsync<HouseRulesValidationException>(() =>
            updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
                "room-bad-time",
                landlordId,
                UserRoleExtensions.LandlordRoleName,
                null,
                "22:00",
                "Guests ok",
                "Cooking ok",
                "Parking ok",
                null,
                null,
                AccessHoursType: AccessHoursType.Curfew,
                CurfewTime: "25:99")));
    }

    [Test]
    public void UpdateRoomHouseRules_WithSecondsInCurfewTime_ThrowsHouseRulesValidationException()
    {
        var landlordId = Guid.NewGuid();
        _roomRepo.Seed(new Room { Id = "room-sec-time", LandlordId = landlordId });

        var updateUseCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);

        Assert.ThrowsAsync<HouseRulesValidationException>(() =>
            updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
                "room-sec-time",
                landlordId,
                UserRoleExtensions.LandlordRoleName,
                null,
                "22:00",
                "Guests ok",
                "Cooking ok",
                "Parking ok",
                null,
                null,
                AccessHoursType: AccessHoursType.Curfew,
                CurfewTime: "23:00:30")));
    }

    [Test]
    public async Task UpdateRoomHouseRules_WhenRoomUpdateHitsConcurrencyConflict_RetriesAndSyncsRentalRules()
    {
        var landlordId = Guid.NewGuid();
        var room = new Room { Id = "room-retry-sync", LandlordId = landlordId };
        _roomRepo.Seed(room);
        _roomRepo.RemainingConcurrencyFailures = 1;

        var updateUseCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);

        var result = await updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
            "room-retry-sync",
            landlordId,
            UserRoleExtensions.LandlordRoleName,
            null,
            "22:00",
            "Guests ok",
            "Cooking ok",
            "Parking ok",
            null,
            null,
            AllowsPets: false,
            PaymentCycleMonths: 3));

        var syncedRoom = await _roomRepo.GetByIdAsync("room-retry-sync");
        Assert.Multiple(() =>
        {
            Assert.That(result.Version, Is.EqualTo(1));
            Assert.That(_roomRepo.RemainingConcurrencyFailures, Is.EqualTo(0));
            Assert.That(syncedRoom?.RentalRules?.AllowsPets, Is.False);
            Assert.That(syncedRoom?.RentalRules?.PaymentCycleMonths, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task UpdateRoomHouseRules_WhenSamePolicyHasDriftedRoomRentalRules_RepairsRoomRentalRules()
    {
        var landlordId = Guid.NewGuid();
        var room = new Room
        {
            Id = "room-drift-repair",
            LandlordId = landlordId,
            RentalRules = RentalRules.Create(allowsPets: true, paymentCycleMonths: 1)
        };
        _roomRepo.Seed(room);

        var policy = HouseRulesPolicy.Create(
            "22:00",
            "Guests ok",
            "Cooking ok",
            "Parking ok",
            allowsPets: false,
            paymentCycleMonths: 3);
        var (initial, rev1) = RoomHouseRules.CreateInitial(
            "room-drift-repair",
            landlordId,
            policy,
            landlordId,
            isAdmin: false,
            changeNote: null,
            utcNow: DateTimeOffset.UtcNow);
        await _houseRulesRepo.SaveAsync(initial, rev1);

        var updateUseCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);
        var result = await updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
            "room-drift-repair",
            landlordId,
            UserRoleExtensions.LandlordRoleName,
            ExpectedVersion: 1,
            "22:00",
            "Guests ok",
            "Cooking ok",
            "Parking ok",
            null,
            null,
            AllowsPets: false,
            PaymentCycleMonths: 3));

        var repairedRoom = await _roomRepo.GetByIdAsync("room-drift-repair");
        Assert.Multiple(() =>
        {
            Assert.That(result.Version, Is.EqualTo(1));
            Assert.That(repairedRoom?.RentalRules?.AllowsPets, Is.False);
            Assert.That(repairedRoom?.RentalRules?.PaymentCycleMonths, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task UpdateRoomHouseRules_WithLegacyFourFieldsOnly_PreservesExistingRoomRentalRulesAndInheritsIntoHouseRules()
    {
        var landlordId = Guid.NewGuid();
        var existingRentalRules = RentalRules.Create(allowsPets: false, minimumLeaseMonths: 6, paymentCycleMonths: 3);
        _roomRepo.Seed(new Room
        {
            Id = "room-preserve-rental",
            LandlordId = landlordId,
            RentalRules = existingRentalRules
        });

        var updateUseCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);
        var result = await updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
            "room-preserve-rental",
            landlordId,
            UserRoleExtensions.LandlordRoleName,
            null,
            "22:30 - 06:00",
            "No overnight guests",
            "Electric stove only",
            "1 motorbike",
            null,
            null));

        var room = await _roomRepo.GetByIdAsync("room-preserve-rental");
        var history = await _houseRulesRepo.GetRevisionsByRoomIdAsync("room-preserve-rental");
        Assert.Multiple(() =>
        {
            Assert.That(result.Version, Is.EqualTo(1));
            Assert.That(result.AllowsPets, Is.False);
            Assert.That(result.MinimumLeaseMonths, Is.EqualTo(6));
            Assert.That(result.PaymentCycleMonths, Is.EqualTo(3));
            Assert.That(history.Single().Policy.PaymentCycleMonths, Is.EqualTo(3));
            Assert.That(room?.RentalRules, Is.Not.Null);
            Assert.That(room!.RentalRules!.AllowsPets, Is.False);
            Assert.That(room.RentalRules.MinimumLeaseMonths, Is.EqualTo(6));
            Assert.That(room.RentalRules.PaymentCycleMonths, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task UpdateRoomHouseRules_WhenUpdatingOnlyAllowsPets_PreservesUneditedRentalRulesAndUsesFieldMask()
    {
        var landlordId = Guid.NewGuid();
        var existingRentalRules = RentalRules.Create(
            allowsPets: true,
            minimumLeaseMonths: 6,
            paymentCycleMonths: 3,
            hasRentalContract: true);
        var room = new Room
        {
            Id = "room-partial-mask",
            LandlordId = landlordId,
            RentalRules = existingRentalRules
        };
        _roomRepo.Seed(room);

        var (initial, rev1) = RoomHouseRules.CreateInitial(
            "room-partial-mask",
            landlordId,
            HouseRulesPolicy.Create(
                "22:00",
                "Guests ok",
                "Cooking ok",
                "Free",
                allowsPets: true,
                minimumLeaseMonths: 6,
                paymentCycleMonths: 3,
                hasRentalContract: true),
            landlordId,
            isAdmin: false,
            changeNote: "v1",
            utcNow: DateTimeOffset.UtcNow);
        await _houseRulesRepo.SaveAsync(initial, rev1);

        var updateUseCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);
        var result = await updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
            "room-partial-mask",
            landlordId,
            UserRoleExtensions.LandlordRoleName,
            ExpectedVersion: 1,
            "22:00",
            "Guests ok",
            "Cooking ok",
            "Free",
            null,
            "No pets allowed",
            AllowsPets: false));

        var updatedRoom = await _roomRepo.GetByIdAsync("room-partial-mask");
        Assert.Multiple(() =>
        {
            Assert.That(result.Version, Is.EqualTo(2));
            Assert.That(result.AllowsPets, Is.False);
            Assert.That(result.MinimumLeaseMonths, Is.EqualTo(6));
            Assert.That(result.PaymentCycleMonths, Is.EqualTo(3));
            Assert.That(result.HasRentalContract, Is.True);
            Assert.That(updatedRoom?.RentalRules?.AllowsPets, Is.False);
            Assert.That(updatedRoom?.RentalRules?.MinimumLeaseMonths, Is.EqualTo(6));
            Assert.That(updatedRoom?.RentalRules?.PaymentCycleMonths, Is.EqualTo(3));
            Assert.That(updatedRoom?.RentalRules?.HasRentalContract, Is.True);
            Assert.That(updatedRoom?.ModifiedRentalRuleFields, Is.EqualTo(RentalRuleFieldMask.AllowsPets));
        });
    }

    [Test]
    public async Task UpdateRoomHouseRules_WhenNewerHouseRulesVersionCommittedDuringRoomRetry_DoesNotOverwriteNewerRoomRules()
    {
        var landlordId = Guid.NewGuid();
        var room = new Room { Id = "room-version-race", LandlordId = landlordId };
        _roomRepo.Seed(room);

        var (v1, rev1) = RoomHouseRules.CreateInitial(
            "room-version-race",
            landlordId,
            HouseRulesPolicy.Create("22:00", "Guests ok", "Cooking ok", "Free", paymentCycleMonths: 1),
            landlordId,
            isAdmin: false,
            changeNote: "v1",
            utcNow: DateTimeOffset.UtcNow);
        await _houseRulesRepo.SaveAsync(v1, rev1);

        // Simulate v3 already winning before v2's Room retry runs.
        _roomRepo.OnFirstConcurrencyFailure = async () =>
        {
            var currentRules = (await _houseRulesRepo.GetByRoomIdAsync("room-version-race"))!;
            var rev3 = currentRules.UpdatePolicy(
                HouseRulesPolicy.Create("22:00", "Guests ok", "Cooking ok", "Free", paymentCycleMonths: 6),
                landlordId,
                landlordId,
                isAdmin: false,
                changeNote: "v3",
                utcNow: DateTimeOffset.UtcNow);
            await _houseRulesRepo.SaveAsync(currentRules, rev3);

            var latestRoom = (await _roomRepo.GetByIdAsync("room-version-race"))!;
            latestRoom.UpdateRentalRules(RentalRules.Create(paymentCycleMonths: 6), RentalRuleFieldMask.PaymentCycleMonths);
            await _roomRepo.UpdateAsync(latestRoom);
        };
        _roomRepo.RemainingConcurrencyFailures = 1;

        var updateUseCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);
        await updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
            "room-version-race",
            landlordId,
            UserRoleExtensions.LandlordRoleName,
            ExpectedVersion: 1,
            "22:00",
            "Guests ok",
            "Cooking ok",
            "Free",
            null,
            "v2",
            PaymentCycleMonths: 3));

        var finalRoom = await _roomRepo.GetByIdAsync("room-version-race");
        Assert.That(finalRoom?.RentalRules?.PaymentCycleMonths, Is.EqualTo(6));
    }

    [Test]
    public async Task UpdateRoomHouseRules_WithCurfewTimeAgainstUnrestrictedBaseline_ThrowsHouseRulesValidationException()
    {
        var landlordId = Guid.NewGuid();
        _roomRepo.Seed(new Room { Id = "room-unrestricted-curfew", LandlordId = landlordId });

        var (initial, rev1) = RoomHouseRules.CreateInitial(
            "room-unrestricted-curfew",
            landlordId,
            HouseRulesPolicy.Create(
                "22:00",
                "Guests ok",
                "Cooking ok",
                "Free",
                accessHoursType: AccessHoursType.Unrestricted),
            landlordId,
            isAdmin: false,
            changeNote: "v1",
            utcNow: DateTimeOffset.UtcNow);
        await _houseRulesRepo.SaveAsync(initial, rev1);

        var updateUseCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);
        Assert.ThrowsAsync<HouseRulesValidationException>(() =>
            updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
                "room-unrestricted-curfew",
                landlordId,
                UserRoleExtensions.LandlordRoleName,
                ExpectedVersion: 1,
                "22:00",
                "Guests ok",
                "Cooking ok",
                "Free",
                null,
                null,
                AccessHoursType: null,
                CurfewTime: "23:00")));
    }

    [Test]
    public async Task UpdateRoomHouseRules_WithHybridLegacyV1HouseRulesAndRoomRentalRules_InheritsRoomRentalRules()
    {
        var landlordId = Guid.NewGuid();
        var room = new Room
        {
            Id = "room-hybrid-legacy",
            LandlordId = landlordId,
            RentalRules = RentalRules.Create(
                allowsPets: false,
                minimumLeaseMonths: 6,
                paymentCycleMonths: 3,
                hasRentalContract: true)
        };
        _roomRepo.Seed(room);

        // Existing v1 HouseRules from T11.1 (text-only, structured fields are null)
        var (v1, rev1) = RoomHouseRules.CreateInitial(
            "room-hybrid-legacy",
            landlordId,
            HouseRulesPolicy.Create("22:00", "Guests ok", "Cooking ok", "Free"),
            landlordId,
            isAdmin: false,
            changeNote: "Legacy T11.1 v1",
            utcNow: DateTimeOffset.UtcNow);
        await _houseRulesRepo.SaveAsync(v1, rev1);

        var updateUseCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);
        var result = await updateUseCase.ExecuteAsync(new UpdateHouseRulesCommand(
            "room-hybrid-legacy",
            landlordId,
            UserRoleExtensions.LandlordRoleName,
            ExpectedVersion: 1,
            "22:30 - 06:00",
            "Guests ok",
            "Cooking ok",
            "Free",
            null,
            "Updated quiet hours"));

        var updatedRoom = await _roomRepo.GetByIdAsync("room-hybrid-legacy");
        Assert.Multiple(() =>
        {
            Assert.That(result.Version, Is.EqualTo(2));
            Assert.That(result.AllowsPets, Is.False);
            Assert.That(result.MinimumLeaseMonths, Is.EqualTo(6));
            Assert.That(result.PaymentCycleMonths, Is.EqualTo(3));
            Assert.That(result.HasRentalContract, Is.True);
            Assert.That(updatedRoom?.RentalRules?.PaymentCycleMonths, Is.EqualTo(3));
            Assert.That(updatedRoom?.RentalRules?.AllowsPets, Is.False);
        });
    }

    [Test]
    public async Task UpdateRoomHouseRules_WhenRoomSyncFailsAllRetries_ThrowsAndAllowsIdempotentRetryWithOriginalExpectedVersion()
    {
        var landlordId = Guid.NewGuid();
        var room = new Room
        {
            Id = "room-partial-recovery",
            LandlordId = landlordId,
            RentalRules = RentalRules.Create(paymentCycleMonths: 1)
        };
        _roomRepo.Seed(room);

        var (v1, rev1) = RoomHouseRules.CreateInitial(
            "room-partial-recovery",
            landlordId,
            HouseRulesPolicy.Create("22:00", "Guests ok", "Cooking ok", "Free", paymentCycleMonths: 1),
            landlordId,
            isAdmin: false,
            changeNote: "v1",
            utcNow: DateTimeOffset.UtcNow);
        await _houseRulesRepo.SaveAsync(v1, rev1);

        _roomRepo.RemainingConcurrencyFailures = 3;

        var updateUseCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);
        var command = new UpdateHouseRulesCommand(
            "room-partial-recovery",
            landlordId,
            UserRoleExtensions.LandlordRoleName,
            ExpectedVersion: 1,
            "22:00",
            "Guests ok",
            "Cooking ok",
            "Free",
            null,
            "v2",
            PaymentCycleMonths: 3);

        Assert.ThrowsAsync<ConcurrencyConflictException>(() => updateUseCase.ExecuteAsync(command));

        // HouseRules already moved to v2, Room still has PaymentCycleMonths = 1.
        // Retrying the exact same request with original ExpectedVersion = 1 must recover Room sync cleanly.
        var recovered = await updateUseCase.ExecuteAsync(command);
        var finalRoom = await _roomRepo.GetByIdAsync("room-partial-recovery");
        Assert.Multiple(() =>
        {
            Assert.That(recovered.Version, Is.EqualTo(2));
            Assert.That(recovered.PaymentCycleMonths, Is.EqualTo(3));
            Assert.That(finalRoom?.RentalRules?.PaymentCycleMonths, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task GetRoomHouseRules_And_History_WhenRoomIsRemoved_ThrowNotFoundException()
    {
        var landlordId = Guid.NewGuid();
        var room = new Room
        {
            Id = "room-hr-removed",
            LandlordId = landlordId,
            Status = RoomStatus.Available,
            IsVerified = true,
            ModerationStatus = ModerationStatus.Approved
        };
        _roomRepo.Seed(room);

        var policy = HouseRulesPolicy.Create("22:00", "No guests", "Electric only", "1 bike");
        var (existing, rev1) = RoomHouseRules.CreateInitial(room.Id, landlordId, policy, landlordId, false, "v1", DateTimeOffset.UtcNow);
        await _houseRulesRepo.SaveAsync(existing, rev1);

        room.RemoveByAdmin(Guid.NewGuid(), "Vi phạm quy định", DateTimeOffset.UtcNow);

        var getCurrentUseCase = new GetRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo);
        var getHistoryUseCase = new GetHouseRulesHistoryUseCase(_roomRepo, _houseRulesRepo);

        Assert.ThrowsAsync<NotFoundException>(() => getCurrentUseCase.ExecuteAsync(room.Id));
        Assert.ThrowsAsync<NotFoundException>(() => getHistoryUseCase.ExecuteAsync(room.Id));
    }

    [Test]
    public async Task UpdateRoomHouseRules_WhenRoomIsRemovedByAdmin_ForLandlord_ThrowsInvalidRoomModerationTransitionAndDoesNotSaveNewVersion()
    {
        var landlordId = Guid.NewGuid();
        var room = new Room
        {
            Id = "room-hr-removed-put",
            LandlordId = landlordId,
            Status = RoomStatus.Available,
            IsVerified = true,
            ModerationStatus = ModerationStatus.Approved
        };
        _roomRepo.Seed(room);

        var policy = HouseRulesPolicy.Create("22:00", "No guests", "Electric only", "1 bike");
        var (existing, rev1) = RoomHouseRules.CreateInitial(room.Id, landlordId, policy, landlordId, false, "v1", DateTimeOffset.UtcNow);
        await _houseRulesRepo.SaveAsync(existing, rev1);

        room.RemoveByAdmin(Guid.NewGuid(), "Vi phạm quy định", DateTimeOffset.UtcNow);

        var updateUseCase = new UpdateRoomHouseRulesUseCase(_roomRepo, _houseRulesRepo, TimeProvider.System);
        var command = new UpdateHouseRulesCommand(
            room.Id,
            landlordId,
            UserRoleExtensions.LandlordRoleName,
            ExpectedVersion: 1,
            "23:00",
            "Guests allowed",
            "Gas allowed",
            "2 bikes",
            null,
            "Attempted edit after removal");

        Assert.ThrowsAsync<InvalidRoomModerationTransitionException>(() => updateUseCase.ExecuteAsync(command));

        var current = await _houseRulesRepo.GetByRoomIdAsync(room.Id);
        Assert.That(current?.CurrentVersion, Is.EqualTo(1));
    }

    private sealed class FakeRoomRepository : IRoomRepository
    {
        private readonly Dictionary<string, Room> _rooms = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, RentalRules?> _committedRentalRules = new(StringComparer.OrdinalIgnoreCase);
        public int RemainingConcurrencyFailures { get; set; }
        public Func<Task>? OnFirstConcurrencyFailure { get; set; }

        public void Seed(Room room)
        {
            _rooms[room.Id] = room;
            _committedRentalRules[room.Id] = room.RentalRules;
        }

        public Task<Room?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
        {
            if (_rooms.TryGetValue(id, out var room))
            {
                if (_committedRentalRules.TryGetValue(id, out var committed))
                {
                    room.UpdateRentalRules(committed, RentalRuleFieldMask.None);
                }

                return Task.FromResult<Room?>(room);
            }

            return Task.FromResult<Room?>(null);
        }

        public async Task UpdateAsync(Room room, GeoLocation? locationUpdate = null, CancellationToken cancellationToken = default)
        {
            if (RemainingConcurrencyFailures > 0)
            {
                RemainingConcurrencyFailures--;
                if (_committedRentalRules.TryGetValue(room.Id, out var committed))
                {
                    // Simulate failed Cosmos write: persisted state remains at last committed RentalRules.
                    room.UpdateRentalRules(committed, RentalRuleFieldMask.None);
                }

                if (OnFirstConcurrencyFailure is not null)
                {
                    var callback = OnFirstConcurrencyFailure;
                    OnFirstConcurrencyFailure = null;
                    await callback();
                }

                throw new ConcurrencyConflictException($"Simulated Room ETag conflict for '{room.Id}'.");
            }

            _rooms[room.Id] = room;
            _committedRentalRules[room.Id] = room.RentalRules;
        }

        public Task<IReadOnlyList<Room>> GetSimilarRoomsAsync(string roomId, decimal price, double area, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Room>>([]);

        public Task<(IReadOnlyList<Room> Items, int TotalCount)> SearchAsync(SearchRoomsQuery query, CancellationToken ct = default) =>
            Task.FromResult<(IReadOnlyList<Room>, int)>(([], 0));
    }

    private sealed class FakeHouseRulesRepository : IHouseRulesRepository
    {
        private readonly Dictionary<string, RoomHouseRules> _current = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<HouseRulesRevision>> _revisions = new(StringComparer.OrdinalIgnoreCase);

        public Task<RoomHouseRules?> GetByRoomIdAsync(string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_current.TryGetValue(roomId, out var rules) ? rules : null);

        public Task<IReadOnlyList<HouseRulesRevision>> GetRevisionsByRoomIdAsync(string roomId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<HouseRulesRevision>>(
                _revisions.TryGetValue(roomId, out var list) ? list.OrderByDescending(r => r.Version).ToList() : []);

        public Task SaveAsync(RoomHouseRules houseRules, HouseRulesRevision newRevision, CancellationToken cancellationToken = default)
        {
            if (houseRules.CurrentVersion == 1 && houseRules.ETag is null)
            {
                if (_current.ContainsKey(houseRules.RoomId))
                {
                    throw new ConcurrencyConflictException($"House rules already exist for room '{houseRules.RoomId}'.");
                }
            }
            else if (_current.TryGetValue(houseRules.RoomId, out var existing) &&
                     !string.Equals(existing.ETag, houseRules.ETag, StringComparison.Ordinal))
            {
                throw new ConcurrencyConflictException($"House rules ETag mismatch for room '{houseRules.RoomId}'.");
            }

            var stored = RoomHouseRules.Rehydrate(
                houseRules.Id,
                houseRules.RoomId,
                houseRules.LandlordId,
                houseRules.CurrentVersion,
                houseRules.CurrentPolicy,
                houseRules.UpdatedAtUtc,
                houseRules.UpdatedByUserId,
                $"etag-{houseRules.CurrentVersion}-{Guid.NewGuid():N}");
            _current[houseRules.RoomId] = stored;
            if (!_revisions.TryGetValue(houseRules.RoomId, out var list))
            {
                list = [];
                _revisions[houseRules.RoomId] = list;
            }
            list.Add(newRevision);
            return Task.CompletedTask;
        }
    }
}
