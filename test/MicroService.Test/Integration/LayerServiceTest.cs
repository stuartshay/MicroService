using MicroService.Service.Services.Base;
using MicroService.Service.Services.Layers;
using MicroService.Test.Fixture;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using Xunit;

namespace MicroService.Test.Integration
{
    [Trait("Category", "Integration")]
    public class LayerServiceTest : IClassFixture<ShapeServiceFixture>
    {
        private readonly ShapeServiceFixture _fixture;
        private readonly LayerService _service;

        public LayerServiceTest(ShapeServiceFixture fixture)
        {
            _fixture = fixture;
            _service = new LayerService(fixture.ServiceProvider.GetRequiredService<ShapefileDataReaderResolver>());
        }

        public static TheoryData<string> Layers => new(LayerCatalog.All.Select(l => l.Key));

        [Theory(DisplayName = "Layers - every layer is a registered shape whose title and detail fields exist")]
        [MemberData(nameof(Layers))]
        public void EveryLayer_ReadsFieldsTheShapeHas(string key)
        {
            var layer = LayerCatalog.Find(key)!;
            var feature = _fixture.ServiceProvider.GetRequiredService<ShapefileDataReaderResolver>()(key).GetFeatures().First();

            Assert.True(feature.Attributes.Exists(layer.TitleField), $"{key} has no {layer.TitleField}");
            Assert.All(layer.Details, d => Assert.True(feature.Attributes.Exists(d.Field), $"{key} has no {d.Field}"));
            Assert.True(layer.LabelField is null || feature.Attributes.Exists(layer.LabelField), $"{key} has no {layer.LabelField}");
            Assert.Matches("^#[0-9A-F]{6}$", layer.Color);
            // The service draws shapes as they are stored, so a layer must be WGS84
            Assert.Equal(MicroService.Service.Models.Enum.Attributes.Datum.Wgs84, ShapeRegistry.GetByKey(layer.Shape).Datum);
            Assert.True(_service.Count(layer) > 0);
        }

        [Fact(DisplayName = "Layers - a box returns the features that touch it, with a title and labelled details")]
        public void HistoricDistricts_InABox()
        {
            using var document = Features("HistoricDistricts", new LayerBox(-73.9990, 40.6930, -73.9930, 40.6970));

            var brooklynHeights = document.RootElement.GetProperty("features").EnumerateArray()
                .Single(f => f.GetProperty("properties").GetProperty("title").GetString() == "Brooklyn Heights Historic District");
            Assert.Equal("LP-00099", brooklynHeights.GetProperty("properties").GetProperty("details").GetProperty("LP number").GetString());
            Assert.Equal("Polygon", brooklynHeights.GetProperty("geometry").GetProperty("type").GetString());
        }

        [Fact(DisplayName = "Layers - points come back as points, rounded to 6 decimals, and only inside the box")]
        public void Libraries_InABox()
        {
            using var document = Features("Libraries", new LayerBox(-74.0010, 40.7330, -73.9970, 40.7360));

            var feature = Assert.Single(document.RootElement.GetProperty("features").EnumerateArray());
            Assert.Equal("Jefferson Market", feature.GetProperty("properties").GetProperty("title").GetString());
            Assert.Equal("NYPL", feature.GetProperty("properties").GetProperty("details").GetProperty("System").GetString());
            var coordinates = feature.GetProperty("geometry").GetProperty("coordinates");
            Assert.Equal(Math.Round(coordinates[0].GetDouble(), 6), coordinates[0].GetDouble());
        }

        [Fact(DisplayName = "Layers - a polygon whose envelope overlaps the box but whose outline doesn't is left out")]
        public void Polygons_MustTouchTheBox()
        {
            // In the Hudson off Midtown: inside Manhattan's envelope, outside Manhattan
            using var document = Features("BoroughBoundaries", new LayerBox(-74.015, 40.755, -74.014, 40.756));

            Assert.DoesNotContain(document.RootElement.GetProperty("features").EnumerateArray(),
                f => f.GetProperty("properties").GetProperty("title").GetString() == "Manhattan");
        }

        [Fact(DisplayName = "Layers - polygons are simplified, and a feature without details has none")]
        public void Boroughs_AreSimplified()
        {
            using var document = Features("BoroughBoundaries", new LayerBox(-74.02, 40.70, -73.93, 40.88));

            var manhattan = document.RootElement.GetProperty("features").EnumerateArray()
                .Single(f => f.GetProperty("properties").GetProperty("title").GetString() == "Manhattan");
            Assert.False(manhattan.GetProperty("properties").TryGetProperty("details", out _));
            var drawn = manhattan.GetProperty("geometry").GetProperty("coordinates").EnumerateArray().SelectMany(p => p.EnumerateArray()).Sum(r => r.GetArrayLength());
            var stored = _fixture.BoroughBoundariesService.GetFeatures().Single(f => Convert.ToInt32(f.Attributes["BoroCode"]) == 1).Geometry.NumPoints;
            Assert.InRange(drawn, 1, stored - 1);
        }

        [Fact(DisplayName = "Layers - cemetery sections carry the section as a label, and only layers with a label field have one")]
        public void CemeterySections_HaveLabels()
        {
            // Around Horace Greeley's lot, Section 35, Lot 2344
            using var document = Features("CemeterySections", new LayerBox(-73.9966, 40.6527, -73.9963, 40.6529));

            var greeley = document.RootElement.GetProperty("features").EnumerateArray()
                .Single(f => f.GetProperty("properties").GetProperty("label").GetString() == "35");
            Assert.Equal("Section 35", greeley.GetProperty("properties").GetProperty("title").GetString());
            Assert.Equal("Green-Wood Cemetery", greeley.GetProperty("properties").GetProperty("details").GetProperty("Cemetery").GetString());

            using var districts = Features("HistoricDistricts", new LayerBox(-73.9990, 40.6930, -73.9930, 40.6970));
            Assert.All(districts.RootElement.GetProperty("features").EnumerateArray(),
                f => Assert.False(f.GetProperty("properties").TryGetProperty("label", out _)));
        }

        [Fact(DisplayName = "Layers - bike routes come back as simplified lines with their lane, route and greenway")]
        public void BikeRoutes_AreLines()
        {
            // The Hudson River Greenway in Riverside Park, W 135th to W 145th Streets
            using var document = Features("BikeRoutes", new LayerBox(-73.962, 40.818, -73.952, 40.828));

            var features = document.RootElement.GetProperty("features").EnumerateArray().ToList();
            Assert.All(features, f => Assert.Contains(f.GetProperty("geometry").GetProperty("type").GetString(), LineTypes));
            var greenway = features.First(f => f.GetProperty("properties").GetProperty("title").GetString() == "HUDSON RIVER GREENWAY");
            var details = greenway.GetProperty("properties").GetProperty("details");
            Assert.Equal("Path or protected lane", details.GetProperty("Route").GetString());
            Assert.Equal("Manhattan Waterfront", details.GetProperty("Greenway").GetString());
            Assert.Equal("Two-way", details.GetProperty("Direction").GetString());

            // Lines are simplified like polygons: the box's lines have fewer points than the stored ones
            var box = new LayerBox(-73.962, 40.818, -73.952, 40.828).ToEnvelope();
            var stored = _fixture.ServiceProvider.GetRequiredService<ShapefileDataReaderResolver>()("BikeRoutes").GetFeatures()
                .Where(f => f.Geometry.EnvelopeInternal.Intersects(box)).Sum(f => f.Geometry.NumPoints);
            var drawn = features.Sum(f => Points(f.GetProperty("geometry")));
            Assert.InRange(drawn, 1, stored - 1);
        }

        [Fact(DisplayName = "Layers - park zones come back as polygons named for their park, with the zone, park and acres")]
        public void ParkZones_InABox()
        {
            // The Long Meadow in Prospect Park
            using var document = Features("ParkZones", new LayerBox(-73.9720, 40.6660, -73.9700, 40.6680));

            var features = document.RootElement.GetProperty("features").EnumerateArray().ToList();
            Assert.NotEmpty(features);
            Assert.All(features, f => Assert.Contains(f.GetProperty("geometry").GetProperty("type").GetString(), PolygonTypes));
            var details = features[0].GetProperty("properties").GetProperty("details");
            Assert.Equal("Prospect Park", details.GetProperty("Park").GetString());
            Assert.StartsWith("B073-", details.GetProperty("Zone").GetString());
            Assert.StartsWith("Prospect Park-", features[0].GetProperty("properties").GetProperty("title").GetString());
        }

        private static readonly string[] PolygonTypes = ["Polygon", "MultiPolygon"];

        private static readonly string[] LineTypes = ["LineString", "MultiLineString"];

        private static int Points(JsonElement geometry) => geometry.GetProperty("type").GetString() == "LineString"
            ? geometry.GetProperty("coordinates").GetArrayLength()
            : geometry.GetProperty("coordinates").EnumerateArray().Sum(line => line.GetArrayLength());

        private JsonDocument Features(string key, LayerBox box) => JsonDocument.Parse(_service.GetGeoJson(LayerCatalog.Find(key)!, box));
    }
}
