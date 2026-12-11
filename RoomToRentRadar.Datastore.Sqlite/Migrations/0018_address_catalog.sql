-- T08.8 (BR-ADDR-01..04): Vietnam 2-level administrative catalog effective 2025-07-01.
-- AddressProvinces -> AddressWards -> optional AddressHamlets/Streets, then Rooms catalog columns.
-- Foreign keys are disabled by SqliteMigrator while this script runs; existing Rooms rows get NULL.

CREATE TABLE AddressProvinces (
    Id TEXT PRIMARY KEY NOT NULL,
    NameVi TEXT NOT NULL,
    ShortNameVi TEXT NOT NULL,
    UnitType TEXT NOT NULL,
    IsActive INTEGER NOT NULL,
    IsListingSupported INTEGER NOT NULL,
    SortOrder INTEGER NOT NULL
);

CREATE INDEX IX_AddressProvinces_Active_Sort
    ON AddressProvinces(IsActive, IsListingSupported DESC, SortOrder, Id);

CREATE TABLE AddressWards (
    Id TEXT PRIMARY KEY NOT NULL,
    ProvinceId TEXT NOT NULL REFERENCES AddressProvinces(Id),
    NameVi TEXT NOT NULL,
    UnitType TEXT NOT NULL,
    IsActive INTEGER NOT NULL,
    SortOrder INTEGER NOT NULL
);

CREATE INDEX IX_AddressWards_ProvinceId_Active_Sort
    ON AddressWards(ProvinceId, IsActive, SortOrder, Id);

CREATE TABLE AddressHamlets (
    Id TEXT PRIMARY KEY NOT NULL,
    WardId TEXT NOT NULL REFERENCES AddressWards(Id),
    NameVi TEXT NOT NULL,
    Kind TEXT NOT NULL,
    IsActive INTEGER NOT NULL,
    SortOrder INTEGER NOT NULL
);

CREATE INDEX IX_AddressHamlets_WardId_Active_Sort
    ON AddressHamlets(WardId, IsActive, SortOrder, Id);

ALTER TABLE Rooms ADD COLUMN ProvinceId TEXT NULL REFERENCES AddressProvinces(Id);
ALTER TABLE Rooms ADD COLUMN WardId TEXT NULL REFERENCES AddressWards(Id);
ALTER TABLE Rooms ADD COLUMN HamletId TEXT NULL REFERENCES AddressHamlets(Id);
ALTER TABLE Rooms ADD COLUMN StreetName TEXT NULL;

CREATE INDEX IX_Rooms_ProvinceId_WardId
    ON Rooms(ProvinceId, WardId);
