-- T13.10 (BR-AUTH-09): email verification OTP support for Local accounts.
-- Existing, Google, and seeded accounts default to IsEmailVerified = 1; new Local accounts start at 0.
ALTER TABLE Users ADD COLUMN IsEmailVerified INTEGER NOT NULL DEFAULT 1;
ALTER TABLE Users ADD COLUMN EmailVerifiedAtUtc TEXT;

CREATE TABLE EmailVerificationCodes (
    Id TEXT PRIMARY KEY,
    UserId TEXT NOT NULL REFERENCES Users(Id) ON DELETE CASCADE,
    CodeHash TEXT NOT NULL,
    AttemptCount INTEGER NOT NULL DEFAULT 0,
    CreatedAtUtc TEXT NOT NULL,
    ExpiresAtUtc TEXT NOT NULL,
    UsedAtUtc TEXT,
    RevokedAtUtc TEXT,
    Version INTEGER NOT NULL DEFAULT 1
);

CREATE INDEX IX_EmailVerificationCodes_UserId_CreatedAtUtc
    ON EmailVerificationCodes (UserId, CreatedAtUtc DESC);

CREATE INDEX IX_EmailVerificationCodes_ExpiresAtUtc
    ON EmailVerificationCodes (ExpiresAtUtc);
