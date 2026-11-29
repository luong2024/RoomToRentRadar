using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Ports.Contracts.Requests.Audit;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US05 / T05.2 — <c>operationId: searchRoomsInArea</c> through the real HTTP pipeline, against the
/// seeded demo rooms: OpenAPI contract, visibility (BR-LST-06) and ADR-012 error codes.
/// </summary>
[TestFixture]
public class AreaSearchEndpointIntegrationTests
{
    private const string Url = "/api/rooms/area-search";
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";

    /// <summary>
    /// A square around ICTU. It holds three Available seed rooms plus one Rented and one pending room.
    /// </summary>
    private const string Square =
        """[{"latitude":21.575,"longitude":105.795},{"latitude":21.575,"longitude":105.815},{"latitude":21.595,"longitude":105.815},{"latitude":21.595,"longitude":105.795}]""";

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment("Development");
            webHost.UseSetting("DatabaseProvider", "Sqlite");
            webHost.UseSetting("Sqlite:ConnectionString", "Data Source=:memory:");
            webHost.UseSetting("Sqlite:SeedDemoRooms", "true");
            webHost.UseSetting("Sqlite:SeedExtendedDemoData", "false");
            webHost.UseSetting("Jwt:SigningKey", JwtSigningKey);
            webHost.UseSetting("Jwt:Issuer", "RoomToRentRadar.Api");
            webHost.UseSetting("Jwt:Audience", "RoomToRentRadar.Client");
        });
        _client = _factory.CreateClient();
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task PostAreaSearch_Anonymous_ReturnsOnlyAvailableRoomsInsideThePolygon()
    {
        using var body = await PostOkAsync(Body());
        var root = body.RootElement;
        var items = root.GetProperty("items").EnumerateArray().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(Ids(root), Is.EqualTo(new[] { "seed-z115", "seed-thao-nguyen", "seed-tan-thinh" }));
            Assert.That(root.GetProperty("totalCount").GetInt32(), Is.EqualTo(3));
            Assert.That(root.GetProperty("truncated").GetBoolean(), Is.False);

            foreach (var item in items)
            {
                Assert.That(item.GetProperty("status").GetString(), Is.EqualTo("Available"));
                Assert.That(item.GetProperty("roomType").ValueKind, Is.EqualTo(JsonValueKind.String));
                Assert.That(item.GetProperty("isVerified").GetBoolean(), Is.True);
                Assert.That(item.GetProperty("distanceKm").GetDouble(), Is.InRange(0.1, 1.5));
                Assert.That(item.GetProperty("latitude").GetDouble(), Is.InRange(21.575, 21.595));
                Assert.That(item.GetProperty("longitude").GetDouble(), Is.InRange(105.795, 105.815));
            }
        });
    }

    [TestCase("price_asc", "seed-thao-nguyen,seed-z115,seed-tan-thinh")]
    [TestCase("price_desc", "seed-tan-thinh,seed-z115,seed-thao-nguyen")]
    public async Task PostAreaSearch_SortByPrice_OrdersTheCards(string sort, string expected)
    {
        using var body = await PostOkAsync(Body(sort: $"\"{sort}\""));

        Assert.That(Ids(body.RootElement), Is.EqualTo(expected.Split(',')));
    }

    [Test]
    public async Task PostAreaSearch_WithFilters_AppliesThemOnTopOfThePolygon()
    {
        using var body = await PostOkAsync(Body(
            extra: ""","minRentVnd":1300000,"maxRentVnd":3000000,"roomTypes":["BoardingRoom"],"maxDistanceKm":5"""));

        Assert.That(Ids(body.RootElement), Is.EqualTo(new[] { "seed-z115" }));
    }

    [Test]
    public async Task PostAreaSearch_ThousandsOfRepeatedRoomTypes_StillSucceeds()
    {
        // One SQL parameter per entry would pass SQLite's limit and answer 500.
        var repeated = string.Join(",", Enumerable.Repeat("\"BoardingRoom\"", 40_000));

        using var body = await PostOkAsync(Body(extra: $",\"roomTypes\":[{repeated}]"));

        Assert.That(Ids(body.RootElement), Is.EqualTo(new[] { "seed-z115", "seed-thao-nguyen" }));
    }

    [Test]
    public async Task PostAreaSearch_EmptyArea_ReturnsEmptyList()
    {
        const string farAway =
            """[{"latitude":20.0,"longitude":104.0},{"latitude":20.0,"longitude":104.01},{"latitude":20.01,"longitude":104.0}]""";

        using var body = await PostOkAsync(Body(polygon: farAway));

        Assert.Multiple(() =>
        {
            Assert.That(body.RootElement.GetProperty("items").GetArrayLength(), Is.Zero);
            Assert.That(body.RootElement.GetProperty("totalCount").GetInt32(), Is.Zero);
        });
    }

    [Test]
    public async Task PostAreaSearch_ChangesNothing_WritesNoAuditEntry()
    {
        var before = await CountAuditEntriesAsync();

        using var found = await PostOkAsync(Body());
        var rejected = await PostAsync(Body(campus: "\"NOPE\""));

        Assert.That(rejected.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await CountAuditEntriesAsync(), Is.EqualTo(before));

        // Control: a request that is a security event is still audited (BR-AUD-01).
        await _client.PostAsync("/api/auth/login", new StringContent(
            """{"email":"nobody@example.invalid","password":"Wrong-password-1"}""",
            Encoding.UTF8,
            "application/json"));
        Assert.That(await CountAuditEntriesAsync(), Is.GreaterThan(before));
    }

    private static IEnumerable<TestCaseData> BadBodies()
    {
        var point = """{"latitude":21.58,"longitude":105.80}""";
        var other = """{"latitude":21.59,"longitude":105.81}""";

        yield return Case("empty body", string.Empty);
        yield return Case("null body", "null");
        yield return Case("broken JSON", "{");
        yield return Case("sort missing", $$"""{"campusId":"ICTU","polygon":{{Square}}}""");
        yield return Case("campus missing", $$"""{"sort":"distance","polygon":{{Square}}}""");
        yield return Case("polygon missing", """{"campusId":"ICTU","sort":"distance"}""");
        yield return Case("two points", Body(polygon: $"[{point},{other}]"));
        yield return Case("21 points", Body(polygon: $"[{string.Join(",", Enumerable.Repeat(point, 21))}]"));
        yield return Case("point null", Body(polygon: $"[{point},null,{other}]"));
        yield return Case("all points null", Body(polygon: "[null,null,null]"));
        yield return Case("latitude overflows", Body(polygon: $$"""[{"latitude":1e400,"longitude":105.8},{{point}},{{other}}]"""));
        yield return Case("latitude NaN", Body(polygon: $$"""[{"latitude":"NaN","longitude":105.8},{{point}},{{other}}]"""));
        yield return Case("latitude out of range", Body(polygon: $$"""[{"latitude":91,"longitude":105.8},{{point}},{{other}}]"""));
        // The other points sit next to latitude 0 or longitude 0, so a missing coordinate read as 0
        // would give a small valid area and a 200.
        yield return Case("latitude not given", Body(polygon:
            """[{"longitude":105.805},{"latitude":0.01,"longitude":105.80},{"latitude":0.01,"longitude":105.81}]"""));
        yield return Case("longitude not given", Body(polygon:
            """[{"latitude":21.585},{"latitude":21.58,"longitude":0.01},{"latitude":21.59,"longitude":0.01}]"""));
        yield return Case("crossing edges", Body(polygon:
            """[{"latitude":21.575,"longitude":105.795},{"latitude":21.595,"longitude":105.815},{"latitude":21.575,"longitude":105.815},{"latitude":21.595,"longitude":105.795}]"""));
        yield return Case("area over 100 km2", Body(polygon:
            """[{"latitude":21.0,"longitude":105.0},{"latitude":21.0,"longitude":106.0},{"latitude":22.0,"longitude":106.0}]"""));
        yield return Case("room type number", Body(extra: ""","roomTypes":[99]"""));
        yield return Case("room type name", Body(extra: ""","roomTypes":["Bogus"]"""));
        yield return Case("sort newest", Body(sort: "\"newest\""), "INVALID_SORT_OPTION");
        yield return Case("sort empty", Body(sort: "\"\""), "INVALID_SORT_OPTION");
        yield return Case("rent range", Body(extra: ""","minRentVnd":2,"maxRentVnd":1"""), "INVALID_PRICE_RANGE");
        yield return Case("area filter", Body(extra: ""","minAreaM2":-1"""), "INVALID_AREA_RANGE");
        yield return Case("distance filter", Body(extra: ""","maxDistanceKm":51"""), "INVALID_DISTANCE_RANGE");
        yield return Case("unknown campus", Body(campus: "\"NOPE\""), "CAMPUS_NOT_FOUND");
        yield return Case("empty campus", Body(campus: "\"\""), "CAMPUS_NOT_FOUND");

        static TestCaseData Case(string name, string json, string code = "VALIDATION_FAILED") =>
            new TestCaseData(json, code).SetArgDisplayNames(name);
    }

    [TestCaseSource(nameof(BadBodies))]
    public async Task PostAreaSearch_BadInput_Returns400ProblemDetails(string json, string expectedCode)
    {
        var response = await PostAsync(json);
        var text = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), text);

        using var body = JsonDocument.Parse(text);
        Assert.Multiple(() =>
        {
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
            Assert.That(body.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(expectedCode), text);
        });
    }

    [Test]
    public async Task PostAreaSearch_NotJson_Returns415()
    {
        var response = await _client.PostAsync(Url, new StringContent(Body(), Encoding.UTF8, "text/plain"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnsupportedMediaType));
    }

    private static string Body(
        string polygon = Square,
        string sort = "\"distance\"",
        string campus = "\"ICTU\"",
        string extra = "") =>
        $$"""{"campusId":{{campus}},"sort":{{sort}},"polygon":{{polygon}}{{extra}}}""";

    private Task<HttpResponseMessage> PostAsync(string json) =>
        _client.PostAsync(Url, new StringContent(json, Encoding.UTF8, "application/json"));

    private async Task<JsonDocument> PostOkAsync(string json)
    {
        var response = await PostAsync(json);
        var text = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), text);
        return JsonDocument.Parse(text);
    }

    private async Task<int> CountAuditEntriesAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IAuditLogRepository>();

        return (await repository.QueryAsync(new AuditLogQueryRequest())).TotalCount;
    }

    private static string[] Ids(JsonElement root) =>
        root.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetString()!).ToArray();
}
