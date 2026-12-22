-- T15.2 / US15 (ADR-016, erd §4.24-4.26): payment orders, attempts and append-only webhook evidence.
CREATE TABLE IF NOT EXISTS PaymentOrders (
    Id TEXT NOT NULL PRIMARY KEY,
    PayerUserId TEXT NOT NULL,
    RoomId TEXT NOT NULL,
    PurposeType TEXT NOT NULL CHECK (PurposeType IN ('RoomDeposit')),
    AmountVnd INTEGER NOT NULL CHECK (AmountVnd > 0),
    Currency TEXT NOT NULL CHECK (Currency IN ('VND')),
    Provider TEXT NOT NULL CHECK (Provider IN ('SepayGateway', 'Mock')),
    Status TEXT NOT NULL CHECK (Status IN ('Created', 'Pending', 'Succeeded', 'Failed', 'Cancelled', 'Expired', 'RequiresReview', 'ResolvedOffline')),
    IdempotencyKey TEXT NOT NULL,
    RequestFingerprint TEXT NOT NULL,
    AttemptCount INTEGER NOT NULL DEFAULT 1 CHECK (AttemptCount BETWEEN 1 AND 3),
    ExpiresAtUtc TEXT NOT NULL,
    SucceededAtUtc TEXT NULL,
    CancelledAtUtc TEXT NULL,
    ExpiredAtUtc TEXT NULL,
    FailedAtUtc TEXT NULL,
    ReviewReasonCode TEXT NULL CHECK (ReviewReasonCode IS NULL OR ReviewReasonCode IN ('AmountMismatch', 'CurrencyMismatch', 'LatePayment', 'RoomUnavailable', 'TransactionVoid', 'UnmatchedReference', 'ContradictoryEvidence')),
    ReviewedByUserId TEXT NULL,
    ReviewedAtUtc TEXT NULL,
    ReviewResolutionNote TEXT NULL,
    CreatedAtUtc TEXT NOT NULL,
    UpdatedAtUtc TEXT NOT NULL,
    Version INTEGER NOT NULL DEFAULT 1,
    FOREIGN KEY (PayerUserId) REFERENCES Users(Id) ON DELETE RESTRICT,
    FOREIGN KEY (RoomId) REFERENCES Rooms(Id) ON DELETE RESTRICT,
    FOREIGN KEY (ReviewedByUserId) REFERENCES Users(Id) ON DELETE RESTRICT
);

CREATE UNIQUE INDEX IF NOT EXISTS UX_PaymentOrders_ActiveRoomHold
    ON PaymentOrders (RoomId)
    WHERE Status IN ('Created', 'Pending');

CREATE UNIQUE INDEX IF NOT EXISTS UX_PaymentOrders_ActivePayerHold
    ON PaymentOrders (PayerUserId)
    WHERE Status IN ('Created', 'Pending');

CREATE UNIQUE INDEX IF NOT EXISTS UX_PaymentOrders_Payer_IdempotencyKey
    ON PaymentOrders (PayerUserId, IdempotencyKey);

CREATE INDEX IF NOT EXISTS IX_PaymentOrders_PayerUserId_CreatedAtUtc
    ON PaymentOrders (PayerUserId, CreatedAtUtc DESC, Id DESC);

CREATE INDEX IF NOT EXISTS IX_PaymentOrders_RoomId_Status
    ON PaymentOrders (RoomId, Status);

CREATE INDEX IF NOT EXISTS IX_PaymentOrders_Status_ExpiresAtUtc
    ON PaymentOrders (Status, ExpiresAtUtc);

CREATE TABLE IF NOT EXISTS PaymentAttempts (
    Id TEXT NOT NULL PRIMARY KEY,
    PaymentOrderId TEXT NOT NULL,
    AttemptNumber INTEGER NOT NULL CHECK (AttemptNumber BETWEEN 1 AND 3),
    Provider TEXT NOT NULL CHECK (Provider IN ('SepayGateway', 'Mock')),
    ProviderOrderRef TEXT NOT NULL,
    ProviderInternalOrderId TEXT NULL,
    ProviderTransactionRef TEXT NULL,
    Status TEXT NOT NULL CHECK (Status IN ('Initiated', 'Launched', 'Succeeded', 'Failed', 'Expired')),
    LaunchTokenHash TEXT NULL,
    LaunchTokenExpiresAtUtc TEXT NULL,
    LaunchedAtUtc TEXT NULL,
    CompletedAtUtc TEXT NULL,
    FailureCode TEXT NULL,
    CreatedAtUtc TEXT NOT NULL,
    FOREIGN KEY (PaymentOrderId) REFERENCES PaymentOrders(Id) ON DELETE RESTRICT
);

CREATE UNIQUE INDEX IF NOT EXISTS UX_PaymentAttempts_Order_Attempt
    ON PaymentAttempts (PaymentOrderId, AttemptNumber);

CREATE UNIQUE INDEX IF NOT EXISTS UX_PaymentAttempts_Provider_OrderRef
    ON PaymentAttempts (Provider, ProviderOrderRef);

CREATE UNIQUE INDEX IF NOT EXISTS UX_PaymentAttempts_Provider_TransactionRef
    ON PaymentAttempts (Provider, ProviderTransactionRef)
    WHERE ProviderTransactionRef IS NOT NULL;

CREATE UNIQUE INDEX IF NOT EXISTS UX_PaymentAttempts_LaunchTokenHash
    ON PaymentAttempts (LaunchTokenHash);

CREATE TABLE IF NOT EXISTS PaymentWebhookEvents (
    Id TEXT NOT NULL PRIMARY KEY,
    Provider TEXT NOT NULL CHECK (Provider IN ('SepayGateway', 'Mock')),
    ProviderEventKey TEXT NULL,
    PayloadSha256 TEXT NOT NULL,
    PaymentOrderId TEXT NULL,
    PaymentAttemptId TEXT NULL,
    AuthenticationResult TEXT NOT NULL CHECK (AuthenticationResult IN ('Accepted', 'Rejected')),
    ProcessingStatus TEXT NOT NULL CHECK (ProcessingStatus IN ('Received', 'Applied', 'DuplicateIgnored', 'NeedsReview', 'RejectedAuth', 'UnmatchedOrder')),
    ProviderNotificationType TEXT NULL,
    ProviderOrderInvoiceNumber TEXT NULL,
    ProviderTransactionRef TEXT NULL,
    ProviderOrderStatus TEXT NULL,
    ProviderTransactionStatus TEXT NULL,
    ReportedAmountRaw TEXT NULL,
    ReportedCurrency TEXT NULL,
    NoteCode TEXT NULL,
    ReceivedAtUtc TEXT NOT NULL,
    ProcessedAtUtc TEXT NULL,
    FOREIGN KEY (PaymentOrderId) REFERENCES PaymentOrders(Id) ON DELETE RESTRICT,
    FOREIGN KEY (PaymentAttemptId) REFERENCES PaymentAttempts(Id) ON DELETE RESTRICT
);

CREATE UNIQUE INDEX IF NOT EXISTS UX_PaymentWebhookEvents_Provider_EventKey
    ON PaymentWebhookEvents (Provider, ProviderEventKey)
    WHERE AuthenticationResult = 'Accepted';

CREATE INDEX IF NOT EXISTS IX_PaymentWebhookEvents_PaymentOrderId_ReceivedAtUtc
    ON PaymentWebhookEvents (PaymentOrderId, ReceivedAtUtc);

CREATE INDEX IF NOT EXISTS IX_PaymentWebhookEvents_ProcessingStatus_ReceivedAtUtc
    ON PaymentWebhookEvents (ProcessingStatus, ReceivedAtUtc);
