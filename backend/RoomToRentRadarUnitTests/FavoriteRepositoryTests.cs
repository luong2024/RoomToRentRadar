using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar;
using RoomToRentRadar.Abstractions.Favorites;
using RoomToRentRadar.Data;
using RoomToRentRadar.Infrastructure.DependencyInjection;

namespace RoomToRentRadarUnitTests
{
    /// <summary>
    /// T07.1 (US07: favorites API) — data side, against a real temporary SQLite file with the ICTU seed
    /// (no favorites seeded; room 1 = 1.5M Available, room 3 = 950k Available, room 6 Unavailable).
    /// The HTTP side (JWT user, 401/404, PUT/DELETE status codes) is checked with RoomToRentRadar.Api.http.
    /// </summary>
    [TestFixture]
    [CancelAfter(5000)]
    public class FavoriteRepositoryTests
    {
        private const int Student = 1;
        private const int OtherStudent = 99;

        private ServiceProvider _provider = null!;
        private string _tempDbPath = null!;
        private IFavoriteRepository _repo = null!;

        [SetUp]
        public void SetUp()
        {
            _tempDbPath = Path.Combine(Path.GetTempPath(), $"rtr_t071_{Guid.NewGuid():N}.db3");
            _provider = BuildProvider(_tempDbPath);
            _repo = _provider.GetRequiredService<IFavoriteRepository>();
        }

        [TearDown]
        public void TearDown()
        {
            _provider?.Dispose();
            if (!string.IsNullOrEmpty(_tempDbPath) && File.Exists(_tempDbPath))
            {
                try { File.Delete(_tempDbPath); } catch (IOException) { /* SQLite may still hold the file */ }
            }
        }

        [Test]
        public async Task GetFavoriteRoomsAsync_NewUser_HasNoFavorites()
        {
            Assert.That(await _repo.GetFavoriteRoomsAsync(Student), Is.Empty);
        }

        [Test]
        public async Task AddFavoriteAsync_AC1_AddsRoomAndMarksItAsFavorite()
        {
            Assert.That(await _repo.AddFavoriteAsync(Student, 1), Is.True);

            var favorites = await _repo.GetFavoriteRoomsAsync(Student);

            Assert.That(favorites.Select(r => r.Id), Is.EqualTo(new[] { 1 }));
            Assert.That(favorites[0].IsFavorite, Is.True);
            Assert.That(favorites[0].Title, Is.Not.Empty, "Rooms come back fully mapped from RoomListing");
        }

        [Test]
        public async Task AddFavoriteAsync_AC4_CalledTwice_KeepsOneRowAndDoesNotFail()
        {
            Assert.That(await _repo.AddFavoriteAsync(Student, 1), Is.True);
            Assert.That(await _repo.AddFavoriteAsync(Student, 1), Is.False, "Second add changes nothing");

            Assert.That((await _repo.GetFavoriteRoomsAsync(Student)).Select(r => r.Id), Is.EqualTo(new[] { 1 }));
            Assert.That(await CountRowsAsync(Student, 1), Is.EqualTo(1), "No duplicate row in FavoriteRoom");
        }

        [Test]
        public async Task RemoveThenAddAgain_AC4_UndoRestoresTheFavorite()
        {
            await _repo.AddFavoriteAsync(Student, 1);

            Assert.That(await _repo.RemoveFavoriteAsync(Student, 1), Is.True);
            Assert.That(await _repo.RemoveFavoriteAsync(Student, 1), Is.False, "Second remove changes nothing");
            Assert.That(await _repo.GetFavoriteRoomsAsync(Student), Is.Empty);

            Assert.That(await _repo.AddFavoriteAsync(Student, 1), Is.True, "Undo = add again");
            Assert.That((await _repo.GetFavoriteRoomsAsync(Student)).Select(r => r.Id), Is.EqualTo(new[] { 1 }));
        }

        [Test]
        public async Task GetFavoriteRoomsAsync_ReturnsNewestFavoriteFirst()
        {
            await _repo.AddFavoriteAsync(Student, 1);
            await _repo.AddFavoriteAsync(Student, 3);
            await _repo.AddFavoriteAsync(Student, 2);

            Assert.That((await _repo.GetFavoriteRoomsAsync(Student)).Select(r => r.Id), Is.EqualTo(new[] { 2, 3, 1 }));
        }

        [Test]
        public async Task Favorites_AreSeparatedByAccount()
        {
            await _repo.AddFavoriteAsync(Student, 1);
            await _repo.AddFavoriteAsync(OtherStudent, 3);

            Assert.That(await _repo.RemoveFavoriteAsync(OtherStudent, 1), Is.False, "Cannot remove someone else's favorite");

            Assert.That((await _repo.GetFavoriteRoomsAsync(Student)).Select(r => r.Id), Is.EqualTo(new[] { 1 }));
            Assert.That((await _repo.GetFavoriteRoomsAsync(OtherStudent)).Select(r => r.Id), Is.EqualTo(new[] { 3 }));
        }

        [Test]
        public async Task Favorites_AC2_AreStoredOnTheServerForEveryDevice()
        {
            await _repo.AddFavoriteAsync(Student, 1);
            await _repo.AddFavoriteAsync(Student, 3);

            // A fresh service provider on the same database file = another request / device after a restart.
            using var otherProvider = BuildProvider(_tempDbPath);
            var otherRepo = otherProvider.GetRequiredService<IFavoriteRepository>();

            Assert.That((await otherRepo.GetFavoriteRoomsAsync(Student)).Select(r => r.Id), Is.EquivalentTo(new[] { 1, 3 }));
        }

        [Test]
        public async Task GetFavoriteRoomsAsync_AC3_ReturnsCurrentRentAndAvailability()
        {
            await _repo.AddFavoriteAsync(Student, 1);

            // The landlord changes the rent and the room gets rented after it was saved.
            await RunSqlAsync(
                "UPDATE RoomListing SET MonthlyRent = 1700000, Status = @status WHERE Id = 1;",
                ("@status", Constants.ListingStatuses.Unavailable));

            var room = (await _repo.GetFavoriteRoomsAsync(Student)).Single();

            Assert.That(room.MonthlyRent, Is.EqualTo(1700000m), "Latest rent, not the rent at save time");
            Assert.That(room.Status, Is.EqualTo(Constants.ListingStatuses.Unavailable), "Unavailable rooms stay in the list");
        }

        [Test]
        public async Task GetFavoriteRoomsAsync_DeletedRoomDropsOut()
        {
            await _repo.AddFavoriteAsync(Student, 1);
            await _repo.AddFavoriteAsync(Student, 3);

            await RunSqlAsync("DELETE FROM RoomListing WHERE Id = 3;");

            Assert.That((await _repo.GetFavoriteRoomsAsync(Student)).Select(r => r.Id), Is.EqualTo(new[] { 1 }));
        }

        [Test]
        public async Task GetFavoriteRoomsAsync_OldDuplicateRows_ShowTheRoomOnceAndRemoveClearsAll()
        {
            // Rows written before T07.1 (the table has no UNIQUE constraint) may be duplicated.
            await RunSqlAsync(
                "INSERT INTO FavoriteRoom (UserId, RoomId, CreatedAt) VALUES (@u, 1, '2026-12-01'), (@u, 1, '2026-12-02');",
                ("@u", Student));

            Assert.That((await _repo.GetFavoriteRoomsAsync(Student)).Select(r => r.Id), Is.EqualTo(new[] { 1 }));

            Assert.That(await _repo.RemoveFavoriteAsync(Student, 1), Is.True);
            Assert.That(await CountRowsAsync(Student, 1), Is.Zero);
        }

        [Test]
        public async Task AddFavoriteAsync_UnknownRoom_IsRejected()
        {
            Assert.That(await _repo.AddFavoriteAsync(Student, 9999), Is.False);
            Assert.That(await _repo.GetFavoriteRoomsAsync(Student), Is.Empty);
        }

        [TestCase(0, 1)]
        [TestCase(-1, 1)]
        [TestCase(Student, 0)]
        [TestCase(Student, -5)]
        public async Task InvalidIds_ChangeNothing(int userId, int roomId)
        {
            Assert.That(await _repo.AddFavoriteAsync(userId, roomId), Is.False);
            Assert.That(await _repo.RemoveFavoriteAsync(userId, roomId), Is.False);
            Assert.That(await _repo.ToggleFavoriteAsync(userId, roomId), Is.False);
            Assert.That(await _repo.GetFavoriteRoomsAsync(userId), Is.Empty);
        }

        [Test]
        public async Task ToggleFavoriteAsync_FlipsAndReturnsTheNewState()
        {
            Assert.That(await _repo.ToggleFavoriteAsync(Student, 1), Is.True, "On");
            Assert.That((await _repo.GetFavoriteRoomsAsync(Student)).Select(r => r.Id), Is.EqualTo(new[] { 1 }));

            Assert.That(await _repo.ToggleFavoriteAsync(Student, 1), Is.False, "Off");
            Assert.That(await _repo.GetFavoriteRoomsAsync(Student), Is.Empty);
        }

        private static ServiceProvider BuildProvider(string dbPath)
        {
            var services = new ServiceCollection();
            services.AddRentalInfrastructure($"Data Source={dbPath}");
            services.AddSingleton<IFavoriteRepository, FavoriteRepository>();
            return services.BuildServiceProvider();
        }

        private async Task<int> CountRowsAsync(int userId, int roomId)
        {
            var database = _provider.GetRequiredService<RentalDatabaseService>();
            await using var connection = await database.GetOpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(1) FROM FavoriteRoom WHERE UserId = @u AND RoomId = @r;";
            command.Parameters.AddWithValue("@u", userId);
            command.Parameters.AddWithValue("@r", roomId);
            return Convert.ToInt32(await command.ExecuteScalarAsync());
        }

        private async Task RunSqlAsync(string sql, params (string Name, object Value)[] parameters)
        {
            var database = _provider.GetRequiredService<RentalDatabaseService>();
            await using var connection = await database.GetOpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            await command.ExecuteNonQueryAsync();
        }
    }
}
