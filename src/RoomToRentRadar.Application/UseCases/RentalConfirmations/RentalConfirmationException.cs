namespace RoomToRentRadar.Application.UseCases.RentalConfirmations;

public sealed class RentalConfirmationException(int status, string code, string? field = null) : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public string? Field { get; } = field;
}
