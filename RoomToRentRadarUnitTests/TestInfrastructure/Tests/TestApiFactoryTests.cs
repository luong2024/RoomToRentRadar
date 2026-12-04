using System.Net;
using System.Text.Json;

namespace RoomToRentRadarUnitTests.TestInfrastructure.Tests;

[TestFixture]
public class TestApiFactoryTests
{
    [Test]
    public async Task HealthEndpoint_DefaultFactory_ReturnsOkHealthy()
    {
        using var factory = new TestApiFactory();

        var response = await factory.Client.GetAsync("/api/health");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(body.RootElement.GetProperty("status").GetString(), Is.EqualTo("Healthy"));
    }

    [Test]
    public async Task RoomsEndpoint_TwoIsolatedFactories_DoNotLeakDataAcrossInstances()
    {
        using var emptyFactory = new TestApiFactory(new TestApiHostOptions { SeedDemoRooms = false });
        using var seededFactory = new TestApiFactory(new TestApiHostOptions { SeedDemoRooms = true });

        var emptyResponse = await emptyFactory.Client.GetAsync("/api/rooms");
        var seededResponse = await seededFactory.Client.GetAsync("/api/rooms");
        var emptyBody = await emptyResponse.Content.ReadAsStringAsync();
        var seededBody = await seededResponse.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(emptyResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(seededResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            using var emptyJson = JsonDocument.Parse(emptyBody);
            using var seededJson = JsonDocument.Parse(seededBody);

            Assert.That(emptyJson.RootElement.GetProperty("totalCount").GetInt32(), Is.EqualTo(0));
            Assert.That(seededJson.RootElement.GetProperty("totalCount").GetInt32(), Is.GreaterThan(0));
        });
    }

    [Test]
    public async Task CreateAuthenticatedClient_ProtectedEndpoint_AuthenticatesCaller()
    {
        using var factory = new TestApiFactory();
        using var anonClient = factory.CreateClient();
        using var authClient = factory.CreateAuthenticatedClient("student-99", "Student");

        var anonResponse = await anonClient.GetAsync("/api/me/favourites");
        var authResponse = await authClient.GetAsync("/api/me/favourites");

        Assert.Multiple(() =>
        {
            Assert.That(anonResponse.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(authResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    [Test]
    public void Dispose_FileDatabase_DeletesTempDatabaseFile()
    {
        string? dbPath;
        using (var factory = new TestApiFactory(new TestApiHostOptions { UseFileDatabase = true }))
        {
            dbPath = factory.DatabasePath;
            using var lease = factory.OpenDatabaseConnection();
            Assert.That(dbPath, Is.Not.Null.And.Not.Empty);
            Assert.That(File.Exists(dbPath), Is.True);
        }

        Assert.That(File.Exists(dbPath!), Is.False);
    }

    [Test]
    public void Dispose_DefaultMediaRootPath_IsolatesAndCleansUpTempDirectory()
    {
        string mediaRoot;
        using (var factory = new TestApiFactory())
        {
            mediaRoot = factory.MediaRootPath;
            Assert.That(Directory.Exists(mediaRoot), Is.True);
        }

        Assert.That(Directory.Exists(mediaRoot), Is.False);
    }
}
