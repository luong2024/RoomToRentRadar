-- T14.1 / erd 4.16-4.18: in-app chat conversations, participant read state, and messages (US14, BR-CHT-01..07).
CREATE TABLE Conversations (
    Id TEXT PRIMARY KEY NOT NULL,
    RoomId TEXT NOT NULL REFERENCES Rooms(Id),
    StudentId TEXT NOT NULL REFERENCES Users(Id),
    LandlordId TEXT NOT NULL REFERENCES Users(Id),
    CreatedAtUtc TEXT NOT NULL,
    LastMessageAtUtc TEXT NULL,
    LastMessagePreview TEXT NULL,
    UNIQUE (RoomId, StudentId)
);

CREATE INDEX IX_Conversations_StudentId_LastMessageAtUtc ON Conversations(StudentId, LastMessageAtUtc DESC);
CREATE INDEX IX_Conversations_LandlordId_LastMessageAtUtc ON Conversations(LandlordId, LastMessageAtUtc DESC);

CREATE TABLE ConversationParticipants (
    ConversationId TEXT NOT NULL REFERENCES Conversations(Id) ON DELETE CASCADE,
    UserId TEXT NOT NULL REFERENCES Users(Id),
    LastReadAtUtc TEXT NULL,
    PRIMARY KEY (ConversationId, UserId)
);

CREATE TABLE Messages (
    Id TEXT PRIMARY KEY NOT NULL,
    ConversationId TEXT NOT NULL REFERENCES Conversations(Id) ON DELETE CASCADE,
    SenderId TEXT NOT NULL REFERENCES Users(Id),
    ClientMessageId TEXT NOT NULL,
    Body TEXT NOT NULL,
    SentAtUtc TEXT NOT NULL,
    UNIQUE (SenderId, ClientMessageId)
);

CREATE INDEX IX_Messages_ConversationId_SentAtUtc ON Messages(ConversationId, SentAtUtc DESC);
