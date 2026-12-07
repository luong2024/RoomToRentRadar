-- T06.1 / erd 4.9: user favourites (US06 AC1-AC3, BR-FAV-01..04).
CREATE TABLE Favourites (
    UserId TEXT NOT NULL,
    RoomId TEXT NOT NULL,
    CreatedAtUtc TEXT NOT NULL,
    PRIMARY KEY (UserId, RoomId),
    FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE,
    FOREIGN KEY (RoomId) REFERENCES Rooms(Id)
);

CREATE INDEX IX_Favourites_UserId_CreatedAtUtc ON Favourites(UserId, CreatedAtUtc DESC);
