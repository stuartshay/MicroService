using MicroService.Service.Services.Subway;
using MicroService.Test.Fixture;
using Microsoft.Extensions.Caching.Memory;
using NetTopologySuite.Geometries;
using System.Text.Json;
using Xunit;

namespace MicroService.Test.Unit
{
    [Trait("Category", "Unit")]
    public class SubwayOutlineServiceTest
    {
        private static readonly GeometryFactory Factory = new(new PrecisionModel(), 4326);

        // A platform of complex 7 (a square about 22 m across), a building of complex 8, and a closed
        // station with its track
        private const string Outlines = """
            {"type": "FeatureCollection", "attribution": "© OpenStreetMap contributors", "features": [
            {"type":"Feature","geometry":{"type":"Polygon","coordinates":[[[-74.0,40.0],[-73.9997,40.0],[-73.9997,40.0002],[-74.0,40.0002],[-74.0,40.0]]]},"properties":{"kind":"platform","name":"P","level":-1,"complexId":7,"osmId":"way/1","source":"OpenStreetMap","attribution":"© OpenStreetMap contributors"}},
            {"type":"Feature","geometry":{"type":"Polygon","coordinates":[[[-74.01,40.01],[-74.0097,40.01],[-74.0097,40.0102],[-74.01,40.0102],[-74.01,40.01]]]},"properties":{"kind":"building","name":null,"level":null,"complexId":8,"osmId":"way/2","source":"OpenStreetMap","attribution":"© OpenStreetMap contributors"}},
            {"type":"Feature","geometry":{"type":"LineString","coordinates":[[-74.0,40.0005],[-73.999,40.0005]]},"properties":{"kind":"track","name":"Closed","level":-2,"complexId":null,"osmId":"way/3","wikidata":"Q1","source":"OpenStreetMap","attribution":"© OpenStreetMap contributors"}},
            {"type":"Feature","geometry":{"type":"Point","coordinates":[-73.9995,40.0006]},"properties":{"kind":"closedStation","name":"Closed","level":null,"complexId":null,"osmId":"node/4","wikidata":"Q1","source":"OpenStreetMap","attribution":"© OpenStreetMap contributors"}}
            ]}
            """;

        [Fact(DisplayName = "Subway outlines - parse reads each feature's kind, complex and geometry")]
        public void Parse_KindComplexAndGeometry()
        {
            var outlines = SubwayOutlineService.Parse(Outlines);

            Assert.Equal(["platform", "building", "track", "closedStation"], outlines.Select(o => o.Kind));
            Assert.Equal([7, 8, null, null], outlines.Select(o => o.ComplexId));
            Assert.IsType<Polygon>(outlines[0].Geometry);
            Assert.IsType<LineString>(outlines[2].Geometry);
            Assert.IsType<Point>(outlines[3].Geometry);
        }

        [Fact(DisplayName = "Subway outlines - distance is 0 inside a polygon and metres outside")]
        public void DistanceMetres_InsideAndOutside()
        {
            var polygon = SubwayOutlineService.Parse(Outlines)[0].Geometry;

            Assert.Equal(0, SubwayOutlineService.DistanceMetres(polygon, 40.0001, -73.9999));
            // 0.001 degrees of latitude north of the square's edge: about 111 m
            Assert.Equal(111.2, SubwayOutlineService.DistanceMetres(polygon, 40.0012, -73.9999), 0);
            Assert.Equal(0, SubwayOutlineService.DistanceMetres(Factory.CreatePoint(new Coordinate(-74, 40)), 40, -74));
        }

        [Fact(DisplayName = "Subway outlines - complexes returns platforms and buildings only, by complex")]
        public void GetByComplexes_PlatformsAndBuildings()
        {
            WithOutlines(service =>
            {
                using var document = JsonDocument.Parse(service.GetByComplexesGeoJson([8, 7, 99]));

                Assert.Equal("© OpenStreetMap contributors", document.RootElement.GetProperty("attribution").GetString());
                Assert.Equal("ODbL-1.0", document.RootElement.GetProperty("license").GetString());
                Assert.Equal(["way/1", "way/2"], OsmIds(document));
            });
        }

        [Fact(DisplayName = "Subway outlines - near returns every kind within the radius, nearest first")]
        public void GetNear_EveryKindNearestFirst()
        {
            WithOutlines(service =>
            {
                // 0.0006 degrees north of the platform's corner: the station 9 m, the track 11 m, the platform 45 m
                using var near = JsonDocument.Parse(service.GetNearGeoJson(40.0006, -73.9996, 50));
                using var narrow = JsonDocument.Parse(service.GetNearGeoJson(40.0006, -73.9996, 20));

                Assert.Equal(["node/4", "way/3", "way/1"], OsmIds(near));
                Assert.Equal(["node/4", "way/3"], OsmIds(narrow));

                // The feature as the file has it
                var station = near.RootElement.GetProperty("features")[0];
                Assert.Equal("Q1", station.GetProperty("properties").GetProperty("wikidata").GetString());
                Assert.Equal(-73.9995, station.GetProperty("geometry").GetProperty("coordinates")[0].GetDouble());
            });
        }

        [Theory(DisplayName = "Subway outlines - a file that isn't a FeatureCollection of outlines is refused")]
        [InlineData("null", "not a GeoJSON FeatureCollection")]
        [InlineData("{}", "no features")]
        [InlineData("""{"features":[{"type":"Feature","geometry":{"type":"Point","coordinates":[-74,40]}}]}""", "no properties")]
        [InlineData("""{"features":[{"type":"Feature","geometry":null,"properties":{"osmId":"node/1"}}]}""", "node/1 has no geometry")]
        public void Parse_RefusesBadFiles(string json, string message)
        {
            var exception = Assert.Throws<InvalidDataException>(() => SubwayOutlineService.Parse(json));

            Assert.Contains(message, exception.Message, StringComparison.Ordinal);
        }

        [Fact(DisplayName = "Subway outlines - a feature without a kind or complex parses with none")]
        public void Parse_NoKindOrComplex()
        {
            var outline = Assert.Single(SubwayOutlineService.Parse("""{"features":[{"type":"Feature","geometry":{"type":"Point","coordinates":[-74,40]},"properties":{}}]}"""));

            Assert.Equal(string.Empty, outline.Kind);
            Assert.Null(outline.ComplexId);
        }

        [Theory(DisplayName = "Subway outlines - near skips outlines whose box is farther than the radius on any side")]
        [InlineData(40.0001, -74.0010)]
        [InlineData(40.0001, -73.9980)]
        [InlineData(39.9990, -73.9999)]
        [InlineData(40.0020, -73.9999)]
        public void GetNear_OutsideTheBox(double latitude, double longitude)
        {
            WithOutlines(service =>
            {
                using var document = JsonDocument.Parse(service.GetNearGeoJson(latitude, longitude, 5));

                Assert.Empty(OsmIds(document));
            });
        }

        [Fact(DisplayName = "Subway outlines - the service needs a cache")]
        public void Constructor_RequiresACache()
        {
            Assert.Throws<ArgumentNullException>(() => new SubwayOutlineService(RepositoryFiles.Options(), null!));
        }

        [Fact(DisplayName = "Subway outlines - the service needs the shape root")]
        public void Constructor_RequiresTheShapeRoot()
        {
            var options = Microsoft.Extensions.Options.Options.Create(new MicroService.Service.Configuration.ApplicationOptions());

            var exception = Assert.Throws<InvalidOperationException>(() => new SubwayOutlineService(options, new MemoryCache(new MemoryCacheOptions())));

            Assert.Contains("ShapeConfiguration:ShapeRootDirectory", exception.Message);
        }

        private static List<string?> OsmIds(JsonDocument document) =>
            document.RootElement.GetProperty("features").EnumerateArray()
                .Select(f => f.GetProperty("properties").GetProperty("osmId").GetString())
                .ToList();

        private static void WithOutlines(Action<SubwayOutlineService> test)
        {
            var root = Directory.CreateTempSubdirectory("outline-root-");
            try
            {
                var folder = Directory.CreateDirectory(Path.Join(root.FullName, SubwayOutlineService.Folder));
                File.WriteAllText(Path.Join(folder.FullName, SubwayOutlineService.FileName), Outlines);
                using var cache = new MemoryCache(new MemoryCacheOptions());

                test(new SubwayOutlineService(RepositoryFiles.Options(root.FullName), cache));
            }
            finally
            {
                root.Delete(recursive: true);
            }
        }
    }
}
