-- T18.1 / erd 4.14: extend ListingReports to support reporting both Listings and Users (US18, UC-19, UC-26, UC-42, BR-RPT-01..08).
-- SqliteMigrator runs each migration with foreign_keys = OFF and verifies PRAGMA foreign_key_check before commit.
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
    ResolutionNote TEXT NULL,
    CreatedAtUtc TEXT NOT NULL,
    ResolvedAtUtc TEXT NULL,
    Version INTEGER NOT NULL DEFAULT 1,
    CHECK (
        (TargetType = 'Listing' AND RoomId IS NOT NULL AND TargetUserId IS NULL) OR
        (TargetType = 'User' AND TargetUserId IS NOT NULL AND RoomId IS NULL)
    )
);

INSERT INTO ListingReports_new (
    Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Note, Status,
    ResolvedByUserId, ResolutionNote, CreatedAtUtc, ResolvedAtUtc, Version
)
SELECT
    Id, 'Listing', RoomId, NULL, ReporterUserId, Reason, Note, Status,
    ResolvedByUserId, ResolutionNote, CreatedAtUtc, ResolvedAtUtc, Version
FROM ListingReports;

DROP TABLE ListingReports;
ALTER TABLE ListingReports_new RENAME TO ListingReports;

-- BR-RPT-02: at most one Open report per (RoomId, ReporterUserId) for Listing reports.
CREATE UNIQUE INDEX UX_ListingReports_Open_Room_Reporter
    ON ListingReports(RoomId, ReporterUserId)
    WHERE Status = 'Open' AND TargetType = 'Listing';

-- BR-RPT-02 / US18 AC2: at most one Open report per (TargetUserId, ReporterUserId) for User reports.
CREATE UNIQUE INDEX UX_ListingReports_Open_User_Reporter
    ON ListingReports(TargetUserId, ReporterUserId)
    WHERE Status = 'Open' AND TargetType = 'User';

CREATE INDEX IX_ListingReports_Status_CreatedAt
    ON ListingReports(Status, CreatedAtUtc);

CREATE INDEX IX_ListingReports_TargetType_Status_CreatedAt
    ON ListingReports(TargetType, Status, CreatedAtUtc);

CREATE INDEX IX_ListingReports_Room_Status_Reason
    ON ListingReports(RoomId, Status, Reason)
    WHERE RoomId IS NOT NULL;

CREATE INDEX IX_ListingReports_TargetUser_Status_Reason
    ON ListingReports(TargetUserId, Status, Reason)
    WHERE TargetUserId IS NOT NULL;

CREATE INDEX IX_ListingReports_Reporter_CreatedAt
    ON ListingReports(ReporterUserId, CreatedAtUtc DESC, Id DESC);
