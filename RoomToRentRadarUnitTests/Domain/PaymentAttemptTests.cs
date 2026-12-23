using System.Reflection;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Domain;

[TestFixture]
public sealed class PaymentAttemptTests
{
    private const string AttemptId = "11223344556677889900aabbccddeeff";
    private const string OrderId = "abcdef0123456789abcdef0123456789";
    private const string LaunchTokenHash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static readonly DateTime CreatedAt = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime TokenExpiresAt = CreatedAt.AddMinutes(5);

    private static PaymentAttempt CreateSampleAttempt(
        string id = AttemptId,
        string paymentOrderId = OrderId,
        int attemptNumber = 1,
        PaymentProvider provider = PaymentProvider.SepayGateway,
        string launchTokenHash = LaunchTokenHash,
        DateTime? launchTokenExpiresAtUtc = null,
        DateTime? createdAtUtc = null) =>
        PaymentAttempt.CreateInitiated(
            id,
            paymentOrderId,
            attemptNumber,
            provider,
            launchTokenHash,
            launchTokenExpiresAtUtc ?? TokenExpiresAt,
            createdAtUtc ?? CreatedAt);

    private static void AssertValidationFailed(Action action)
    {
        var exception = Assert.Throws<DomainValidationException>(() => action());
        Assert.That(exception!.ErrorCode, Is.EqualTo("VALIDATION_FAILED"));
    }

    [Test]
    public void CreateInitiated_ValidInputs_InitializesInitiatedAttemptAndDerivesProviderOrderRef()
    {
        var attempt = CreateSampleAttempt();

        Assert.Multiple(() =>
        {
            Assert.That(attempt.Id, Is.EqualTo(AttemptId));
            Assert.That(attempt.PaymentOrderId, Is.EqualTo(OrderId));
            Assert.That(attempt.AttemptNumber, Is.EqualTo(1));
            Assert.That(attempt.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(attempt.ProviderOrderRef, Is.EqualTo("RTR-abcdef012345-A1"));
            Assert.That(attempt.ProviderInternalOrderId, Is.Null);
            Assert.That(attempt.ProviderTransactionRef, Is.Null);
            Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
            Assert.That(attempt.LaunchTokenHash, Is.EqualTo(LaunchTokenHash));
            Assert.That(attempt.LaunchTokenExpiresAtUtc, Is.EqualTo(TokenExpiresAt));
            Assert.That(attempt.LaunchedAtUtc, Is.Null);
            Assert.That(attempt.CompletedAtUtc, Is.Null);
            Assert.That(attempt.FailureCode, Is.Null);
            Assert.That(attempt.CreatedAtUtc, Is.EqualTo(CreatedAt));
        });
    }

    [TestCase(1, "RTR-abcdef012345-A1")]
    [TestCase(2, "RTR-abcdef012345-A2")]
    [TestCase(3, "RTR-abcdef012345-A3")]
    public void CreateInitiated_DerivesProviderOrderRefForEveryAllowedAttemptNumber(int attemptNumber, string expectedRef)
    {
        var attempt = CreateSampleAttempt(attemptNumber: attemptNumber);

        Assert.Multiple(() =>
        {
            Assert.That(attempt.AttemptNumber, Is.EqualTo(attemptNumber));
            Assert.That(attempt.ProviderOrderRef, Is.EqualTo(expectedRef));
            Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Initiated));
        });
    }

    [Test]
    public void CreateInitiated_InvalidIdOrOrderId_ThrowsValidationFailed()
    {
        string[] invalidIds =
        [
            "",
            new string('a', 31),
            new string('a', 33),
            new string('A', 32),
            new string('g', 32)
        ];

        foreach (var invalidId in invalidIds)
        {
            AssertValidationFailed(() => CreateSampleAttempt(id: invalidId));
            AssertValidationFailed(() => CreateSampleAttempt(paymentOrderId: invalidId));
        }

        AssertValidationFailed(() => CreateSampleAttempt(id: null!));
        AssertValidationFailed(() => CreateSampleAttempt(paymentOrderId: null!));
    }

    [TestCase(0)]
    [TestCase(4)]
    [TestCase(-1)]
    public void CreateInitiated_AttemptNumberOutOfRange_ThrowsValidationFailed(int attemptNumber)
    {
        AssertValidationFailed(() => CreateSampleAttempt(attemptNumber: attemptNumber));
    }

    [Test]
    public void CreateInitiated_UndefinedProvider_ThrowsValidationFailed()
    {
        AssertValidationFailed(() => CreateSampleAttempt(provider: (PaymentProvider)99));
    }

    [Test]
    public void CreateInitiated_InvalidLaunchTokenHash_ThrowsValidationFailed()
    {
        string[] invalidHashes =
        [
            "",
            new string('a', 63),
            new string('a', 65),
            new string('A', 64),
            new string('g', 64)
        ];

        foreach (var invalidHash in invalidHashes)
        {
            AssertValidationFailed(() => CreateSampleAttempt(launchTokenHash: invalidHash));
        }

        AssertValidationFailed(() => CreateSampleAttempt(launchTokenHash: null!));
    }

    [Test]
    public void CreateInitiated_NonUtcTimestamps_AreNormalizedToUtc()
    {
        var unspecifiedCreated = new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Unspecified);
        var unspecifiedExpiry = unspecifiedCreated.AddMinutes(5);

        var attempt = CreateSampleAttempt(
            launchTokenExpiresAtUtc: unspecifiedExpiry,
            createdAtUtc: unspecifiedCreated);

        Assert.Multiple(() =>
        {
            Assert.That(attempt.CreatedAtUtc, Is.EqualTo(DateTime.SpecifyKind(unspecifiedCreated, DateTimeKind.Utc)));
            Assert.That(attempt.CreatedAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(attempt.LaunchTokenExpiresAtUtc, Is.EqualTo(DateTime.SpecifyKind(unspecifiedExpiry, DateTimeKind.Utc)));
            Assert.That(attempt.LaunchTokenExpiresAtUtc!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
        });
    }

    [Test]
    public void Rehydrate_ValidSucceededAttempt_RoundTripsAllColumns()
    {
        var launchedAt = CreatedAt.AddSeconds(5);
        var completedAt = CreatedAt.AddMinutes(1);

        var attempt = PaymentAttempt.Rehydrate(
            AttemptId,
            OrderId,
            2,
            PaymentProvider.Mock,
            "RTR-abcdef012345-A2",
            "internal-order-2",
            "trx-2",
            PaymentAttemptStatus.Succeeded,
            LaunchTokenHash,
            TokenExpiresAt,
            launchedAt,
            completedAt,
            failureCode: null,
            CreatedAt);

        Assert.Multiple(() =>
        {
            Assert.That(attempt.Id, Is.EqualTo(AttemptId));
            Assert.That(attempt.PaymentOrderId, Is.EqualTo(OrderId));
            Assert.That(attempt.AttemptNumber, Is.EqualTo(2));
            Assert.That(attempt.Provider, Is.EqualTo(PaymentProvider.Mock));
            Assert.That(attempt.ProviderOrderRef, Is.EqualTo("RTR-abcdef012345-A2"));
            Assert.That(attempt.ProviderInternalOrderId, Is.EqualTo("internal-order-2"));
            Assert.That(attempt.ProviderTransactionRef, Is.EqualTo("trx-2"));
            Assert.That(attempt.Status, Is.EqualTo(PaymentAttemptStatus.Succeeded));
            Assert.That(attempt.LaunchTokenHash, Is.EqualTo(LaunchTokenHash));
            Assert.That(attempt.LaunchTokenExpiresAtUtc, Is.EqualTo(TokenExpiresAt));
            Assert.That(attempt.LaunchedAtUtc, Is.EqualTo(launchedAt));
            Assert.That(attempt.CompletedAtUtc, Is.EqualTo(completedAt));
            Assert.That(attempt.FailureCode, Is.Null);
            Assert.That(attempt.CreatedAtUtc, Is.EqualTo(CreatedAt));
        });
    }

    [Test]
    public void Rehydrate_AllowsNullLaunchTokenColumns_ForCompletedAttempt()
    {
        var completedAt = CreatedAt.AddMinutes(1);

        var attempt = PaymentAttempt.Rehydrate(
            AttemptId,
            OrderId,
            1,
            PaymentProvider.SepayGateway,
            "RTR-abcdef012345-A1",
            providerInternalOrderId: null,
            providerTransactionRef: null,
            PaymentAttemptStatus.Expired,
            launchTokenHash: null,
            launchTokenExpiresAtUtc: null,
            launchedAtUtc: null,
            completedAt,
            "EXPIRED",
            CreatedAt);

        Assert.Multiple(() =>
        {
            Assert.That(attempt.LaunchTokenHash, Is.Null);
            Assert.That(attempt.LaunchTokenExpiresAtUtc, Is.Null);
            Assert.That(attempt.LaunchedAtUtc, Is.Null);
            Assert.That(attempt.CompletedAtUtc, Is.EqualTo(completedAt));
            Assert.That(attempt.FailureCode, Is.EqualTo("EXPIRED"));
        });
    }

    [Test]
    public void Rehydrate_MismatchedProviderOrderRef_ThrowsValidationFailed()
    {
        AssertValidationFailed(() => PaymentAttempt.Rehydrate(
            AttemptId,
            OrderId,
            1,
            PaymentProvider.SepayGateway,
            "RTR-abcdef012345-A2",
            providerInternalOrderId: null,
            providerTransactionRef: null,
            PaymentAttemptStatus.Initiated,
            LaunchTokenHash,
            TokenExpiresAt,
            launchedAtUtc: null,
            completedAtUtc: null,
            failureCode: null,
            CreatedAt));
    }

    [Test]
    public void Rehydrate_InvalidFields_ThrowValidationFailed()
    {
        AssertValidationFailed(() => PaymentAttempt.Rehydrate(
            "invalid",
            OrderId,
            1,
            PaymentProvider.SepayGateway,
            "RTR-abcdef012345-A1",
            providerInternalOrderId: null,
            providerTransactionRef: null,
            PaymentAttemptStatus.Initiated,
            LaunchTokenHash,
            TokenExpiresAt,
            launchedAtUtc: null,
            completedAtUtc: null,
            failureCode: null,
            CreatedAt));

        AssertValidationFailed(() => PaymentAttempt.Rehydrate(
            AttemptId,
            OrderId,
            1,
            PaymentProvider.SepayGateway,
            "RTR-abcdef012345-A1",
            providerInternalOrderId: null,
            providerTransactionRef: null,
            (PaymentAttemptStatus)99,
            LaunchTokenHash,
            TokenExpiresAt,
            launchedAtUtc: null,
            completedAtUtc: null,
            failureCode: null,
            CreatedAt));

        AssertValidationFailed(() => PaymentAttempt.Rehydrate(
            AttemptId,
            OrderId,
            4,
            PaymentProvider.SepayGateway,
            "RTR-abcdef012345-A2",
            providerInternalOrderId: null,
            providerTransactionRef: null,
            PaymentAttemptStatus.Initiated,
            LaunchTokenHash,
            TokenExpiresAt,
            launchedAtUtc: null,
            completedAtUtc: null,
            failureCode: null,
            CreatedAt));

        AssertValidationFailed(() => PaymentAttempt.Rehydrate(
            AttemptId,
            OrderId,
            1,
            (PaymentProvider)99,
            "RTR-abcdef012345-A1",
            providerInternalOrderId: null,
            providerTransactionRef: null,
            PaymentAttemptStatus.Initiated,
            LaunchTokenHash,
            TokenExpiresAt,
            launchedAtUtc: null,
            completedAtUtc: null,
            failureCode: null,
            CreatedAt));

        AssertValidationFailed(() => PaymentAttempt.Rehydrate(
            AttemptId,
            OrderId,
            1,
            PaymentProvider.SepayGateway,
            "RTR-abcdef012345-A1",
            providerInternalOrderId: null,
            providerTransactionRef: null,
            PaymentAttemptStatus.Initiated,
            new string('z', 64),
            TokenExpiresAt,
            launchedAtUtc: null,
            completedAtUtc: null,
            failureCode: null,
            CreatedAt));

        AssertValidationFailed(() => PaymentAttempt.Rehydrate(
            AttemptId,
            OrderId,
            1,
            PaymentProvider.SepayGateway,
            providerOrderRef: null!,
            providerInternalOrderId: null,
            providerTransactionRef: null,
            PaymentAttemptStatus.Initiated,
            LaunchTokenHash,
            TokenExpiresAt,
            launchedAtUtc: null,
            completedAtUtc: null,
            failureCode: null,
            CreatedAt));
    }

    [Test]
    public void Rehydrate_NormalizesNullableTimestampsAndOptionalFields()
    {
        var unspecifiedLaunched = new DateTime(2026, 12, 16, 10, 0, 5, DateTimeKind.Unspecified);
        var unspecifiedCompleted = new DateTime(2026, 12, 16, 10, 1, 0, DateTimeKind.Unspecified);

        var attempt = PaymentAttempt.Rehydrate(
            AttemptId,
            OrderId,
            1,
            PaymentProvider.SepayGateway,
            "RTR-abcdef012345-A1",
            "  internal-1  ",
            "   ",
            PaymentAttemptStatus.Failed,
            LaunchTokenHash,
            TokenExpiresAt,
            unspecifiedLaunched,
            unspecifiedCompleted,
            "  PROVIDER_DECLINED  ",
            CreatedAt);

        Assert.Multiple(() =>
        {
            Assert.That(attempt.ProviderInternalOrderId, Is.EqualTo("internal-1"));
            Assert.That(attempt.ProviderTransactionRef, Is.Null);
            Assert.That(attempt.LaunchedAtUtc, Is.EqualTo(DateTime.SpecifyKind(unspecifiedLaunched, DateTimeKind.Utc)));
            Assert.That(attempt.LaunchedAtUtc!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(attempt.CompletedAtUtc, Is.EqualTo(DateTime.SpecifyKind(unspecifiedCompleted, DateTimeKind.Utc)));
            Assert.That(attempt.CompletedAtUtc!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(attempt.FailureCode, Is.EqualTo("PROVIDER_DECLINED"));
        });
    }

    [Test]
    public void StateMutationMethods_AreInternal_NotPublic()
    {
        var mutationMethodNames = new[] { "MarkLaunched", "MarkSucceeded", "MarkFailed", "MarkExpired" };

        Assert.Multiple(() =>
        {
            Assert.That(typeof(PaymentAttempt).GetConstructor(Type.EmptyTypes), Is.Null,
                "PaymentAttempt must not expose a public parameterless constructor.");
            foreach (var methodName in mutationMethodNames)
            {
                Assert.That(
                    typeof(PaymentAttempt).GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance),
                    Is.Null,
                    $"PaymentAttempt.{methodName} must stay internal so only PaymentOrder mutates attempts.");
                var internalMethod = typeof(PaymentAttempt).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance);
                Assert.That(internalMethod, Is.Not.Null, $"PaymentAttempt.{methodName} must exist.");
                Assert.That(internalMethod!.IsAssembly, Is.True, $"PaymentAttempt.{methodName} must be internal.");
            }
        });
    }
}
