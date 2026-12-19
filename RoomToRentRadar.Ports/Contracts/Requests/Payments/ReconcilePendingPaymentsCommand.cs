namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>Input of the 60-second payment reconciliation sweep (BR-PAY-13; no HTTP route).</summary>
public sealed record ReconcilePendingPaymentsCommand;
