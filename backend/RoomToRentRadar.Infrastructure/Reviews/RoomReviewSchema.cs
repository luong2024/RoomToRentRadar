namespace RoomToRentRadar.Infrastructure.Reviews;

internal static class RoomReviewSchema
{
    internal const string Create = """
        CREATE TABLE IF NOT EXISTS RoomReview (
            RoomId INTEGER NOT NULL,
            UserId INTEGER NOT NULL,
            Stars INTEGER NOT NULL CHECK (Stars BETWEEN 1 AND 5),
            UpdatedAt TEXT NOT NULL,
            PRIMARY KEY (RoomId, UserId)
        );
        CREATE TABLE IF NOT EXISTS RoomReviewComment (
            RoomId INTEGER NOT NULL,
            UserId INTEGER NOT NULL,
            Comment TEXT NOT NULL,
            PRIMARY KEY (RoomId, UserId)
        );
        """;
}
