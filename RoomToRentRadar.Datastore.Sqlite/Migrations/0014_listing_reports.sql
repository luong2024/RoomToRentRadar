-- T12.1 / erd 4.14: listing moderation reports (US12, UC-15, UC-42, BR-RPT-01..05).
CREATE TABLE ListingReports (
    Id TEXT PRIMARY KEY NOT NULL,
    RoomId TEXT NOT NULL REFERENCES Rooms(Id),
    ReporterUserId TEXT NOT NULL REFERENCES Users(Id),
    Reason TEXT NOT NULL,
    Note TEXT NULL,
    Status TEXT NOT NULL,
    ResolvedByUserId TEXT NULL REFERENCES Users(Id),
    ResolutionNote TEXT NULL,
    CreatedAtUtc TEXT NOT NULL,
    ResolvedAtUtc TEXT NULL,
    Version INTEGER NOT NULL DEFAULT 1
);

-- BR-RPT-02: one Open report per (RoomId, ReporterUserId).
CREATE UNIQUE INDEX UX_ListingReports_Open_Room_Reporter
    ON ListingReports(RoomId, ReporterUserId)
    WHERE Status = 'Open';

CREATE INDEX IX_ListingReports_Status_CreatedAt
    ON ListingReports(Status, CreatedAtUtc);

CREATE INDEX IX_ListingReports_Room_Status_Reason
    ON ListingReports(RoomId, Status, Reason);

CREATE INDEX IX_ListingReports_Reporter_CreatedAt
    ON ListingReports(ReporterUserId, CreatedAtUtc);
