using MicroService.Service.Interfaces;
using MicroService.Service.Models;
using MicroService.Service.Models.Enum.Attributes;
using MicroService.Test.Fixture;
using NetTopologySuite.Features;
using Xunit;

namespace MicroService.Test.Integration
{
    [Trait("Category", "Integration")]
    public class NationalRegisterHistoricPlacesTest : IClassFixture<ShapeServiceFixture>
    {
        public IShapeService<NationalRegisterHistoricPlacesShape> _service;

        private static readonly string[] Positions = ["point", "polygon", "manual"];

        private readonly ITestOutputHelper _testOutputHelper;

        public NationalRegisterHistoricPlacesTest(ShapeServiceFixture fixture, ITestOutputHelper output)
        {
            _service = fixture.NationalRegisterHistoricPlacesService;
            _testOutputHelper = output;
        }

        [Fact(DisplayName = "Get Shape File Properties")]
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

            // Display summary information about the Dbase file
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
            // Arrange & Act 
            var sut = _service.GetFeatures();

            // Assert
            Assert.NotNull(sut);
            Assert.IsType<List<Feature>>(sut);

            var features = sut.Take(5);
            Assert.NotNull(features);
        }

        // Ocean Parkway, which the NPS drew as a polygon: its point is inside that polygon
        [InlineData(-73.9707651976, 40.6093344125, "Kings", "83001697")]
        [Theory(DisplayName = "Get Geospatial Point Lookup - WGS84")]
        [Trait("Category", "Integration")]
        public void Get_Geospatial_Point_Lookup_Wgs84(double longitude, double latitude, string expectedCounty, string expectedReferenceNumber)
        {
            var sut = _service.GetFeatureLookup(longitude, latitude, Datum.Wgs84);

            Assert.NotNull(sut);
            Assert.Equal(expectedCounty, sut.County);
            Assert.Equal(expectedReferenceNumber, sut.ReferenceNumber);
            Assert.Equal("Ocean Parkway", sut.ResourceName);
            Assert.Equal("Structure", sut.ResourceType);
            Assert.Equal("polygon", sut.Position);
            Assert.Equal(new DateTime(1983, 9, 8), sut.DateListed);
        }

        // The NPS has no listing date for 7 of them (2026-09 edition)
        [Fact(DisplayName = "Every New York State property has a reference number and a position, nearly all a listing date")]
        public void Every_Feature_Has_Reference_Date_And_Position()
        {
            var features = _service.GetFeatureList().ToList();

            Assert.True(features.Count > 6400, $"{features.Count} features");
            Assert.All(features, f =>
            {
                Assert.Matches("^[0-9]{8,9}$", f.ReferenceNumber);
                Assert.Contains(f.Position, Positions);
                // Inside New York State: the NPS has some positions far off (longitude -85.9, latitude 13.9)
                Assert.InRange(f.X, -79.8, -71.8);
                Assert.InRange(f.Y, 40.45, 45.05);
            });
            Assert.Equal(features.Count, features.Select(f => f.ReferenceNumber).Distinct().Count());
            Assert.True(features.Count(f => f.DateListed == default) < 20, "listing dates missing");
        }

        [InlineData("83001697", "Kings", "Ocean Parkway")]
        [Theory(DisplayName = "Get Feature Attribute Lookup")]
        public void Get_Feature_Attribute_Lookup(string referenceNumber, string county, string expectedResourceName)
        {
            // Arrange
            var attributes = new List<KeyValuePair<string, object>>
            {
                new("ReferenceNumber", referenceNumber),
                new("County", county),
            };

            // Act
            var sut = _service.GetFeatureLookup(attributes);
            var value = sut?.FirstOrDefault();

            // Assert
            Assert.NotNull(sut);
            Assert.Equal(expectedResourceName, value?.ResourceName);
            Assert.Equal(county, value?.County);
            Assert.Equal(referenceNumber, value?.ReferenceNumber);
            Assert.NotNull(value!.Geometry);
        }

        [InlineData("83001697", "Kings", "Ocean Parkway")]
        [Theory(DisplayName = "GetFeatureCollection returns expected feature collection")]
        public void GetFeatureCollection_ValidInput_ReturnsExpectedFeature(string referenceNumber, string county, string expectedResourceName)
        {
            // Arrange
            var attributes = new List<KeyValuePair<string, object>>
            {
                new("ReferenceNumber", referenceNumber),
                new("County", county),
            };

            // Act
            var sut = _service.GetFeatureCollection(attributes);
            var typedSut = Assert.IsType<FeatureCollection>(sut);
            var result = typedSut.Single();

            // Assert
            Assert.NotNull(sut);
            Assert.IsType<FeatureCollection>(sut);
            Assert.NotNull(result);

            Assert.Equal(expectedResourceName, result.Attributes["ResourceName"]);
            Assert.Equal(county, result.Attributes["County"]);
            Assert.Equal(referenceNumber, result.Attributes["ReferenceNumber"]);
            Assert.Equal("green", result.Attributes["ShapeColor"]);
        }

        // The NPS point is at longitude -85.9; scripts/national-register-positions.csv places it
        [Fact(DisplayName = "A property whose NPS point is wrong takes its corrected position")]
        public void Corrected_Position()
        {
            var sut = _service.GetFeatureLookup(-73.9178723, 40.6897526, Datum.Wgs84);

            Assert.NotNull(sut);
            Assert.Equal("100000812", sut.ReferenceNumber);
            Assert.Equal("manual", sut.Position);
            Assert.Equal("Kings", sut.County);
        }

        // The NPS point is in Manhattan, 9.6 km from the Bronx address; the CSV takes the Navigator pin
        [Fact(DisplayName = "A Bronx property whose NPS point is in another borough takes its corrected position")]
        public void Corrected_Position_Other_Borough()
        {
            var sut = _service.GetFeatureLookup(-73.9275, 40.8185, Datum.Wgs84);

            Assert.NotNull(sut);
            Assert.Equal("80002590", sut.ReferenceNumber);
            Assert.Equal("manual", sut.Position);
            Assert.Equal("Bronx", sut.County);
        }

        // NPS publishes no geometry for this listing; the CSV places it at 201 Varick Street
        [Fact(DisplayName = "A listing with no NPS geometry is placed from the positions file")]
        public void Listing_Without_Nps_Geometry()
        {
            var sut = _service.GetFeatureLookup(-74.006272, 40.728331, Datum.Wgs84);

            Assert.NotNull(sut);
            Assert.Equal("100000496", sut.ReferenceNumber);
            Assert.Equal("manual", sut.Position);
            Assert.Equal("New York", sut.County);
        }

        [InlineData(1006187, 732036)]
        [Theory(DisplayName = "Get Geospatial Point Lookup Not Found")]
        public void Get_Geospatial_Point_Lookup_Not_Found(double x, double y)
        {
            var sut = _service.GetFeatureLookup(x, y, Datum.Nad83);

            Assert.Null(sut);
        }

        [Fact]
        public void Get_Feature_List()
        {
            var sut = _service.GetFeatureList().ToList();

            Assert.NotNull(sut);
            Assert.NotEmpty(sut);
        }
    }
}
