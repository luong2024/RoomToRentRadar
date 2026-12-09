using NUnit.Framework;
using RoomToRentRadar.Features.Map;
using RoomToRentRadar.Models;

namespace RoomToRentRadarUnitTests
{
    /// <summary>
    /// T06.1 unit tests for CampusMapService — verifies Leaflet/OSM HTML and ICTU center script.
    /// </summary>
    [TestFixture]
    public class CampusMapServiceTests
    {
        private CampusMapService _svc = null!;

        [SetUp]
        public void SetUp() => _svc = new CampusMapService();

        [Test]
        public void BuildMapHtml_ContainsIctuLatitude()
        {
            var html = _svc.BuildMapHtml([]);
            Assert.That(html, Contains.Substring("21.585"));
        }

        [Test]
        public void BuildMapHtml_ContainsIctuLongitude()
        {
            var html = _svc.BuildMapHtml([]);
            Assert.That(html, Contains.Substring("105.806"));
        }

        [Test]
        public void BuildMapHtml_ContainsIctuCampusMarker()
        {
            var html = _svc.BuildMapHtml([]);
            Assert.That(html, Contains.Substring("ICTU"));
        }

        [Test]
        public void BuildMapHtml_IncludesLeafletAssetsAndOsmTiles()
        {
            var html = _svc.BuildMapHtml([]);
            Assert.That(html, Contains.Substring("leaflet.css"));
            Assert.That(html, Contains.Substring("leaflet.js"));
            Assert.That(html, Contains.Substring("openstreetmap.org"));
        }

        [Test]
        public void BuildMapHtml_EmptyRooms_ProducesNoPinScript()
        {
            var html = _svc.BuildMapHtml([]);
            Assert.That(html, Does.Not.Contain(CampusMapService.PinScheme));
        }

        [Test]
        public void BuildMapHtml_SingleRoom_ContainsPinSchemeAndTitle()
        {
            var rooms = new List<RoomListing>
            {
                new()
                {
                    Id = 42,
                    Title = "Phòng sát cổng ICTU",
                    Latitude = 21.586,
                    Longitude = 105.807,
                    MonthlyRent = 1_500_000m,
                    Address = "123 Test St",
                    DistanceToCampusKm = 0.3,
                    Status = "Available",
                    IsVerified = true
                }
            };

            var html = _svc.BuildMapHtml(rooms.AsReadOnly());

            Assert.That(html, Contains.Substring($"{CampusMapService.PinScheme}42"));
            Assert.That(html, Contains.Substring("sát cổng ICTU"));
        }

        [Test]
        public void BuildMapHtml_RoomWithZeroCoordinates_IsSkipped()
        {
            var rooms = new List<RoomListing>
            {
                new() { Id = 99, Title = "No Coords", Latitude = 0, Longitude = 0 }
            };

            var html = _svc.BuildMapHtml(rooms.AsReadOnly());
            Assert.That(html, Does.Not.Contain($"{CampusMapService.PinScheme}99"));
        }

        [Test]
        public void BuildMapHtml_RoomTitleWithSingleQuote_IsEscapedSafely()
        {
            var rooms = new List<RoomListing>
            {
                new()
                {
                    Id = 7,
                    Title = "Phòng 'tốt' gần trường",
                    Latitude = 21.586,
                    Longitude = 105.807,
                    MonthlyRent = 1_000_000m,
                    Address = "Test",
                    DistanceToCampusKm = 0.5
                }
            };

            var html = _svc.BuildMapHtml(rooms.AsReadOnly());
            Assert.That(html, Does.Not.Contain("'tốt'"));
        }

        [Test]
        public void BuildMapHtml_HtmlInTitleAndAddress_IsEncodedNotInjected()
        {
            // Landlords type title/address (US09); markup must show as text in the pin popup, never run.
            var rooms = new List<RoomListing>
            {
                new()
                {
                    Id = 8,
                    Title = "<img src=x onerror=alert(1)></script><script>alert(2)</script>",
                    Latitude = 21.586,
                    Longitude = 105.807,
                    MonthlyRent = 1_000_000m,
                    Address = "Ngõ 5\" onmouseover=\"alert(3)",
                    DistanceToCampusKm = 0.5
                }
            };

            var html = _svc.BuildMapHtml(rooms.AsReadOnly());

            Assert.That(html, Does.Not.Contain("<img src=x"));
            Assert.That(html, Does.Not.Contain("alert(2)</script>"));
            Assert.That(html, Does.Not.Contain("\" onmouseover=\""));
            // Exactly the two <script> blocks of the page itself remain.
            Assert.That(html.Split("</script>").Length - 1, Is.EqualTo(2));
            Assert.That(html, Contains.Substring($"{CampusMapService.PinScheme}8"));
        }

        [Test]
        public void HtmlInJsString_KeepsVietnameseAndEncodesMarkup()
        {
            Assert.That(CampusMapService.HtmlInJsString("Phòng sát cổng ICTU"), Is.EqualTo("Phòng sát cổng ICTU"));
            Assert.That(CampusMapService.HtmlInJsString("a<b"), Does.Not.Contain("<"));
            Assert.That(CampusMapService.HtmlInJsString("it's"), Does.Not.Contain("'"));
            Assert.That(CampusMapService.HtmlInJsString("line1\nline2"), Does.Not.Contain("\n"));
            Assert.That(CampusMapService.HtmlInJsString(null), Is.Empty);
        }

        [Test]
        public void BuildCenterMapScript_ResetsToIctuCoordinates()
        {
            var js = CampusMapService.BuildCenterMapScript();
            Assert.That(js, Contains.Substring("21.585"));
            Assert.That(js, Contains.Substring("105.806"));
            Assert.That(js, Contains.Substring("setView"));
        }
    }
}
