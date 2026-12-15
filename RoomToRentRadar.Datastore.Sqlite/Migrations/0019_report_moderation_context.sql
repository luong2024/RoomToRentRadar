CREATE TABLE ListingReports_new (
    Id TEXT PRIMARY KEY NOT NULL,
    TargetType TEXT NOT NULL DEFAULT 'Listing' CHECK (TargetType IN ('Listing', 'User')),
    RoomId TEXT NULL REFERENCES Rooms(Id),
    TargetUserId TEXT NULL REFERENCES Users(Id),
    ReporterUserId TEXT NOT NULL REFERENCES Users(Id),
    Reason TEXT NOT NULL,
    Note TEXT NULL,
    Status TEXT NOT NULL CHECK (Status IN ('Open', 'Dismissed', 'ActionTaken')),
    ResolvedByUserId TEXT NULL REFERENCES Users(Id),
    EnforcementAction TEXT NULL CHECK (EnforcementAction IS NULL OR EnforcementAction IN ('SuspendListing', 'WarnUser', 'LockUser')),
    ResolutionNote TEXT NULL,
    ConversationId TEXT NULL REFERENCES Conversations(Id),
    CreatedAtUtc TEXT NOT NULL,
    ResolvedAtUtc TEXT NULL,
    Version INTEGER NOT NULL DEFAULT 1,
    CHECK (
        (TargetType = 'Listing' AND RoomId IS NOT NULL AND TargetUserId IS NULL) OR
        (TargetType = 'User' AND TargetUserId IS NOT NULL AND RoomId IS NULL)
    ),
    CHECK (ConversationId IS NULL OR TargetType = 'User'),
    CHECK (EnforcementAction IS NULL OR Status = 'ActionTaken')
);

INSERT INTO ListingReports_new (
    Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Note, Status,
    ResolvedByUserId, EnforcementAction, ResolutionNote, ConversationId, CreatedAtUtc, ResolvedAtUtc, Version
)
SELECT
    Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Note, Status,
    ResolvedByUserId, NULL, ResolutionNote, NULL, CreatedAtUtc, ResolvedAtUtc, Version
FROM ListingReports;

DROP TABLE ListingReports;
ALTER TABLE ListingReports_new RENAME TO ListingReports;

CREATE UNIQUE INDEX UX_ListingReports_Open_Room_Reporter
    ON ListingReports(RoomId, ReporterUserId)
    WHERE Status = 'Open' AND TargetType = 'Listing';

CREATE UNIQUE INDEX UX_ListingReports_Open_User_Reporter
    ON ListingReports(TargetUserId, ReporterUserId)
    WHERE Status = 'Open' AND TargetType = 'User';

CREATE INDEX IX_ListingReports_Status_CreatedAt
    ON ListingReports(Status, CreatedAtUtc);

CREATE INDEX IX_ListingReports_TargetType_Status_CreatedAt
    ON ListingReports(TargetType, Status, CreatedAtUtc);

CREATE INDEX IX_ListingReports_Reason_Status_CreatedAt
    ON ListingReports(Reason, Status, CreatedAtUtc);

CREATE INDEX IX_ListingReports_Room_Status_Reason
    ON ListingReports(RoomId, Status, Reason)
    WHERE RoomId IS NOT NULL;

CREATE INDEX IX_ListingReports_TargetUser_Status_Reason
    ON ListingReports(TargetUserId, Status, Reason)
    WHERE TargetUserId IS NOT NULL;

CREATE INDEX IX_ListingReports_Reporter_CreatedAt
    ON ListingReports(ReporterUserId, CreatedAtUtc DESC, Id DESC);

CREATE INDEX IX_ListingReports_ConversationId
    ON ListingReports(ConversationId)
    WHERE ConversationId IS NOT NULL;
