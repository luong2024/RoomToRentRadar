-- T13.10 (BR-AUTH-09 Rev 2): deferred Local account creation via temporary PendingEmailRegistrations.
-- No Users row is created until the 6-digit email OTP is confirmed.
ALTER TABLE Users ADD COLUMN EmailVerifiedAtUtc TEXT;

CREATE TABLE PendingEmailRegistrations (
    Id TEXT PRIMARY KEY,
    Email TEXT NOT NULL,
    NormalizedEmail TEXT NOT NULL,
    FullName TEXT NOT NULL,
    PasswordHash TEXT NOT NULL,
    Role TEXT NOT NULL CHECK (Role IN ('Student', 'Landlord')),
    PhoneNumber TEXT,
    StudentCode TEXT,
    PreferredLanguage TEXT NOT NULL DEFAULT 'en' CHECK (PreferredLanguage IN ('en', 'vi')),
    TermsVersion TEXT NOT NULL,
    TermsAcceptedAtUtc TEXT NOT NULL,
    CodeHash TEXT NOT NULL,
    AttemptCount INTEGER NOT NULL DEFAULT 0,
    CreatedAtUtc TEXT NOT NULL,
    ExpiresAtUtc TEXT NOT NULL,
    CompletedAtUtc TEXT,
    RevokedAtUtc TEXT,
    Version INTEGER NOT NULL DEFAULT 1
);

CREATE INDEX IX_PendingEmailRegistrations_NormalizedEmail_CreatedAtUtc
    ON PendingEmailRegistrations (NormalizedEmail, CreatedAtUtc DESC);

CREATE INDEX IX_PendingEmailRegistrations_ExpiresAtUtc
    ON PendingEmailRegistrations (ExpiresAtUtc);
