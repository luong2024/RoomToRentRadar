namespace RoomToRentRadar.Data;

internal static class RoomPublicationSchema
{
    public const string Create = """
        CREATE TABLE IF NOT EXISTS RoomPublicationDetails (
            RoomId INTEGER PRIMARY KEY,
            Electricity TEXT NOT NULL DEFAULT '',
            Water TEXT NOT NULL DEFAULT '',
            ModerationNote TEXT NOT NULL DEFAULT '',
            LastRequestId TEXT NOT NULL DEFAULT '',
            FOREIGN KEY (RoomId) REFERENCES RoomListing(Id)
        );
        """;
}
