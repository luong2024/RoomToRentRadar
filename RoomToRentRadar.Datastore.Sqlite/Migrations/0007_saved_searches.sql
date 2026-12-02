-- T07.1 / erd 4.10-4.11: saved searches and alert delivery logs (idempotency + 3/day quota).
CREATE TABLE SavedSearches (
    Id TEXT PRIMARY KEY NOT NULL,
    UserId TEXT NOT NULL REFERENCES Users(Id) ON DELETE CASCADE,
    Name TEXT NOT NULL,
    CampusId TEXT NOT NULL REFERENCES Campuses(Id),
    MinRentVnd INTEGER NULL,
    MaxRentVnd INTEGER NULL,
    MinAreaM2 REAL NULL,
    MaxAreaM2 REAL NULL,
    RoomTypes TEXT NULL,
    MaxDistanceKm REAL NULL,
    SortBy TEXT NOT NULL,
    PolygonJson TEXT NULL,
    BboxMinLat REAL NULL,
    BboxMaxLat REAL NULL,
    BboxMinLng REAL NULL,
    BboxMaxLng REAL NULL,
    AlertState TEXT NOT NULL,
    CreatedAtUtc TEXT NOT NULL,
    UpdatedAtUtc TEXT NOT NULL,
    Version INTEGER NOT NULL DEFAULT 1,
    UNIQUE (UserId, Name)
);

CREATE INDEX IX_SavedSearches_AlertState ON SavedSearches(AlertState);

CREATE TABLE SavedSearchAlertLogs (
    SavedSearchId TEXT NOT NULL REFERENCES SavedSearches(Id) ON DELETE CASCADE,
    RoomId TEXT NOT NULL REFERENCES Rooms(Id) ON DELETE CASCADE,
    WasPushed INTEGER NOT NULL,
    LocalDate TEXT NOT NULL,
    CreatedAtUtc TEXT NOT NULL,
    PRIMARY KEY (SavedSearchId, RoomId)
);

CREATE INDEX IX_SavedSearchAlertLogs_DailyCap ON SavedSearchAlertLogs(SavedSearchId, LocalDate, WasPushed);
