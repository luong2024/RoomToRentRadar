-- T13.7 (BR-AUTH-08): record server-validated Terms of Service & Privacy Policy acceptance on registration.
ALTER TABLE Users ADD COLUMN TermsAcceptedAtUtc TEXT;
ALTER TABLE Users ADD COLUMN TermsVersion TEXT;
