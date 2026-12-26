using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Application.Payments;

internal sealed record WebhookEvidence(
    SepayIpnRequest Payload,
    string NotificationType,
    string EventKey,
    string PayloadSha256,
    DateTime Now);

internal sealed record OrderCorrelation(
    PaymentOrder? Order,
    PaymentAttempt? MatchedAttempt,
    string TxRef,
    bool HasConflict);

internal sealed record ReconciliationLookup(
    PaymentAttempt Attempt,
    PaymentProviderOrderLookupResult Lookup);

internal sealed record ReconciliationDecision(
    ReconciliationLookup? Decisive,
    PaymentReviewReasonCode? ForcedReviewReason);
