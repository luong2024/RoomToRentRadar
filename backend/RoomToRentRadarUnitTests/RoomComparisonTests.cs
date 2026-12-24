using RoomToRentRadar.Models;
using RoomToRentRadar.Services;

namespace RoomToRentRadarUnitTests
{
    /// <summary>
    /// T11.2 (US11: room comparison) — the basket (AC1), the comparison table (AC2) and what is shared (AC3).
    /// The comparison screen itself (T11.1) is checked by hand; these tests cover everything behind it.
    /// </summary>
    [TestFixture]
    [CancelAfter(5000)]
    public class RoomComparisonTests
    {
        private readonly ComparisonShareService _service = new();

        private static RoomListing Room(int id, string title = "", decimal rent = 1_500_000m, decimal deposit = 1_000_000m,
            double area = 20, double km = 0.8, double security = 4.5, string amenities = "Điều hòa,Nóng lạnh") => new()
        {
            Id = id,
            Title = title,
            MonthlyRent = rent,
            Deposit = deposit,
            Area = area,
            DistanceToCampusKm = km,
            SecurityScore = security,
            AmenitiesCsv = amenities,
        };

        private static string Cell(ComparisonTable table, string label, int room) =>
            table.Rows.Single(r => r.Label == label).Cells[room];

        #region AC1: at most three rooms, the fourth is blocked with a message

        [Test]
        public void Basket_AC1_AcceptsThreeRoomsAndBlocksTheFourthWithAMessage()
        {
            var basket = new ComparisonBasketService();
            foreach (var id in new[] { 1, 2, 3 })
            {
                Assert.That(basket.TryAddRoom(Room(id), out _), Is.True);
            }

            var added = basket.TryAddRoom(Room(4), out var message);

            Assert.Multiple(() =>
            {
                Assert.That(added, Is.False);
                Assert.That(message, Does.Contain("tối đa 3 phòng"));
                Assert.That(basket.SelectedRooms.Select(r => r.Id), Is.EqualTo(new[] { 1, 2, 3 }));
            });
        }

        [Test]
        public void Basket_AC1_RejectsTheSameRoomTwice()
        {
            var basket = new ComparisonBasketService();
            basket.TryAddRoom(Room(1), out _);

            var added = basket.TryAddRoom(Room(1), out var message);

            Assert.Multiple(() =>
            {
                Assert.That(added, Is.False);
                Assert.That(message, Does.Contain("đã có"));
                Assert.That(basket.SelectedRooms, Has.Count.EqualTo(1));
            });
        }

        [Test]
        public void Basket_AC1_RemovingARoomFreesASlot()
        {
            var basket = new ComparisonBasketService();
            foreach (var id in new[] { 1, 2, 3 })
            {
                basket.TryAddRoom(Room(id), out _);
            }

            basket.RemoveRoom(2);

            Assert.That(basket.TryAddRoom(Room(4), out _), Is.True);
            Assert.That(basket.SelectedRooms.Select(r => r.Id), Is.EqualTo(new[] { 1, 3, 4 }));
        }

        [Test]
        public void Basket_ClearEmptiesIt_AndRemovingUnknownRoomChangesNothing()
        {
            var basket = new ComparisonBasketService();
            basket.TryAddRoom(Room(1), out _);

            basket.RemoveRoom(99);
            Assert.That(basket.SelectedRooms, Has.Count.EqualTo(1));

            basket.Clear();
            Assert.That(basket.SelectedRooms, Is.Empty);
        }

        [Test]
        public void BuildTable_AC1_MoreThanThreeRooms_IsRefused()
        {
            var rooms = Enumerable.Range(1, 4).Select(i => Room(i)).ToList();

            Assert.Throws<ArgumentException>(() => _service.BuildTable(rooms));
        }

        #endregion

        #region AC2: rent, deposit, area, distance, amenities, security

        [Test]
        public void BuildTable_AC2_HasTheSixMetricsInOrder_AndOneCellPerRoom()
        {
            var table = _service.BuildTable([Room(1), Room(2), Room(3)]);

            Assert.Multiple(() =>
            {
                Assert.That(table.Rows.Select(r => r.Label), Is.EqualTo(new[]
                {
                    "Giá thuê / tháng", "Tiền cọc", "Diện tích", "Khoảng cách tới ICTU", "Tiện ích", "Điểm an ninh",
                }));
                Assert.That(table.Rows.All(r => r.Cells.Count == 3), Is.True);
                Assert.That(table.RoomTitles, Has.Count.EqualTo(3));
            });
        }

        [Test]
        public void BuildTable_AC2_FormatsEveryMetric()
        {
            var table = _service.BuildTable(
            [
                Room(1, "Phòng A", rent: 1_500_000m, deposit: 2_000_000m, area: 22.4, km: 0.84, security: 4.5, amenities: "Điều hòa, Wifi ,Nóng lạnh"),
                Room(2, "Phòng B", rent: 950_000m, deposit: 0m, area: 18, km: 3.06, security: 3, amenities: ""),
            ]);

            Assert.Multiple(() =>
            {
                Assert.That(Cell(table, "Giá thuê / tháng", 0), Is.EqualTo("1.500.000 đ"));
                Assert.That(Cell(table, "Giá thuê / tháng", 1), Is.EqualTo("950.000 đ"));
                Assert.That(Cell(table, "Tiền cọc", 0), Is.EqualTo("2.000.000 đ"));
                Assert.That(Cell(table, "Tiền cọc", 1), Is.EqualTo("0 đ"));
                Assert.That(Cell(table, "Diện tích", 0), Is.EqualTo("22 m²"));
                Assert.That(Cell(table, "Khoảng cách tới ICTU", 0), Is.EqualTo("0,8 km"));
                Assert.That(Cell(table, "Khoảng cách tới ICTU", 1), Is.EqualTo("3,1 km"));
                Assert.That(Cell(table, "Tiện ích", 0), Is.EqualTo("Điều hòa, Wifi, Nóng lạnh"));
                Assert.That(Cell(table, "Tiện ích", 1), Is.EqualTo(ComparisonShareService.BasicAmenities));
                Assert.That(Cell(table, "Điểm an ninh", 0), Is.EqualTo("4,5 / 5,0"));
                Assert.That(Cell(table, "Điểm an ninh", 1), Is.EqualTo("3,0 / 5,0"));
            });
        }

        [Test]
        public void BuildTable_AC2_FollowsTheOrderOfTheRooms()
        {
            var table = _service.BuildTable([Room(1, "Một", rent: 3_000_000m), Room(2, "Hai", rent: 1_000_000m)]);

            Assert.Multiple(() =>
            {
                Assert.That(table.RoomTitles, Is.EqualTo(new[] { "Một", "Hai" }));
                Assert.That(Cell(table, "Giá thuê / tháng", 0), Is.EqualTo("3.000.000 đ"));
                Assert.That(Cell(table, "Giá thuê / tháng", 1), Is.EqualTo("1.000.000 đ"));
            });
        }

        [Test]
        public void BuildTable_BlankTitleGetsAPlaceholder()
        {
            var table = _service.BuildTable([Room(1, "  "), Room(2, "Có tên")]);

            Assert.That(table.RoomTitles, Is.EqualTo(new[] { "Phòng 1", "Có tên" }));
        }

        [Test]
        public void BuildTable_NoRooms_KeepsTheMetricsWithoutCells()
        {
            var table = _service.BuildTable([]);

            Assert.Multiple(() =>
            {
                Assert.That(table.RoomTitles, Is.Empty);
                Assert.That(table.Rows, Has.Count.EqualTo(6));
                Assert.That(table.Rows.All(r => r.Cells.Count == 0), Is.True);
            });
        }

        [Test]
        public void BuildTable_ComparesTheSeededIctuRooms()
        {
            var seeded = RoomToRentRadar.Infrastructure.Persistence.Seed.IctuSeedData.Rooms().Take(3).ToList();

            var table = _service.BuildTable(seeded);

            Assert.Multiple(() =>
            {
                Assert.That(table.RoomTitles, Is.EqualTo(seeded.Select(r => r.Title.Trim())));
                Assert.That(table.Rows.SelectMany(r => r.Cells).All(c => !string.IsNullOrWhiteSpace(c)), Is.True);
            });
        }

        #endregion

        #region AC3: share the comparison as an image

        [Test]
        public void BuildShareText_AC3_ListsEveryRoomAndEveryMetric()
        {
            var table = _service.BuildTable([Room(1, "Phòng A", rent: 1_500_000m), Room(2, "Phòng B", rent: 950_000m)]);

            var text = _service.BuildShareText(table);

            Assert.Multiple(() =>
            {
                Assert.That(text, Does.StartWith("So sánh phòng trọ quanh ICTU"));
                Assert.That(text, Does.Contain("1) Phòng A"));
                Assert.That(text, Does.Contain("2) Phòng B"));
                Assert.That(text, Does.Contain("Giá thuê / tháng: 1.500.000 đ | 950.000 đ"));
                foreach (var label in ComparisonShareService.MetricLabels)
                {
                    Assert.That(text, Does.Contain(label + ": "));
                }
            });
        }

        [Test]
        public void BuildShareText_UsesPlainNewlines()
        {
            var text = _service.BuildShareText(_service.BuildTable([Room(1, "A")]));

            Assert.That(text, Does.Not.Contain("\r"));
        }

        [Test]
        public void BuildShareText_NullTable_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => _service.BuildShareText(null!));
        }

        [Test]
        public void BuildImageFileName_AC3_IsAPngWithTheTimeAndOnlySafeCharacters()
        {
            var name = _service.BuildImageFileName(new DateTime(2026, 12, 24, 9, 5, 0));

            Assert.Multiple(() =>
            {
                Assert.That(name, Is.EqualTo("so-sanh-phong-20261224-0905.png"));
                Assert.That(name.IndexOfAny(Path.GetInvalidFileNameChars()), Is.EqualTo(-1));
            });
        }

        #endregion
    }
}
