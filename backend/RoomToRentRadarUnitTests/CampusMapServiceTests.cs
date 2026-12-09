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

        // ---------------------------------------------------------------- T06.2: pin highlight (US06 AC2)

        private static RoomListing PinnedRoom(int id, string title = "Phòng test") => new()
        {
            Id = id,
            Title = title,
            Latitude = 21.586,
            Longitude = 105.807,
            MonthlyRent = 1_000_000m,
            Address = "Địa chỉ riêng của phòng",
            DistanceToCampusKm = 0.5
        };

        [Test]
        public void BuildMapHtml_RoomPin_SelectsItselfBeforeNotifyingTheApp()
        {
            var html = _svc.BuildMapHtml(new List<RoomListing> { PinnedRoom(12) }.AsReadOnly());

            Assert.That(html, Contains.Substring("function rtrSelectPin(roomId)"));
            Assert.That(html, Contains.Substring("roomMarkers[12] = marker;"));

            // AC2: highlight first, then hand the tap to the app (rtr://pin?roomId=12 → preview card).
            var select = html.IndexOf("rtrSelectPin(12);", StringComparison.Ordinal);
            var notify = html.IndexOf($"window.location.href = '{CampusMapService.PinScheme}12'", StringComparison.Ordinal);
            Assert.That(select, Is.GreaterThan(0));
            Assert.That(notify, Is.GreaterThan(select));
        }

        [Test]
        public void BuildMapHtml_SelectedIconIsDifferentAndDrawnOnTop()
        {
            var html = _svc.BuildMapHtml(new List<RoomListing> { PinnedRoom(1) }.AsReadOnly());

            Assert.That(html, Contains.Substring("var roomIconSelected = L.divIcon("));
            Assert.That(html, Contains.Substring("setIcon(roomIconSelected).setZIndexOffset(1000)"));
            Assert.That(html, Contains.Substring("setIcon(roomIcon).setZIndexOffset(0)"));
        }

        [Test]
        public void BuildMapHtml_RoomPinsHaveNoLeafletPopup_PreviewCardIsUsedInstead()
        {
            var html = _svc.BuildMapHtml(new List<RoomListing> { PinnedRoom(5) }.AsReadOnly());

            // Only the ICTU campus marker keeps a popup; room details go to the MAUI MapPinPreviewCard.
            Assert.That(html.Split("bindPopup(").Length - 1, Is.EqualTo(1));
            Assert.That(html, Does.Not.Contain("Địa chỉ riêng của phòng"));
        }

        [Test]
        public void BuildMapHtml_RoomTitleIsPinTooltipAsPlainText()
        {
            var html = _svc.BuildMapHtml(new List<RoomListing> { PinnedRoom(3, "Phòng A & B <đẹp>") }.AsReadOnly());

            // Readable Vietnamese, markup characters JS-escaped (no raw '<' and no HTML entity like &amp;).
            Assert.That(html, Contains.Substring("title: 'Phòng A \\u0026 B \\u003Cđẹp\\u003E'"));
            Assert.That(html, Does.Not.Contain("<đẹp>"));
        }

        [Test]
        public void BuildClearHighlightScript_CallsPageFunctionOnlyWhenItExists()
        {
            var js = CampusMapService.BuildClearHighlightScript();

            Assert.That(js, Contains.Substring("typeof rtrClearHighlight === 'function'"));
            Assert.That(js, Contains.Substring("rtrClearHighlight();"));

            var html = _svc.BuildMapHtml([]);
            Assert.That(html, Contains.Substring("function rtrClearHighlight()"));
        }

        [Test]
        public void JsString_KeepsVietnameseAndEscapesQuotesAndMarkup()
        {
            Assert.That(CampusMapService.JsString("Phòng sát cổng ICTU"), Is.EqualTo("Phòng sát cổng ICTU"));
            Assert.That(CampusMapService.JsString("it's"), Does.Not.Contain("'"));
            Assert.That(CampusMapService.JsString("</script>"), Does.Not.Contain("<"));
            Assert.That(CampusMapService.JsString(null), Is.Empty);
        }
    }
}
