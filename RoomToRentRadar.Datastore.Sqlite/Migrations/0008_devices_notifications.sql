-- T07.2 / erd 4.12-4.13: push device registrations and in-app notification inbox.
CREATE TABLE DeviceRegistrations (
    InstallationId TEXT PRIMARY KEY NOT NULL,
    UserId TEXT NOT NULL REFERENCES Users(Id) ON DELETE CASCADE,
    PushToken TEXT NOT NULL,
    Platform TEXT NOT NULL CHECK (Platform IN ('Android', 'iOS')),
    CreatedAtUtc TEXT NOT NULL,
    LastSeenAtUtc TEXT NOT NULL
);

CREATE INDEX IX_DeviceRegistrations_UserId ON DeviceRegistrations(UserId);

CREATE TABLE Notifications (
    Id TEXT PRIMARY KEY NOT NULL,
    UserId TEXT NOT NULL REFERENCES Users(Id) ON DELETE CASCADE,
    Type TEXT NOT NULL,
    Title TEXT NOT NULL,
    Body TEXT NOT NULL,
    TargetType TEXT NULL,
    TargetId TEXT NULL,
    IsRead INTEGER NOT NULL DEFAULT 0,
    CreatedAtUtc TEXT NOT NULL
);

CREATE INDEX IX_Notifications_UserId_CreatedAtUtc ON Notifications(UserId, CreatedAtUtc DESC);
