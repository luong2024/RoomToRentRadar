CREATE TABLE IF NOT EXISTS AssistantConversations (
    Id TEXT NOT NULL PRIMARY KEY,
    UserId TEXT NOT NULL,
    Title TEXT NOT NULL CHECK (length(Title) <= 120),
    CreatedAtUtc TEXT NOT NULL,
    UpdatedAtUtc TEXT NOT NULL,
    Version INTEGER NOT NULL DEFAULT 1,
    FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS IX_AssistantConversations_UserId_UpdatedAtUtc
    ON AssistantConversations (UserId, UpdatedAtUtc DESC);

CREATE TABLE IF NOT EXISTS AssistantPendingActions (
    Id TEXT NOT NULL PRIMARY KEY,
    ConversationId TEXT NOT NULL,
    UserId TEXT NOT NULL,
    EffectiveRole TEXT NOT NULL CHECK (EffectiveRole IN ('Student', 'Landlord', 'Admin')),
    ToolName TEXT NOT NULL,
    ArgumentsJson TEXT NOT NULL,
    PreviewTitle TEXT NOT NULL,
    PreviewSummary TEXT NOT NULL,
    ChangesJson TEXT NOT NULL,
    TargetEntityId TEXT NOT NULL,
    TargetConcurrencyToken TEXT NULL,
    Status TEXT NOT NULL CHECK (Status IN ('Pending', 'Confirmed', 'Cancelled', 'Expired')),
    ExpiresAtUtc TEXT NOT NULL,
    ResolvedAtUtc TEXT NULL,
    CreatedAtUtc TEXT NOT NULL,
    Version INTEGER NOT NULL DEFAULT 1,
    FOREIGN KEY (ConversationId) REFERENCES AssistantConversations(Id) ON DELETE CASCADE,
    FOREIGN KEY (UserId) REFERENCES Users(Id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS IX_AssistantPendingActions_UserId_Status_ExpiresAtUtc
    ON AssistantPendingActions (UserId, Status, ExpiresAtUtc);

CREATE INDEX IF NOT EXISTS IX_AssistantPendingActions_ConversationId
    ON AssistantPendingActions (ConversationId);

CREATE TABLE IF NOT EXISTS AssistantMessages (
    Id TEXT NOT NULL PRIMARY KEY,
    ConversationId TEXT NOT NULL,
    Sender TEXT NOT NULL CHECK (Sender IN ('User', 'Assistant')),
    Content TEXT NOT NULL CHECK (length(Content) <= 4000),
    ClientActionsJson TEXT NULL,
    PendingActionId TEXT NULL,
    CreatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (ConversationId) REFERENCES AssistantConversations(Id) ON DELETE CASCADE,
    FOREIGN KEY (PendingActionId) REFERENCES AssistantPendingActions(Id) ON DELETE SET NULL
);

CREATE INDEX IF NOT EXISTS IX_AssistantMessages_ConversationId_CreatedAtUtc
    ON AssistantMessages (ConversationId, CreatedAtUtc ASC, Id ASC);
