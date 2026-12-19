using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// T00.6: versioned SQLite migrations tracked via PRAGMA user_version.
/// </summary>
[TestFixture]
public class SqliteMigratorTests
{
    private static readonly string[] BaselineTableNames =
    [
        "AddressHamlets", "AddressProvinces", "AddressWards",
        "AssistantConversations", "AssistantMessages", "AssistantPendingActions",
        "AuditLogs", "Campuses", "ConversationParticipants", "Conversations", "DeviceRegistrations", "Favourites",
        "HouseRuleVersions", "ListingReports", "Messages", "Notifications",
        "PaymentAttempts", "PaymentOrders", "PaymentWebhookEvents",
        "PendingEmailRegistrations", "RoomAmenities", "RoomPhotos", "RoomReviews",
        "RoomSafetyFeatures", "Rooms", "SavedSearchAlertLogs", "SavedSearches",
        "TravelTimeEstimates", "UserRefreshTokens", "Users"
    ];

    private static readonly string[] BaselineIndexNames =
    [
        "IX_AddressHamlets_WardId_Active_Sort", "IX_AddressProvinces_Active_Sort",
        "IX_AddressWards_ProvinceId_Active_Sort",
        "IX_AssistantConversations_UserId_UpdatedAtUtc",
        "IX_AssistantMessages_ConversationId_CreatedAtUtc",
        "IX_AssistantPendingActions_ConversationId",
        "IX_AssistantPendingActions_UserId_Status_ExpiresAtUtc",
        "IX_AuditLogs_Action", "IX_AuditLogs_TimestampUtc", "IX_AuditLogs_UserId",
        "IX_Conversations_LandlordId_LastMessageAtUtc", "IX_Conversations_StudentId_LastMessageAtUtc",
        "IX_DeviceRegistrations_UserId",
        "IX_Favourites_UserId_CreatedAtUtc",
        "IX_ListingReports_Reporter_CreatedAt", "IX_ListingReports_Room_Status_Reason",
        "IX_ListingReports_Status_CreatedAt", "IX_ListingReports_TargetType_Status_CreatedAt",
        "IX_ListingReports_TargetUser_Status_Reason",
        "IX_Messages_ConversationId_SentAtUtc",
        "IX_Notifications_UserId_CreatedAtUtc",
        "IX_PaymentOrders_PayerUserId_CreatedAtUtc",
        "IX_PaymentOrders_RoomId_Status",
        "IX_PaymentOrders_Status_ExpiresAtUtc",
        "IX_PaymentWebhookEvents_PaymentOrderId_ReceivedAtUtc",
        "IX_PaymentWebhookEvents_ProcessingStatus_ReceivedAtUtc",
        "IX_PendingEmailRegistrations_ExpiresAtUtc", "IX_PendingEmailRegistrations_NormalizedEmail_CreatedAtUtc",
        "IX_RoomPhotos_RoomId_SortOrder", "IX_RoomPhotos_UploadedByUserId_AttachedAtUtc",
        "IX_RoomReviews_RoomId_CreatedAtUtc", "IX_RoomReviews_StudentId",
        "IX_Rooms_LandlordId", "IX_Rooms_NeedsReReview", "IX_Rooms_ProvinceId_WardId", "IX_Rooms_Status_Lat_Lng",
        "IX_Rooms_Status_PublishedAtUtc", "IX_Rooms_Status_Rent",
        "IX_SavedSearchAlertLogs_DailyCap", "IX_SavedSearches_AlertState",
        "IX_TravelTimeEstimates_ComputedAtUtc",
        "IX_UserRefreshTokens_UserId", "IX_Users_LandlordVerificationStatus", "IX_Users_NormalizedEmail", "IX_Users_SsoSubjectId",
        "UX_ListingReports_Open_Room_Reporter", "UX_ListingReports_Open_User_Reporter",
        "UX_PaymentAttempts_LaunchTokenHash",
        "UX_PaymentAttempts_Order_Attempt",
        "UX_PaymentAttempts_Provider_OrderRef",
        "UX_PaymentAttempts_Provider_TransactionRef",
        "UX_PaymentOrders_ActivePayerHold",
        "UX_PaymentOrders_ActiveRoomHold",
        "UX_PaymentOrders_Payer_IdempotencyKey",
        "UX_PaymentWebhookEvents_Provider_EventKey",
        "IX_ListingReports_Reason_Status_CreatedAt", "IX_ListingReports_ConversationId"
    ];

    private static readonly string[] RoomColumnNames =
    [
        "Id", "LandlordId", "Title", "Description", "RoomType", "MonthlyRentVnd", "DepositVnd", "AreaM2",
        "MaxOccupants", "Furnishing", "AvailableFrom", "AddressLine", "Ward", "District", "Latitude", "Longitude",
        "ProvinceId", "WardId", "HamletId", "StreetName",
        "ElectricityPriceVndPerKwh", "WaterPriceVnd", "WaterPriceUnit", "InternetFeeVnd", "ParkingFeeVnd",
        "OtherFeesNote", "Status", "StatusReason", "NeedsReReview", "IsSafetyVerified", "VerifiedAtUtc",
        "VerifiedByUserId", "PublishedAtUtc", "LastUpdatedAtUtc", "CreatedAtUtc", "Version"
    ];

    /// <summary>ERD §4.8 RoomPhotos columns (14) including the nullable attach bookkeeping columns.</summary>
    private static readonly string[] RoomPhotoColumnNames =
    [
        "Id", "RoomId", "UploadedByUserId", "Kind", "ContentType", "SizeBytes", "Width", "Height",
        "OriginalPath", "MediumPath", "ThumbPath", "SortOrder", "CreatedAtUtc", "AttachedAtUtc"
    ];

    private static readonly string[] PaymentOrderColumnNames =
    [
        "Id", "PayerUserId", "RoomId", "PurposeType", "AmountVnd", "Currency", "Provider", "Status",
        "IdempotencyKey", "RequestFingerprint", "AttemptCount", "ExpiresAtUtc", "SucceededAtUtc",
        "CancelledAtUtc", "ExpiredAtUtc", "FailedAtUtc", "ReviewReasonCode", "ReviewedByUserId",
        "ReviewedAtUtc", "ReviewResolutionNote", "CreatedAtUtc", "UpdatedAtUtc", "Version"
    ];

    private static readonly string[] PaymentAttemptColumnNames =
    [
        "Id", "PaymentOrderId", "AttemptNumber", "Provider", "ProviderOrderRef", "ProviderInternalOrderId",
        "ProviderTransactionRef", "Status", "LaunchTokenHash", "LaunchTokenExpiresAtUtc", "LaunchedAtUtc",
        "CompletedAtUtc", "FailureCode", "CreatedAtUtc"
    ];

    private static readonly string[] PaymentWebhookEventColumnNames =
    [
        "Id", "Provider", "ProviderEventKey", "PayloadSha256", "PaymentOrderId", "PaymentAttemptId",
        "AuthenticationResult", "ProcessingStatus", "ProviderNotificationType", "ProviderOrderInvoiceNumber",
        "ProviderTransactionRef", "ProviderOrderStatus", "ProviderTransactionStatus", "ReportedAmountRaw",
        "ReportedCurrency", "NoteCode", "ReceivedAtUtc", "ProcessedAtUtc"
    ];

    [OneTimeSetUp]
    public void InitializeSqliteProvider() => SQLitePCL.Batteries_V2.Init();

    [Test]
    public void Migrate_FreshDatabase_CreatesBaselineSchema()
    {
        using var connection = OpenMemoryConnection();

        var applied = SqliteMigrator.Migrate(connection);

        Assert.Multiple(() =>
        {
            Assert.That(applied, Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22 }));
            Assert.That(ReadColumns(connection, "ListingReports"), Does.Contain("TargetType"));
            Assert.That(ReadColumns(connection, "ListingReports"), Does.Contain("TargetUserId"));
            Assert.That(ReadColumns(connection, "ListingReports"), Does.Contain("EnforcementAction"));
            Assert.That(ReadColumns(connection, "ListingReports"), Does.Contain("ConversationId"));
            Assert.That(ReadColumns(connection, "Users"), Does.Contain("TermsAcceptedAtUtc"));
            Assert.That(ReadColumns(connection, "Users"), Does.Contain("TermsVersion"));
            Assert.That(ReadColumns(connection, "Users"), Does.Contain("LandlordVerificationStatus"));
            Assert.That(ReadColumns(connection, "Users"), Does.Contain("LandlordRejectionReason"));
            Assert.That(ReadColumns(connection, "Users"), Does.Contain("IsLockedByAdmin"));
            Assert.That(ReadColumns(connection, "Users"), Does.Contain("AdminLockReason"));
            Assert.That(ReadColumns(connection, "Users"), Does.Contain("AdminLockedAtUtc"));
            Assert.That(ReadColumns(connection, "Users"), Does.Contain("EmailVerifiedAtUtc"));
            Assert.That(ReadNames(connection, "table"), Is.EquivalentTo(BaselineTableNames));
            Assert.That(ReadNames(connection, "index"), Is.EquivalentTo(BaselineIndexNames));
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM pragma_foreign_key_check;"), Is.Zero,
                "Sau migrate mới, toàn bộ khoá ngoại phải hợp lệ.");

            var columns = ReadRoomColumns(connection);
            Assert.That(columns, Has.Count.EqualTo(36));
            Assert.That(columns, Is.EquivalentTo(RoomColumnNames));
            Assert.That(columns, Does.Not.Contain("ConcurrencyToken"),
                "ConcurrencyToken là Version.ToString() (ERD §1) — không được lưu thành cột riêng.");
            Assert.That(ReadUserVersion(connection), Is.EqualTo(LatestVersion));
        });
    }

    [Test]
    public void Migrate_FreshDatabase_CreatesEveryErd48RoomPhotosColumn()
    {
        using var connection = OpenMemoryConnection();
        SqliteMigrator.Migrate(connection);

        var columns = ReadColumns(connection, "RoomPhotos");

        Assert.Multiple(() =>
        {
            Assert.That(columns, Has.Count.EqualTo(14));
            Assert.That(columns, Is.EquivalentTo(RoomPhotoColumnNames));
            Assert.That(columns, Does.Not.Contain("Version"),
                "RoomPhoto là entity không có Version (ERD §3) — attach dùng conditional UPDATE.");
        });
    }

    [Test]
    public void Migrate_FreshDatabase_RoomChildrenTablesHaveTheirErdColumns()
    {
        using var connection = OpenMemoryConnection();
        SqliteMigrator.Migrate(connection);

        Assert.Multiple(() =>
        {
            Assert.That(ReadColumns(connection, "RoomAmenities"), Is.EquivalentTo(new[] { "RoomId", "AmenityCode" }));
            Assert.That(ReadColumns(connection, "RoomSafetyFeatures"),
                Is.EquivalentTo(new[] { "RoomId", "FeatureCode", "IsConfirmed" }));
            Assert.That(ReadColumns(connection, "HouseRuleVersions"), Is.EquivalentTo(new[]
            {
                "Id", "RoomId", "VersionNumber", "QuietHoursStart", "QuietHoursEnd", "CurfewTime",
                "GuestPolicy", "GuestPolicyNote", "CookingPolicy", "ParkingAvailable", "ParkingRules",
                "PetsAllowed", "SmokingAllowed", "OtherRules", "CreatedByUserId", "CreatedAtUtc"
            }));
            Assert.That(ReadColumns(connection, "TravelTimeEstimates"), Is.EquivalentTo(new[]
            {
                "RoomId", "CampusId", "Mode", "DistanceMeters", "DurationSeconds", "Source", "ComputedAtUtc"
            }));
        });
    }

    [Test]
    public void Migrate_FreshDatabase_CreatesPaymentTablesAndIndexes()
    {
        using var connection = OpenMemoryConnection();

        SqliteMigrator.Migrate(connection);

        Assert.Multiple(() =>
        {
            Assert.That(ReadColumns(connection, "PaymentOrders"), Is.EquivalentTo(PaymentOrderColumnNames));
            Assert.That(ReadColumns(connection, "PaymentAttempts"), Is.EquivalentTo(PaymentAttemptColumnNames));
            Assert.That(ReadColumns(connection, "PaymentWebhookEvents"), Is.EquivalentTo(PaymentWebhookEventColumnNames));
            Assert.That(ReadNames(connection, "index"), Is.SupersetOf(new[]
            {
                "UX_PaymentOrders_ActiveRoomHold",
                "UX_PaymentOrders_ActivePayerHold",
                "UX_PaymentOrders_Payer_IdempotencyKey",
                "IX_PaymentOrders_PayerUserId_CreatedAtUtc",
                "IX_PaymentOrders_RoomId_Status",
                "IX_PaymentOrders_Status_ExpiresAtUtc",
                "UX_PaymentAttempts_Order_Attempt",
                "UX_PaymentAttempts_Provider_OrderRef",
                "UX_PaymentAttempts_Provider_TransactionRef",
                "UX_PaymentAttempts_LaunchTokenHash",
                "UX_PaymentWebhookEvents_Provider_EventKey",
                "IX_PaymentWebhookEvents_PaymentOrderId_ReceivedAtUtc",
                "IX_PaymentWebhookEvents_ProcessingStatus_ReceivedAtUtc"
            }));
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM pragma_foreign_key_check;"), Is.Zero,
                "Sau migrate mới, toàn bộ khoá ngoại của bảng thanh toán phải hợp lệ.");
        });
    }

    [Test]
    public void Migrate_AlreadyMigratedDatabase_AppliesNothing()
    {
        using var connection = OpenMemoryConnection();
        SqliteMigrator.Migrate(connection);

        var applied = SqliteMigrator.Migrate(connection);

        Assert.Multiple(() =>
        {
            Assert.That(applied, Is.Empty);
            Assert.That(ReadUserVersion(connection), Is.EqualTo(LatestVersion));
        });
    }

    [Test]
    public void Migrate_NewerScriptAvailable_AppliesOnlyNewerScript()
    {
        using var connection = OpenMemoryConnection();
        SqliteMigrator.Migrate(connection);
        var nextVersion = LatestVersion + 1;
        var scripts = SqliteMigrator.LoadEmbedded()
            .Append(new SqliteMigrator.MigrationScript(nextVersion, $"Migrations/{nextVersion:D4}_fake.sql",
                "CREATE TABLE FakeTwo (Id TEXT PRIMARY KEY NOT NULL);"))
            .ToList();

        var applied = SqliteMigrator.Migrate(connection, scripts);

        Assert.Multiple(() =>
        {
            Assert.That(applied, Is.EqualTo(new[] { nextVersion }));
            Assert.That(ReadNames(connection, "table"), Does.Contain("FakeTwo"));
            Assert.That(ReadUserVersion(connection), Is.EqualTo(nextVersion));
        });
    }

    [Test]
    public void Migrate_OutOfOrderScripts_AppliesInAscendingOrder()
    {
        using var connection = OpenMemoryConnection();
        var scripts = new[]
        {
            new SqliteMigrator.MigrationScript(3, "Migrations/0003_third.sql",
                "CREATE TABLE Third (Id TEXT PRIMARY KEY NOT NULL);"),
            new SqliteMigrator.MigrationScript(1, "Migrations/0001_first.sql",
                "CREATE TABLE First (Id TEXT PRIMARY KEY NOT NULL, Name TEXT NOT NULL);"),
            // Depends on script 0001: fails if the list order were used instead of the version order.
            new SqliteMigrator.MigrationScript(2, "Migrations/0002_second.sql",
                "CREATE INDEX IX_First_Name ON First(Name);")
        };

        var applied = SqliteMigrator.Migrate(connection, scripts);

        Assert.Multiple(() =>
        {
            Assert.That(applied, Is.EqualTo(new[] { 1, 2, 3 }));
            Assert.That(ReadNames(connection, "index"), Does.Contain("IX_First_Name"));
            Assert.That(ReadUserVersion(connection), Is.EqualTo(3));
        });
    }

    [Test]
    public void Migrate_FailingScript_RollsBackSchemaAndVersion()
    {
        using var connection = OpenMemoryConnection();
        SqliteMigrator.Migrate(connection);
        var nextVersion = LatestVersion + 1;
        var scripts = SqliteMigrator.LoadEmbedded()
            .Append(new SqliteMigrator.MigrationScript(nextVersion, $"Migrations/{nextVersion:D4}_broken.sql",
                "CREATE TABLE ShouldNotExist (Id TEXT PRIMARY KEY NOT NULL); INSERT INTO MissingTable (Id) VALUES ('x');"))
            .ToList();

        var exception = Assert.Throws<InvalidOperationException>(() => SqliteMigrator.Migrate(connection, scripts));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.Message, Does.Contain(nextVersion.ToString("D4", CultureInfo.InvariantCulture)));
            Assert.That(ReadUserVersion(connection), Is.EqualTo(LatestVersion));
            Assert.That(ReadNames(connection, "table"), Does.Not.Contain("ShouldNotExist"));
        });
    }

    [Test]
    public void Migrate_DuplicateScriptVersions_Throws()
    {
        using var connection = OpenMemoryConnection();
        var scripts = new[]
        {
            new SqliteMigrator.MigrationScript(1, "Migrations/0001_a.sql",
                "CREATE TABLE A (Id TEXT PRIMARY KEY NOT NULL);"),
            new SqliteMigrator.MigrationScript(1, "Migrations/0001_b.sql",
                "CREATE TABLE B (Id TEXT PRIMARY KEY NOT NULL);")
        };

        Assert.Throws<InvalidOperationException>(() => SqliteMigrator.Migrate(connection, scripts));

        Assert.That(ReadUserVersion(connection), Is.EqualTo(0));
    }

    [Test]
    public void Migrate_PreVersionedDatabaseWithTables_Throws()
    {
        using var connection = OpenMemoryConnection();
        Execute(connection, "CREATE TABLE Legacy (Id TEXT PRIMARY KEY NOT NULL);");

        var exception = Assert.Throws<InvalidOperationException>(() => SqliteMigrator.Migrate(connection));

        Assert.That(exception!.Message, Does.Contain("roomtorentradar.db"),
            "Message must tell the developer to delete the local roomtorentradar.db once.");
    }

    [Test]
    public void Migrate_DatabaseNewerThanKnownScripts_Throws()
    {
        using var connection = OpenMemoryConnection();
        Execute(connection, "PRAGMA user_version = 99;");

        Assert.Throws<InvalidOperationException>(() => SqliteMigrator.Migrate(connection));
    }

    [Test]
    public void LoadEmbedded_WithEmbeddedBaseline_ReturnsUniqueAscendingVersions()
    {
        var scripts = SqliteMigrator.LoadEmbedded();

        Assert.Multiple(() =>
        {
            Assert.That(scripts, Is.Not.Empty);
            Assert.That(scripts[0].Version, Is.EqualTo(1));
            Assert.That(scripts[0].Name, Is.EqualTo("Migrations/0001_baseline.sql"));
            Assert.That(scripts.Select(script => script.Version), Is.Ordered.Ascending);
            Assert.That(scripts.Select(script => script.Version), Is.Unique);
            Assert.That(scripts[0].Sql, Does.Contain("CREATE TABLE Rooms"));
            Assert.That(scripts[0].Sql, Does.Not.Contain("IF NOT EXISTS"));
        });
    }

    [Test]
    public void Migrate_ExistingUsersAndRefreshTokens_PreservedWithDefaultsApplied()
    {
        using var connection = OpenMemoryConnection();
        MigrateToVersionOne(connection);
        InsertIctuCampus(connection);
        InsertVersionOneUser(connection, "user-old");
        Execute(connection, """
            INSERT INTO UserRefreshTokens (TokenHash, UserId, JwtId, CreatedAtUtc, ExpiresAtUtc)
            VALUES ('hash-old', 'user-old', 'jti-old', '2026-11-15T08:00:00.0000000Z', '2026-11-22T08:00:00.0000000Z');
            """);
        Assert.That(ReadScalarLong(connection, "PRAGMA foreign_keys;"), Is.EqualTo(1));

        var applied = SqliteMigrator.Migrate(connection);

        Assert.Multiple(() =>
        {
            Assert.That(applied, Is.EqualTo(new[] { 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22 }));
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM Users WHERE Id = 'user-old' AND TermsAcceptedAtUtc IS NULL AND TermsVersion IS NULL;"), Is.EqualTo(1));
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM Users;"), Is.EqualTo(1));
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM UserRefreshTokens;"), Is.EqualTo(1));
            Assert.That(ReadScalarText(connection, "SELECT SelectedCampusId FROM Users WHERE Id = 'user-old';"), Is.EqualTo("ICTU"));
            Assert.That(ReadScalarText(connection, "SELECT PreferredLanguage FROM Users WHERE Id = 'user-old';"), Is.EqualTo("en"));
            Assert.That(ReadScalarLong(connection, "SELECT Version FROM Users WHERE Id = 'user-old';"), Is.EqualTo(1));
            Assert.That(ReadUserVersion(connection), Is.EqualTo(LatestVersion));
        });
    }

    [Test]
    public void Migrate_UsersDelta_EnforcesCheckForeignKeyAndNotNull()
    {
        using var connection = OpenMemoryConnection();
        SqliteMigrator.Migrate(connection);
        InsertIctuCampus(connection);
        InsertVersionOneUser(connection, "user-delta");

        var check = Assert.Throws<SqliteException>(
            () => Execute(connection, "UPDATE Users SET PreferredLanguage = 'fr' WHERE Id = 'user-delta';"));
        Assert.That(check!.SqliteExtendedErrorCode, Is.EqualTo(275), "CHECK constraint on PreferredLanguage.");

        var foreignKey = Assert.Throws<SqliteException>(
            () => Execute(connection, "UPDATE Users SET SelectedCampusId = 'NOPE' WHERE Id = 'user-delta';"));
        Assert.That(foreignKey!.SqliteExtendedErrorCode, Is.EqualTo(787), "FK constraint on SelectedCampusId.");

        var campusNotNull = Assert.Throws<SqliteException>(
            () => Execute(connection, "UPDATE Users SET SelectedCampusId = NULL WHERE Id = 'user-delta';"));
        Assert.That(campusNotNull!.SqliteExtendedErrorCode, Is.EqualTo(1299), "NOT NULL constraint on SelectedCampusId.");

        var versionNotNull = Assert.Throws<SqliteException>(
            () => Execute(connection, "UPDATE Users SET Version = NULL WHERE Id = 'user-delta';"));
        Assert.That(versionNotNull!.SqliteExtendedErrorCode, Is.EqualTo(1299), "NOT NULL constraint on Version.");
    }

    [Test]
    public void Migrate_UsersDelta_InsertWithoutNewColumns_GetsDefaults()
    {
        using var connection = OpenMemoryConnection();
        SqliteMigrator.Migrate(connection);
        InsertIctuCampus(connection);

        InsertVersionOneUser(connection, "user-defaults");

        Assert.Multiple(() =>
        {
            Assert.That(ReadScalarText(connection, "SELECT SelectedCampusId FROM Users WHERE Id = 'user-defaults';"), Is.EqualTo("ICTU"));
            Assert.That(ReadScalarText(connection, "SELECT PreferredLanguage FROM Users WHERE Id = 'user-defaults';"), Is.EqualTo("en"));
            Assert.That(ReadScalarLong(connection, "SELECT Version FROM Users WHERE Id = 'user-defaults';"), Is.EqualTo(1));
        });
    }

    [Test]
    public void Migrate_ForeignKeysOnBeforeMigration_AreOnAfterwards()
    {
        using var connection = OpenMemoryConnection();
        Assert.That(ReadScalarLong(connection, "PRAGMA foreign_keys;"), Is.EqualTo(1));

        SqliteMigrator.Migrate(connection);

        Assert.That(ReadScalarLong(connection, "PRAGMA foreign_keys;"), Is.EqualTo(1));
    }

    [Test]
    public void Migrate_ForeignKeysOffBeforeMigration_StayOffAfterwards()
    {
        using var connection = OpenMemoryConnection();
        Execute(connection, "PRAGMA foreign_keys = OFF;");
        Assert.That(ReadScalarLong(connection, "PRAGMA foreign_keys;"), Is.EqualTo(0));

        SqliteMigrator.Migrate(connection);

        Assert.That(ReadScalarLong(connection, "PRAGMA foreign_keys;"), Is.EqualTo(0));
    }

    [Test]
    public void Migrate_ScriptLeavesForeignKeyViolation_RollsBackAndKeepsVersion()
    {
        using var connection = OpenMemoryConnection();
        MigrateToVersionOne(connection);
        var nextVersion = LatestVersion + 1;
        var scripts = SqliteMigrator.LoadEmbedded()
            .Append(new SqliteMigrator.MigrationScript(nextVersion, $"Migrations/{nextVersion:D4}_orphan.sql",
                "CREATE TABLE Parent (Id TEXT PRIMARY KEY NOT NULL); CREATE TABLE Child (Id TEXT PRIMARY KEY NOT NULL, ParentId TEXT NOT NULL REFERENCES Parent(Id)); INSERT INTO Child (Id, ParentId) VALUES ('c1', 'missing');"))
            .ToList();

        var exception = Assert.Throws<InvalidOperationException>(() => SqliteMigrator.Migrate(connection, scripts));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.Message, Does.Contain("foreign_key_check"));
            Assert.That(ReadUserVersion(connection), Is.EqualTo(LatestVersion));
            Assert.That(ReadNames(connection, "table"), Does.Not.Contain("Parent"));
            Assert.That(ReadNames(connection, "table"), Does.Not.Contain("Child"));
            Assert.That(ReadScalarLong(connection, "PRAGMA foreign_keys;"), Is.EqualTo(1));
        });
    }

    [Test]
    public void Migrate_UsersExistButCampusesEmpty_RollsBackWithForeignKeyMessage()
    {
        using var connection = OpenMemoryConnection();
        MigrateToVersionOne(connection);
        InsertVersionOneUser(connection, "user-no-campus");

        var exception = Assert.Throws<InvalidOperationException>(() => SqliteMigrator.Migrate(connection));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.Message, Does.Contain("0002"));
            Assert.That(exception.Message, Does.Contain("foreign_key_check"));
            Assert.That(ReadUserVersion(connection), Is.EqualTo(1));
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM pragma_table_info('Users') WHERE name = 'SelectedCampusId';"), Is.EqualTo(0));
        });
    }

    [Test]
    public void Migrate_FailingScript_StillRestoresForeignKeys()
    {
        using var connection = OpenMemoryConnection();
        Assert.That(ReadScalarLong(connection, "PRAGMA foreign_keys;"), Is.EqualTo(1));
        var nextVersion = LatestVersion + 1;
        var scripts = SqliteMigrator.LoadEmbedded()
            .Append(new SqliteMigrator.MigrationScript(nextVersion, $"Migrations/{nextVersion:D4}_broken_fk.sql",
                "INSERT INTO MissingTable (Id) VALUES ('x');"))
            .ToList();

        Assert.Throws<InvalidOperationException>(() => SqliteMigrator.Migrate(connection, scripts));

        Assert.That(ReadScalarLong(connection, "PRAGMA foreign_keys;"), Is.EqualTo(1));
    }

    [Test]
    public void Migrate_Version12To13_BackfillsLandlordVerificationStatusAndDefaultsLockColumns()
    {
        using var connection = OpenMemoryConnection();
        var upTo12 = SqliteMigrator.LoadEmbedded().Where(s => s.Version <= 12).ToList();
        SqliteMigrator.Migrate(connection, upTo12);
        InsertIctuCampus(connection);

        Execute(connection, """
            INSERT INTO Users (Id, Email, NormalizedEmail, FullName, Role, AuthProvider, PhoneNumber, IsVerified, FailedLoginCount, SelectedCampusId, PreferredLanguage, CreatedAtUtc, UpdatedAtUtc, Version)
            VALUES
                ('ll-pending', 'pending@example.com', 'pending@example.com', 'Pending Landlord', 'Landlord', 'Local', '0912345678', 0, 0, 'ICTU', 'en', '2026-11-15T08:00:00.0000000Z', '2026-11-15T08:00:00.0000000Z', 1),
                ('ll-approved', 'approved@example.com', 'approved@example.com', 'Approved Landlord', 'Landlord', 'Local', '0987654321', 1, 0, 'ICTU', 'en', '2026-11-15T08:00:00.0000000Z', '2026-11-15T08:00:00.0000000Z', 1),
                ('st-1', 'student@ictu.edu.vn', 'student@ictu.edu.vn', 'Student One', 'Student', 'Local', NULL, 1, 0, 'ICTU', 'en', '2026-11-15T08:00:00.0000000Z', '2026-11-15T08:00:00.0000000Z', 1);
            """);

        var applied = SqliteMigrator.Migrate(connection);

        Assert.Multiple(() =>
        {
            Assert.That(applied, Is.EqualTo(new[] { 13, 14, 15, 16, 17, 18, 19, 20, 21, 22 }));
            Assert.That(ReadScalarText(connection, "SELECT LandlordVerificationStatus FROM Users WHERE Id = 'll-pending';"), Is.EqualTo("Pending"));
            Assert.That(ReadScalarText(connection, "SELECT LandlordVerificationStatus FROM Users WHERE Id = 'll-approved';"), Is.EqualTo("Approved"));
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM Users WHERE Id = 'st-1' AND LandlordVerificationStatus IS NULL;"), Is.EqualTo(1));
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM Users WHERE IsLockedByAdmin = 0 AND AdminLockReason IS NULL AND AdminLockedAtUtc IS NULL;"), Is.EqualTo(3));
        });
    }

    [Test]
    public void Migrate_Version17_BackfillsLegacyQueueRowsWithoutTouchingPublishedRows()
    {
        using var connection = OpenMemoryConnection();
        var upTo15 = SqliteMigrator.LoadEmbedded().Where(script => script.Version <= 15).ToList();
        SqliteMigrator.Migrate(connection, upTo15);
        InsertIctuCampus(connection);
        InsertVersionOneUser(connection, "landlord-legacy");

        Execute(connection, """
            INSERT INTO Rooms (
                Id, LandlordId, Title, RoomType, MonthlyRentVnd, DepositVnd, AreaM2, AddressLine, Ward, District,
                Latitude, Longitude, Status, StatusReason, NeedsReReview, IsSafetyVerified, VerifiedAtUtc,
                VerifiedByUserId, PublishedAtUtc, LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES
                ('legacy-pending', 'landlord-legacy', 'Legacy pending', 'BoardingRoom', 1800000, 1800000, 20.0,
                 'So 1', 'Ward', 'District', 21.5851, 105.8066, 'PendingReview', NULL, 1, 0, NULL, NULL, NULL,
                 '2026-11-20T08:00:00.0000000Z', '2026-11-20T08:00:00.0000000Z', 3),
                ('legacy-rejected', 'landlord-legacy', 'Legacy rejected', 'BoardingRoom', 1800000, 1800000, 20.0,
                 'So 2', 'Ward', 'District', 21.5851, 105.8066, 'Rejected', 'Photos do not match.', 1, 0, NULL,
                 NULL, NULL, '2026-11-20T08:00:00.0000000Z', '2026-11-20T08:00:00.0000000Z', 2),
                ('published-available', 'landlord-legacy', 'Published available', 'BoardingRoom', 1800000, 1800000, 20.0,
                 'So 3', 'Ward', 'District', 21.5851, 105.8066, 'Available', NULL, 0, 0,
                 '2026-11-20T08:00:00.0000000Z', NULL, '2026-11-20T08:00:00.0000000Z',
                 '2026-11-20T08:00:00.0000000Z', '2026-11-20T08:00:00.0000000Z', 5),
                ('published-rented', 'landlord-legacy', 'Published rented', 'BoardingRoom', 1800000, 1800000, 20.0,
                 'So 4', 'Ward', 'District', 21.5851, 105.8066, 'Rented', NULL, 0, 0,
                 '2026-11-20T08:00:00.0000000Z', NULL, '2026-11-20T08:00:00.0000000Z',
                 '2026-11-20T08:00:00.0000000Z', '2026-11-20T08:00:00.0000000Z', 7);
            """);

        var upTo18 = SqliteMigrator.LoadEmbedded().Where(script => script.Version <= 18).ToList();
        var applied = SqliteMigrator.Migrate(connection, upTo18);

        Assert.Multiple(() =>
        {
            Assert.That(applied, Is.EqualTo(new[] { 16, 17, 18 }));
            Assert.That(ReadUserVersion(connection), Is.EqualTo(18));
            Assert.That(ReadScalarText(connection, "SELECT Status FROM Rooms WHERE Id = 'legacy-pending';"),
                Is.EqualTo("Unpublished"));
            Assert.That(ReadScalarLong(connection, "SELECT NeedsReReview FROM Rooms WHERE Id = 'legacy-pending';"),
                Is.Zero);
            Assert.That(ReadScalarLong(connection, "SELECT Version FROM Rooms WHERE Id = 'legacy-pending';"),
                Is.EqualTo(4), "The migration invalidates stale ETags on the rows it changes.");

            Assert.That(ReadScalarText(connection, "SELECT Status FROM Rooms WHERE Id = 'legacy-rejected';"),
                Is.EqualTo("Unpublished"));
            Assert.That(ReadScalarLong(connection, "SELECT NeedsReReview FROM Rooms WHERE Id = 'legacy-rejected';"),
                Is.Zero);
            Assert.That(ReadScalarText(connection, "SELECT StatusReason FROM Rooms WHERE Id = 'legacy-rejected';"),
                Is.EqualTo("Photos do not match."), "Legacy moderation data must not be deleted.");

            Assert.That(ReadScalarText(connection, "SELECT Status FROM Rooms WHERE Id = 'published-available';"),
                Is.EqualTo("Available"));
            Assert.That(ReadScalarText(connection, "SELECT PublishedAtUtc FROM Rooms WHERE Id = 'published-available';"),
                Is.EqualTo("2026-11-20T08:00:00.0000000Z"));
            Assert.That(ReadScalarLong(connection, "SELECT Version FROM Rooms WHERE Id = 'published-available';"),
                Is.EqualTo(5), "Already-published rows must be untouched.");

            Assert.That(ReadScalarText(connection, "SELECT Status FROM Rooms WHERE Id = 'published-rented';"),
                Is.EqualTo("Rented"));
            Assert.That(ReadScalarText(connection, "SELECT PublishedAtUtc FROM Rooms WHERE Id = 'published-rented';"),
                Is.EqualTo("2026-11-20T08:00:00.0000000Z"));
            Assert.That(ReadScalarLong(connection, "SELECT Version FROM Rooms WHERE Id = 'published-rented';"),
                Is.EqualTo(7));
        });
    }

    private static SqliteConnection OpenMemoryConnection()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        return connection;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static int ReadUserVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static List<string> ReadNames(SqliteConnection connection, string type)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = @type AND name NOT LIKE 'sqlite_%' ORDER BY name;";
        command.Parameters.AddWithValue("@type", type);

        var names = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    private static List<string> ReadRoomColumns(SqliteConnection connection) => ReadColumns(connection, "Rooms");

    private static List<string> ReadColumns(SqliteConnection connection, string tableName)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(" + tableName + ");";

        var columns = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            columns.Add(reader.GetString(1));
        }

        return columns;
    }

    private static int LatestVersion => SqliteMigrator.LoadEmbedded().Max(script => script.Version);

    private static void MigrateToVersionOne(SqliteConnection connection) =>
        SqliteMigrator.Migrate(connection, SqliteMigrator.LoadEmbedded().Where(script => script.Version <= 1).ToList());

    private static long ReadScalarLong(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static string ReadScalarText(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (string)command.ExecuteScalar()!;
    }

    private static void InsertIctuCampus(SqliteConnection connection) =>
        Execute(connection, """
            INSERT INTO Campuses (Id, Name, ShortName, Latitude, Longitude, IsDefault, SortOrder)
            VALUES ('ICTU', 'Trường Đại học Công nghệ Thông tin và Truyền thông', 'ICTU', 21.5851, 105.8066, 1, 1);
            """);

    private static void InsertVersionOneUser(SqliteConnection connection, string id)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Users (Id, Email, NormalizedEmail, FullName, Role, AuthProvider, IsVerified, FailedLoginCount, CreatedAtUtc, UpdatedAtUtc)
            VALUES (@id, @email, @normalizedEmail, 'Test User', 'Student', 'Local', 0, 0, '2026-11-15T08:00:00.0000000Z', '2026-11-15T08:00:00.0000000Z');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@email", id + "@example.com");
        command.Parameters.AddWithValue("@normalizedEmail", id.ToUpperInvariant() + "@EXAMPLE.COM");
        command.ExecuteNonQuery();
    }

    [Test]
    public void Migrate_FromVersion15WithExistingListingReports_ToVersion16_PreservesRowsAndEnforcesConstraints()
    {
        using var connection = OpenMemoryConnection();
        var scriptsUpTo15 = SqliteMigrator.LoadEmbedded().Where(s => s.Version <= 15).ToList();
        SqliteMigrator.Migrate(connection, scriptsUpTo15);

        InsertIctuCampus(connection);
        InsertVersionOneUser(connection, "landlord-1");
        InsertVersionOneUser(connection, "student-1");
        Execute(connection, """
            INSERT INTO Rooms (
                Id, LandlordId, Title, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                AddressLine, Ward, District, Latitude, Longitude,
                Status, NeedsReReview, Version, CreatedAtUtc, LastUpdatedAtUtc
            ) VALUES (
                'room-1', 'landlord-1', 'Room 1', 'BoardingRoom', 2000000, 2000000, 20.0,
                '12 Z115', 'Quyet Thang', 'TP. Thai Nguyen', 21.5851, 105.8066,
                'Available', 0, 1, '2026-12-08T01:00:00.0000000Z', '2026-12-08T01:00:00.0000000Z'
            );
            INSERT INTO ListingReports (
                Id, RoomId, ReporterUserId, Reason, Note, Status, CreatedAtUtc, Version
            ) VALUES (
                'rpt-legacy', 'room-1', 'student-1', 'Scam', 'Legacy report', 'Open', '2026-12-08T01:00:00.0000000Z', 1
            );
            """);

        var scriptsUpTo16 = SqliteMigrator.LoadEmbedded().Where(s => s.Version <= 16).ToList();
        var applied = SqliteMigrator.Migrate(connection, scriptsUpTo16);

        Assert.Multiple(() =>
        {
            Assert.That(applied, Is.EqualTo(new[] { 16 }));
            Assert.That(ReadUserVersion(connection), Is.EqualTo(16));
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM pragma_foreign_key_check;"), Is.Zero);
            Assert.That(ReadScalarText(connection, "SELECT TargetType FROM ListingReports WHERE Id = 'rpt-legacy';"), Is.EqualTo("Listing"));
            Assert.That(ReadScalarText(connection, "SELECT RoomId FROM ListingReports WHERE Id = 'rpt-legacy';"), Is.EqualTo("room-1"));
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM ListingReports WHERE Id = 'rpt-legacy' AND TargetUserId IS NULL;"), Is.EqualTo(1));
        });

        // CHECK constraint rejects a User report that also specifies RoomId.
        Assert.Throws<SqliteException>(() => Execute(connection, """
            INSERT INTO ListingReports (
                Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Status, CreatedAtUtc, Version
            ) VALUES (
                'rpt-bad', 'User', 'room-1', 'landlord-1', 'student-1', 'Harassment', 'Open', '2026-12-08T02:00:00.0000000Z', 1
            );
            """));
    }
}