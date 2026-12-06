using MicroService.Service.Interfaces;
using MicroService.Service.Models;
using MicroService.Service.Models.Enum.Attributes;
using MicroService.Test.Fixture;
using NetTopologySuite.Features;
using Xunit;

namespace MicroService.Test.Integration
{
    [Trait("Category", "Integration")]
    public class NeighborhoodTabulationAreasTest : IClassFixture<ShapeServiceFixture>
    {
        public IShapeService<NeighborhoodTabulationAreaShape> _service;

        private readonly ITestOutputHelper _testOutputHelper;

        public NeighborhoodTabulationAreasTest(ShapeServiceFixture fixture, ITestOutputHelper output)
        {
            _service = fixture.NeighborhoodTabulationAreasService;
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
        public void Get_Feature_Collection()
        {
            var sut = _service.GetFeatures();
            Assert.NotNull(sut);
            Assert.IsType<List<Feature>>(sut);
        }

        [InlineData(1006187, 232036, "Bronx", "BX01 Melrose-Mott Haven-Port Morris (CD 1 Approximation)")]
        [InlineData(1000443, 0239270, "Manhattan", "MN10 Harlem (CD 10 Equivalent)")]
        [Theory(DisplayName = "Get Geospatial Point Lookup")]
        public void Get_Geospatial_Point_Lookup(double x, double y, string expected, object expected2)
        {
            var sut = _service.GetFeatureLookup(x, y, Datum.Nad83);

            Assert.NotNull(sut);
            Assert.Equal(expected, sut.BoroName);
            Assert.Equal(expected2, sut.CDTAName);
        }

        [InlineData("1", "MN1202", "MN12 Washington Heights-Inwood (CD 12 Equivalent)")]
        [InlineData(1, "MN1202", "MN12 Washington Heights-Inwood (CD 12 Equivalent)")]
        [Theory(DisplayName = "Get Feature Attribute Lookup")]
        public void Get_Feature_Attribute_Lookup(object value1, object value2, string expected)
        {
            var attributes = new List<KeyValuePair<string, object>>
            {
                new("BoroCode", value1),
                new("NTA2020", value2),
            };

            var sut = _service.GetFeatureLookup(attributes);
            var result = sut.FirstOrDefault();

            Assert.NotNull(sut);
            Assert.Equal(expected, result?.CDTAName);
        }

        [InlineData("BK0103", "047", "BK01 Williamsburg-Greenpoint (CD 1 Equivalent)")]
        [Theory(DisplayName = "GetFeatureCollection returns expected feature collection")]
        public void GetFeatureCollection_ValidInput_ReturnsExpectedFeature(string value1, string value2, string expected)
        {
            // Arrange
            var attributes = new List<KeyValuePair<string, object>>
            {
                new("NTA2020", value1),
                new("CountyFIPS", value2),
            };

            // Act
            var sut = _service.GetFeatureCollection(attributes);
            var typedSut = Assert.IsType<FeatureCollection>(sut);
            var result = typedSut.Single();

            // Assert
            Assert.NotNull(sut);
            Assert.IsType<FeatureCollection>(sut);
            Assert.NotNull(result);

            Assert.Equal(expected, result.Attributes["CDTAName"]);
        }

        // Chatham Square (40.7136, -73.9982), in WGS84 degrees and in NY State Plane feet
        [InlineData(-73.9982, 40.7136, Datum.Wgs84)]
        [InlineData(984749.00, 199260.23, Datum.Nad83)]
        [Theory(DisplayName = "Chatham Square is in MN0301 Chinatown-Two Bridges with either datum")]
        public void Get_Geospatial_Point_Lookup_ChathamSquare(double x, double y, Datum datum)
        {
            var sut = _service.GetFeatureLookup(x, y, datum);

            Assert.NotNull(sut);
            Assert.Equal("MN0301", sut.NTA2020);
            Assert.Equal("Chinatown-Two Bridges", sut.NTAName);
            Assert.Equal("MN03", sut.CDTA2020);
        }

        [Fact(DisplayName = "The 2020 NTAs are the 262 areas, stored in WGS84 degrees")]
        public void Shape_IsWgs84With262Areas()
        {
            var features = _service.GetFeatures();

            Assert.Equal(262, features.Count);
            Assert.Equal(262, features.Select(f => f.Attributes["NTA2020"]).Distinct().Count());
            var bounds = _service.GetShapeProperties().Bounds;
            Assert.InRange(bounds.MinX, -74.3, -73.6);
            Assert.InRange(bounds.MaxY, 40.4, 41.0);
        }

        [InlineData(1006187, 732036)]
        [Theory(DisplayName = "Get Geospatial Point Lookup Not Found")]
        [Trait("Category", "Integration")]
        public void Get_Geospatial_Point_Lookup_Not_Found(double x, double y)
        {
            var sut = _service.GetFeatureLookup(x, y, Datum.Nad83);

            Assert.Null(sut);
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
