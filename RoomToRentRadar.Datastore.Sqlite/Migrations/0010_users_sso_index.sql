-- T13.6 (BR-AUTH-04): partial index on Users.SsoSubjectId so Google subject lookup avoids full-table scans.
CREATE INDEX IF NOT EXISTS IX_Users_SsoSubjectId
    ON Users(SsoSubjectId)
    WHERE SsoSubjectId IS NOT NULL;
