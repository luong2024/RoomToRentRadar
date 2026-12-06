namespace RoomToRentRadar.Application.UseCases;

public sealed class RoomDetailsQueryValidator
{
    public void Validate(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            throw new ArgumentException("Mã phòng không được để trống.", nameof(roomId));
        }

    }
}
