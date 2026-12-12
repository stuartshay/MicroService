using MicroService.Service.Interfaces;
using MicroService.Service.Models;
using MicroService.Service.Models.Enum.Attributes;
using MicroService.Test.Fixture;
using NetTopologySuite.Features;
using Xunit;

namespace MicroService.Test.Integration
{
    [Trait("Category", "Integration")]
    public class IndividualLandmarkSiteServiceTest : IClassFixture<ShapeServiceFixture>
    {
        public IShapeService<IndividualLandmarkSiteShape> _service;

        private readonly ITestOutputHelper _testOutputHelper;

        public IndividualLandmarkSiteServiceTest(ShapeServiceFixture fixture, ITestOutputHelper output)
        {
            _service = fixture.IndividualLandmarkSiteService;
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

            //Display summary information about the Dbase file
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

        [Fact(DisplayName = "Get Feature List")]
        public void Get_Feature_List()
        {
            var sut = _service.GetFeatureList().ToList();
            Assert.NotNull(sut);
            Assert.NotEmpty(sut);
        }

        [InlineData(987615.655217366, 211953.9590513381, "Hotel Martinique", "MN")]
        [Theory(DisplayName = "Get Geospatial Point Lookup -NAD83")]
        public void Get_Geospatial_Point_Lookup(double x, double y, string expected, object expected2)
        {
            var sut = _service.GetFeatureLookup(x, y, Datum.Nad83);

            Assert.NotNull(sut);
            Assert.Equal(expected, sut.AreaName);
            Assert.Equal(expected2, sut.BoroName);
        }

        [InlineData(1006187, 732036)]
        [Theory(DisplayName = "Get Geospatial Point Lookup Not Found")]
        public void Get_Geospatial_Point_Lookup_Not_Found(double x, double y)
        {
            var sut = _service.GetFeatureLookup(x, y, Datum.Nad83);

            Assert.Null(sut);
        }

        [InlineData("LP-00001", "3079170009", "Pieter Claesen Wyckoff House")]
        [InlineData("LP-00010", "1005450040", "428 Lafayette Street Building")]
        // Designated 2026-04-07: from the 2026 refresh of the city's file (buis-pvji)
        [InlineData("LP-02696", "3001741201", "Public School 15 Annex")]
        // The amendment the city's file now lists as LP-00317; kept under the number CoreDataStore uses
        [InlineData("LP-00317A", "1019570140", "Alexander Hamilton House, the Grange, Amendment to Landmark Site")]
        [Theory(DisplayName = "Get Feature Attribute Lookup")]
        public void Get_Feature_Attribute_Lookup(object value1, object value2, string expected)
        {
            var attributes = new List<KeyValuePair<string, object>>
            {
                new("LPNumber", value1),
                new("BBL", value2),
            };

            var sut = _service.GetFeatureLookup(attributes);
            var result = sut.FirstOrDefault();

            Assert.NotNull(sut);
            Assert.Equal(expected, result?.AreaName);
        }

        [Fact(DisplayName = "A site designated in 2026 reads with the old file's field names")]
        public void Refreshed_Site_Maps_The_Renamed_Fields()
        {
            var attributes = new List<KeyValuePair<string, object>> { new("LPNumber", "LP-02696") };

            var result = Assert.Single(_service.GetFeatureLookup(attributes));

            Assert.Equal("Individual Landmark", result.LandmarkType);
            Assert.Equal("Designated", result.DesignationStatus);
            Assert.Equal("Borough of Brooklyn, Tax Map Block 174, Lot 1201", result.SiteDesignation);
            Assert.Contains("2026", result.DesignationDate, StringComparison.Ordinal);
        }

        [InlineData("LP-00001", "3079170009", "Pieter Claesen Wyckoff House")]
        [InlineData("LP-00010", "1005450040", "428 Lafayette Street Building")]
        [Theory(DisplayName = "GetFeatureCollection returns expected feature collection")]
        public void GetFeatureCollection_ValidInput_ReturnsExpectedFeature(string value1, string value2, string expected)
        {
            // Arrange
            var attributes = new List<KeyValuePair<string, object>>
            {
                new("LPNumber", value1),
                new("BBL", value2),
            };

            // Act
            var sut = _service.GetFeatureCollection(attributes);
            var typedSut = Assert.IsType<FeatureCollection>(sut);
            var result = typedSut.Single();

            // Assert
            Assert.NotNull(sut);
            Assert.IsType<FeatureCollection>(sut);
            Assert.NotNull(result);

            Assert.Equal(expected, result.Attributes["AreaName"]);
        }
    }
}
