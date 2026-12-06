using MicroService.Service.Helpers;
using MicroService.Service.Services.Layers;
using Moq;
using NetTopologySuite.Features;
using NetTopologySuite.Geometries;
using System.Text.Json;
using Xunit;

namespace MicroService.Test.Unit
{
    public class LayerServiceUnitTest
    {
        private static readonly GeometryFactory Factory = new();

        [Fact(DisplayName = "Layer service - needs its readers")]
        public void Constructor_NeedsReaders() => Assert.Throws<ArgumentNullException>(() => new LayerService(null!));

        [Fact(DisplayName = "Layer service - a missing or empty detail is left out, and the title is trimmed")]
        public void Properties_SkipMissingAndEmptyDetails()
        {
            var feature = new Feature(Factory.CreatePoint(new Coordinate(-73.99, 40.73)),
                new AttributesTable { { "name", "  Jefferson Market " }, { "system", "" }, { "url", null } });
            var reader = new Mock<IShapefileDataReaderService>();
            reader.Setup(r => r.GetFeatures()).Returns(new List<Feature> { feature });
            var service = new LayerService(_ => reader.Object);

            using var document = JsonDocument.Parse(service.GetGeoJson(LayerCatalog.Find("Libraries")!, new LayerBox(-74.0, 40.72, -73.98, 40.74)));

            var properties = Assert.Single(document.RootElement.GetProperty("features").EnumerateArray()).GetProperty("properties");
            Assert.Equal("Jefferson Market", properties.GetProperty("title").GetString());
            Assert.False(properties.TryGetProperty("details", out _));
            Assert.Equal(1, service.Count(LayerCatalog.Find("Libraries")!));
        }

        [Fact(DisplayName = "Layer service - features by id come in the order asked, in any case; an unknown id adds nothing")]
        public void Ids_MatchInAnyCaseInTheOrderAsked()
        {
            var reader = new Mock<IShapefileDataReaderService>();
            reader.Setup(r => r.GetFeatures()).Returns(new List<Feature>
            {
                District("LP-00099", "Brooklyn Heights Historic District"),
                District("LP-00768", "SoHo-Cast Iron Historic District"),
            });
            var service = new LayerService(_ => reader.Object);

            using var document = JsonDocument.Parse(service.GetGeoJson(LayerCatalog.Find("HistoricDistricts")!, ["lp-00768", "LP-09999", "LP-00099"]));

            var titles = document.RootElement.GetProperty("features").EnumerateArray()
                .Select(f => f.GetProperty("properties").GetProperty("title").GetString()).ToList();
            Assert.Equal(["SoHo-Cast Iron Historic District", "Brooklyn Heights Historic District"], titles);
        }

        [Fact(DisplayName = "Layer service - a layer without an id field can't be asked for ids")]
        public void Ids_NeedAnIdField()
        {
            var service = new LayerService(_ => Mock.Of<IShapefileDataReaderService>());

            Assert.Throws<ArgumentException>(() => service.GetGeoJson(LayerCatalog.Find("Libraries")!, ["x"]));
        }

        private static Feature District(string lpNumber, string name) =>
            new(Factory.CreatePolygon([new(-74.0, 40.7), new(-73.99, 40.7), new(-73.99, 40.71), new(-74.0, 40.7)]),
                new AttributesTable { { "lp_number", lpNumber }, { "area_name", name }, { "desdate", "" } });
    }
}
