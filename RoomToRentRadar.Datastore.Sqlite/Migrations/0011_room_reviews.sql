-- T16.1: student room ratings and reviews (US16 AC1-AC4).
CREATE TABLE RoomReviews (
    Id TEXT PRIMARY KEY NOT NULL,
    RoomId TEXT NOT NULL,
    StudentId TEXT NOT NULL,
    Rating INTEGER NOT NULL CHECK (Rating BETWEEN 1 AND 5),
    Comment TEXT NULL CHECK (Comment IS NULL OR length(Comment) <= 500),
    CreatedAtUtc TEXT NOT NULL,
    UpdatedAtUtc TEXT NOT NULL,
    Version INTEGER NOT NULL DEFAULT 1,
    UNIQUE (RoomId, StudentId),
    FOREIGN KEY (RoomId) REFERENCES Rooms(Id) ON DELETE CASCADE,
    FOREIGN KEY (StudentId) REFERENCES Users(Id) ON DELETE CASCADE
);

CREATE INDEX IX_RoomReviews_RoomId_CreatedAtUtc
    ON RoomReviews(RoomId, CreatedAtUtc DESC, Id DESC);

CREATE INDEX IX_RoomReviews_StudentId
    ON RoomReviews(StudentId);
