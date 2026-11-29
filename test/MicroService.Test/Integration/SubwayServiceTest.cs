using MicroService.Service.Interfaces;
using MicroService.Service.Models;
using MicroService.Service.Models.Enum.Attributes;
using MicroService.Service.Models.FlatFileModels;
using MicroService.Service.Services.FlatFileService;
using MicroService.Test.Fixture;
using NetTopologySuite.Features;
using NetTopologySuite.Geometries;
using Xunit;

namespace MicroService.Test.Integration
{
    [Trait("Category", "Integration")]
    public class SubwayServiceTest : IClassFixture<ShapeServiceFixture>
    {
        public IShapeService<SubwayShape> _service;
        public IPointService<SubwayShape> _pointService;

        private readonly ITestOutputHelper _testOutputHelper;

        public SubwayServiceTest(ShapeServiceFixture fixture, ITestOutputHelper output)
        {
            _service = fixture.SubwayService;
            _pointService = fixture.SubwayPointService;
            _testOutputHelper = output;
        }

        [Fact(DisplayName = "Get Shape File Properties")]
        [Trait("Category", "Integration")]
        public void Get_Shape_Properties()
        {
            var sut = _service.GetShapeProperties();
            Assert.NotNull(sut);

            _testOutputHelper.WriteLine($"Shape type: {sut.ShapeType}");

            //Display the min and max bounds of the shapefile
            var bounds = sut.Bounds;
            _testOutputHelper.WriteLine($"Min bounds: ({bounds.MinX},{bounds.MinY})");
            _testOutputHelper.WriteLine($"Max bounds: ({bounds.MaxX},{bounds.MaxY})");
        }

        [Fact(DisplayName = "Get Shape File Database Properties")]
        [Trait("Category", "Integration")]
        public void Get_Shape_Database_Properties()
        {
            var sut = _service.GetShapeDatabaseProperties();
            Assert.NotNull(sut);

            //Display summary information about the Shape file
            _testOutputHelper.WriteLine("Dbase info");
            _testOutputHelper.WriteLine($"{sut.Fields.Length} Columns, {sut.NumRecords} Records");

            for (int i = 0; i < sut.NumFields; i++)
            {
                var fldDescriptor = sut.Fields[i];
                _testOutputHelper.WriteLine($"   {fldDescriptor.Name} {fldDescriptor.DbaseType}");
            }
        }

        [Fact(DisplayName = "Get Feature Collection")]
        [Trait("Category", "Integration")]
        public void Get_Feature_Collection()
        {
            var sut = _service.GetFeatures();
            Assert.NotNull(sut);
            Assert.IsType<List<Feature>>(sut);
        }

        // The nearest MTA entrance (Subway Entrances and Exits: 2024) to three street corners
        [InlineData(1006187, 232036, "Brook Av", "6")]
        [InlineData(1000443, 0239270, "145 St", "A C B D")]
        [InlineData(1021192.9426658918, 212550.01741990919, "Junction Blvd", "7")]
        [Theory(DisplayName = "Get Geospatial Point Lookup")]
        public void Get_Geospatial_Point_Lookup(double x, double y, string expected, string expectedRoutes)
        {
            var sut = _service.GetFeatureLookup(x, y, Datum.Nad83);

            Assert.NotNull(sut);
            Assert.Equal(expected, sut.StopName);
            Assert.Equal(expectedRoutes, sut.Routes);
        }

        // The same three corners in WGS84: the entrances are stored in WGS84, so the
        // point is used as is. Before the fix it was converted as if it were NAD83, and
        // the nearest entrance came back degrees away; these corners are under 500 m off
        [InlineData(-73.92076219549662, 40.80353391080077, "Brook Av", 376)]
        [InlineData(-73.94149242005939, 40.823401612098436, "145 St", 151)]
        [InlineData(-73.866667, 40.7500000809719, "Junction Blvd", 451)]
        [Theory(DisplayName = "Get Geospatial Point Lookup in WGS84")]
        public void Get_Geospatial_Point_Lookup_Wgs84(double x, double y, string expected, int expectedStationId)
        {
            var sut = _service.GetFeatureLookup(x, y, Datum.Wgs84);

            Assert.NotNull(sut);
            Assert.Equal(expected, sut.StopName);
            Assert.Equal(expectedStationId, sut.StationId);
            Assert.True(sut.Distance < 0.005, $"nearest entrance is {sut.Distance} degrees away");
        }

        [Fact(DisplayName = "Get Feature Attribute Lookup")]
        public void Get_Feature_Attribute_Lookup()
        {
            var attributes = new List<KeyValuePair<string, object>>
            {
                 new("StopName", "Junction Blvd"),
            };

            var sut = _service.GetFeatureLookup(attributes).ToList();

            Assert.NotEmpty(sut);
            Assert.All(sut, entrance => Assert.Equal(451, entrance.StationId));
        }

        [Fact(DisplayName = "Get Feature Attribute Lookup by Complex Id")]
        public void Get_Feature_Attribute_Lookup_By_Complex_Id()
        {
            // Cathedral Pkwy (110 St) on the 1: a number attribute, as the request's text converts to it
            var attributes = new List<KeyValuePair<string, object>>
            {
                 new("ComplexId", "308"),
            };

            var sut = _service.GetFeatureLookup(attributes).ToList();

            Assert.Equal(3, sut.Count);
            Assert.All(sut, entrance => Assert.Equal("Cathedral Pkwy (110 St)", entrance.StopName));
        }

        [Fact(DisplayName = "GetFeatureCollection returns expected feature collection")]
        public void GetFeatureCollection_ValidInput_ReturnsExpectedFeature()
        {
            // Arrange: the 1's Cathedral Pkwy (110 St), not the B and C's of the same name
            var attributes = new List<KeyValuePair<string, object>>
            {
                new("StopName", "Cathedral Pkwy (110 St)"),
                new("Line", "Broadway - 7Av"),
            };

            // Act
            var sut = _service.GetFeatureCollection(attributes);
            var typedSut = Assert.IsType<FeatureCollection>(sut);

            // Assert
            Assert.Equal(3, typedSut.Count);
            Assert.All(typedSut, feature => Assert.Equal(308, feature.Attributes["ComplexId"]));
            Assert.All(typedSut, feature => Assert.Equal("1", feature.Attributes["Routes"]));
        }

        [Fact(DisplayName = "Every entrance's station is in Stations.csv, with the same complex")]
        public void Entrances_Match_The_Station_List()
        {
            // complexes= on /api/v1/Subway/entrances takes the stations endpoint's complexId, so each
            // entrance must carry its station's complex (refresh-shapes.py corrects the export's strays)
            // A station with two GTFS stops (145 St: A12 and D13) has a row for each, in one complex
            var stations = new StationFlatFileService(RepositoryFiles.Options()).GetAll()
                .Cast<StationFlatFile>()
                .GroupBy(s => s.StationId)
                .ToDictionary(g => g.Key, g => g.First());

            var entrances = _service.GetFeatureList().ToList();

            Assert.Equal(2120, entrances.Count);
            Assert.All(entrances, entrance =>
            {
                Assert.True(stations.TryGetValue(entrance.StationId, out var station), $"station {entrance.StationId} is not in Stations.csv");
                Assert.Equal(station!.ComplexId, entrance.ComplexId);
            });
        }

        [Fact(DisplayName = "61 St-Woodside's entrances, its elevator too, are in its own complex")]
        public void Woodside_Entrances_Are_In_Its_Complex()
        {
            // The export put five of them in complexes 457-461
            var woodside = _service.GetFeatureList().Where(e => e.StopName == "61 St-Woodside").ToList();

            Assert.NotEmpty(woodside);
            Assert.All(woodside, e => Assert.Equal(456, e.ComplexId));
            Assert.Contains(woodside, e => e.EntranceType == "Elevator");
            Assert.DoesNotContain(_service.GetFeatureList(), e => e.ComplexId == 457 && e.StopName != "52 St");
        }

        [Fact]
        public void FindPointsByRadius_ReturnsPointsWithinRadius()
        {
            // Arrange: the subway entrances are WGS84, so the centre is (longitude, latitude)
            // and the radius is in degrees (0.002 degrees is roughly 170-220 m).
            // Lexington Ave & 68th St, at the 68 St-Hunter College station.
            var centerPoint = new Point(-73.964, 40.768);
            const double radius = 0.002;

            // Act
            var pointsWithinRadius = _pointService.FindPointsByRadius(centerPoint, radius);

            // Assert
            Assert.NotEmpty(pointsWithinRadius);
            Assert.True(pointsWithinRadius.Count < _service.GetFeatures().Count);
            Assert.All(pointsWithinRadius, point => Assert.True(centerPoint.Distance(point) <= radius));
        }

        [Fact]
        public void Get_Feature_List()
        {
            var sut = _service.GetFeatureList().ToList();

            Assert.NotEmpty(sut);
            Assert.NotNull(sut);
        }
    }
}
