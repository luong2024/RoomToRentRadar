-- T19.1 (BR-ADM-01..03): Landlord verification lifecycle and Admin manual account lock.
ALTER TABLE Users ADD COLUMN LandlordVerificationStatus TEXT
    CHECK (LandlordVerificationStatus IS NULL OR LandlordVerificationStatus IN ('Pending', 'Approved', 'Rejected'));
ALTER TABLE Users ADD COLUMN LandlordRejectionReason TEXT;
ALTER TABLE Users ADD COLUMN IsLockedByAdmin INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Users ADD COLUMN AdminLockReason TEXT;
ALTER TABLE Users ADD COLUMN AdminLockedAtUtc TEXT;

UPDATE Users
SET LandlordVerificationStatus = CASE WHEN IsVerified = 1 THEN 'Approved' ELSE 'Pending' END
WHERE Role = 'Landlord' AND LandlordVerificationStatus IS NULL;

CREATE INDEX IX_Users_LandlordVerificationStatus
    ON Users (LandlordVerificationStatus, CreatedAtUtc)
    WHERE Role = 'Landlord';
