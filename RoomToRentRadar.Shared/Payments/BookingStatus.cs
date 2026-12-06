using System.Text.Json.Serialization;

namespace RoomToRentRadar.Shared.Payments;

public enum BookingStatus
{
    [JsonStringEnumMemberName("pending_payment")]
    PendingPayment,

    [JsonStringEnumMemberName("deposited")]
    Deposited,

    [JsonStringEnumMemberName("cancelled")]
    Cancelled,

    [JsonStringEnumMemberName("expired")]
    Expired
}
