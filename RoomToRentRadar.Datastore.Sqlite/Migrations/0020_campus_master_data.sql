-- T21.1 / erd 4.1: extend Campuses for Admin master-data editing & optimistic concurrency (US21 AC2, BR-ADM-06, ADR-012).
ALTER TABLE Campuses ADD COLUMN Address TEXT NULL;
ALTER TABLE Campuses ADD COLUMN IsCoordinatesVerified INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Campuses ADD COLUMN UpdatedAtUtc TEXT NULL;
ALTER TABLE Campuses ADD COLUMN Version INTEGER NOT NULL DEFAULT 1;
