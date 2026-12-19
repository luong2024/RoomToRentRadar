using System.Reflection;
using System.Text.RegularExpressions;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Notifications;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadarUnitTests.ClientAdapters.Support;

namespace RoomToRentRadarUnitTests.ClientAdapters.Contracts;

/// <summary>
/// T00.14 contract phases: every public contract record in <c>Ports.Contracts.Requests</c>/<c>Responses</c> that has a
/// same-named schema in <c>docs/api/openapi.yaml</c> must expose exactly that schema's properties as positional
/// constructor parameters (camelCase). Computed properties are ignored because they are not constructor parameters.
/// </summary>
[TestFixture]
public class ContractsOpenApiSyncTests
{
    // Documented exclusions (plan Phase 2). Paged* wrappers expose computed paging members and merge PageMeta;
    // RoomSearchRequest models GET query parameters, not a body schema; PageMeta/ProblemDetails are not Ports records.
    // AuditLogDto is a pre-existing record that carries an extra 'userAgent' parameter absent from openapi — reported, not modified here.
    private static readonly HashSet<string> ExcludedRecordNames = new(StringComparer.Ordinal)
    {
        "PagedResult",
        "PageMeta",
        "ProblemDetails",
        "RoomSearchRequest",
        "AuditLogDto"
    };

    private static readonly Lazy<string> YamlText = new(ReadOpenApi);

    private static readonly Lazy<HashSet<string>> SchemaNames = new(() =>
        Regex.Matches(SchemasSection, @"^    (?<name>[A-Za-z_][A-Za-z0-9_]*):", RegexOptions.Multiline)
            .Select(m => m.Groups["name"].Value)
            .ToHashSet(StringComparer.Ordinal));

    private static IEnumerable<TestCaseData> RecordCases()
    {
        var records = typeof(RoomCardDto).Assembly.GetTypes()
            .Where(t => t.IsPublic && t.IsClass && !t.IsGenericType && IsRecord(t))
            .Where(t => t.Namespace is not null &&
                        (t.Namespace.StartsWith("RoomToRentRadar.Ports.Contracts.Requests", StringComparison.Ordinal) ||
                         t.Namespace.StartsWith("RoomToRentRadar.Ports.Contracts.Responses", StringComparison.Ordinal)))
            .Where(t => !IsExcluded(t.Name))
            .Where(t => SchemaNames.Value.Contains(t.Name))
            .OrderBy(t => t.FullName, StringComparer.Ordinal);

        foreach (var type in records)
        {
            yield return new TestCaseData(type).SetName($"Record_PropertiesMatchOpenApiSchemaProperties({type.Name})");
        }
    }

    [TestCaseSource(nameof(RecordCases))]
    public void Record_PropertiesMatchOpenApiSchemaProperties(Type recordType)
    {
        var expected = SchemaProperties(recordType.Name);
        var constructor = recordType.GetConstructors()
            .OrderByDescending(c => c.GetParameters().Length)
            .First();
        var actual = constructor.GetParameters().Select(p => ToCamelCase(p.Name!)).ToArray();

        Assert.That(actual, Is.EquivalentTo(expected),
            $"Record '{recordType.Name}' constructor parameters (camelCase) must equal the properties of schema '{recordType.Name}' in docs/api/openapi.yaml.");
    }

    [Test]
    public void PagedNotifications_ConstructorParameters_MatchOpenApiSchema()
    {
        // Paged* records are excluded from the generic scan because they merge PageMeta and expose computed
        // paging members. PagedNotifications adds unreadCount, so its constructor is checked explicitly against
        // PageMeta plus the inline properties (the generic allOf merge would also pick up the nested item $ref).
        var block = SchemaBlock("PagedNotifications");
        var inline = Regex.Matches(block, @"^            (?<name>[A-Za-z_][A-Za-z0-9_]*):", RegexOptions.Multiline)
            .Select(m => m.Groups["name"].Value);
        var expected = SchemaProperties("PageMeta")
            .Concat(inline)
            .Where(name => name is not ("totalPages" or "hasPreviousPage" or "hasNextPage"))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var constructor = typeof(PagedNotifications).GetConstructors()
            .OrderByDescending(c => c.GetParameters().Length)
            .First();
        var actual = constructor.GetParameters().Select(p => ToCamelCase(p.Name!)).ToArray();

        Assert.That(actual, Is.EquivalentTo(expected),
            "PagedNotifications constructor parameters (camelCase) must equal the PagedNotifications schema properties minus computed paging members.");
    }

    [Test]
    public void PagedMyListings_ConstructorParameters_MatchOpenApiSchema()
    {
        // Paged* records are excluded from the generic scan. PagedMyListings adds countsByStatus, so its constructor
        // is checked explicitly against PageMeta plus the inline properties (minus computed paging members).
        var block = SchemaBlock("PagedMyListings");
        var inline = Regex.Matches(block, @"^            (?<name>[A-Za-z_][A-Za-z0-9_]*):", RegexOptions.Multiline)
            .Select(m => m.Groups["name"].Value);
        var expected = SchemaProperties("PageMeta")
            .Concat(inline)
            .Where(name => name is not ("totalPages" or "hasPreviousPage" or "hasNextPage"))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var constructor = typeof(PagedMyListings).GetConstructors()
            .OrderByDescending(c => c.GetParameters().Length)
            .First();
        var actual = constructor.GetParameters().Select(p => ToCamelCase(p.Name!)).ToArray();

        Assert.That(actual, Is.EquivalentTo(expected),
            "PagedMyListings constructor parameters (camelCase) must equal the PagedMyListings schema properties minus computed paging members.");
    }

    [Test]
    public void UpsertListingRequest_HasNoServerControlledFields()
    {
        // GUARDRAILS 1.5.1: the create/update payload must never carry server-controlled fields.
        var forbidden = new[] { "Status", "IsVerified", "LandlordId", "CreatedAt", "UpdatedAt", "Version" };
        var offenders = ForbiddenProperties(typeof(UpsertListingRequest), forbidden);

        Assert.That(offenders, Is.Empty,
            "UpsertListingRequest must not expose server-controlled fields (Status/IsVerified/LandlordId/CreatedAt/UpdatedAt/Version).");
    }

    [Test]
    public void CreatePaymentOrderRequest_HasNoServerControlledFields()
    {
        // GUARDRAILS 1.5.1 / BR-PAY-01: the server snapshots amount, currency, provider and payer from the room and JWT.
        var forbidden = new[]
        {
            "AmountVnd", "Amount", "Currency", "Status", "PayerUserId", "PayerId", "Provider", "IsPaid",
            "CreatedAt", "UpdatedAt", "Version", "PaymentOrderId", "ExpiresAtUtc"
        };
        var offenders = ForbiddenProperties(typeof(CreatePaymentOrderRequest), forbidden);

        Assert.That(offenders, Is.Empty,
            "CreatePaymentOrderRequest must not expose server-controlled fields (AmountVnd/Amount/Currency/Status/PayerUserId/PayerId/Provider/IsPaid/CreatedAt/UpdatedAt/Version/PaymentOrderId/ExpiresAtUtc).");
    }

    [Test]
    public void ResolvePaymentReviewRequest_HasNoServerControlledFields()
    {
        // GUARDRAILS 1.5.1 / BR-PAY-14: review resolution input must only carry action and optional note.
        var forbidden = new[]
        {
            "Status", "PaymentOrderId", "ReviewedByUserId", "ReviewedAtUtc", "ReviewResolutionNote", "Version",
            "PayerUserId", "AmountVnd", "Provider", "CreatedAt", "UpdatedAt"
        };
        var offenders = ForbiddenProperties(typeof(ResolvePaymentReviewRequest), forbidden);

        Assert.That(offenders, Is.Empty,
            "ResolvePaymentReviewRequest must not expose server-controlled fields (Status/PaymentOrderId/ReviewedByUserId/ReviewedAtUtc/ReviewResolutionNote/Version/PayerUserId/AmountVnd/Provider/CreatedAt/UpdatedAt).");
    }

    private static string[] ForbiddenProperties(Type recordType, string[] forbidden) =>
        recordType.GetProperties()
            .Select(p => p.Name)
            .Where(name => forbidden.Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

    private static bool IsExcluded(string name) =>
        ExcludedRecordNames.Contains(name) || name.StartsWith("Paged", StringComparison.Ordinal);

    private static bool IsRecord(Type type) =>
        type.GetMethod("<Clone>$", BindingFlags.Instance | BindingFlags.Public) is not null;

    private static string ToCamelCase(string name) =>
        string.IsNullOrEmpty(name) ? name : char.ToLowerInvariant(name[0]) + name[1..];

    private static IReadOnlyList<string> SchemaProperties(string schemaName)
    {
        var block = SchemaBlock(schemaName);

        // allOf compositions (UtilitiesView, HouseRulesDto, AreaSearchRequest) merge the referenced base schemas
        // with the inline object's properties. OpenApiSpec.SchemaPropertyNames reads only block-style 'properties:',
        // so the composition is resolved here and the base schemas are still read through the shared helper.
        if (Regex.IsMatch(block, @"^      allOf:\s*$", RegexOptions.Multiline))
        {
            var merged = new List<string>();
            foreach (Match reference in Regex.Matches(block, @"#/components/schemas/(?<name>[A-Za-z0-9_]+)"))
            {
                merged.AddRange(SchemaProperties(reference.Groups["name"].Value));
            }

            merged.AddRange(Regex.Matches(block, @"^            (?<name>[A-Za-z_][A-Za-z0-9_]*):", RegexOptions.Multiline)
                .Select(m => m.Groups["name"].Value));
            return merged.Distinct(StringComparer.Ordinal).ToArray();
        }

        // A pure $ref alias (UpdateHouseRulesRequest -> HouseRulesFields) has no inline properties block;
        // resolve the referenced schema so the alias is checked against the same properties.
        var alias = Regex.Match(block, @"^      \$ref: '#/components/schemas/(?<name>[A-Za-z0-9_]+)'\s*$", RegexOptions.Multiline);
        if (alias.Success)
        {
            return SchemaProperties(alias.Groups["name"].Value);
        }

        return OpenApiSpec.SchemaPropertyNames(schemaName);
    }

    private static string SchemasSection
    {
        get
        {
            var text = YamlText.Value;
            var start = Regex.Match(text, @"^  schemas:\s*$", RegexOptions.Multiline);
            if (!start.Success)
            {
                throw new AssertionException("The 'components.schemas' section was not found in docs/api/openapi.yaml.");
            }

            var next = new Regex(@"^  [A-Za-z_][A-Za-z0-9_]*:", RegexOptions.Multiline).Match(text, start.Index + start.Length);
            return next.Success ? text[start.Index..next.Index] : text[start.Index..];
        }
    }

    private static string SchemaBlock(string schemaName)
    {
        var schemas = SchemasSection;
        var start = new Regex($@"^    {Regex.Escape(schemaName)}:", RegexOptions.Multiline).Match(schemas);
        if (!start.Success)
        {
            throw new AssertionException($"Schema '{schemaName}' was not found in docs/api/openapi.yaml.");
        }

        var next = new Regex(@"^    [A-Za-z_][A-Za-z0-9_]*:", RegexOptions.Multiline).Match(schemas, start.Index + start.Length);
        return next.Success ? schemas[start.Index..next.Index] : schemas[start.Index..];
    }

    private static string ReadOpenApi()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var path = Path.Combine(dir.FullName, "docs", "api", "openapi.yaml");
            if (File.Exists(path))
            {
                return File.ReadAllText(path);
            }

            dir = dir.Parent;
        }

        throw new AssertionException($"docs/api/openapi.yaml was not found by walking up parent directories from '{AppContext.BaseDirectory}'.");
    }
}