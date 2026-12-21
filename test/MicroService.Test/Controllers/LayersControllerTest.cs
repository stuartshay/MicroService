using MicroService.Test.Extensions;
using System.Net;
using System.Text.Json;
using Xunit;

namespace MicroService.Test.Controllers
{
    /// <summary>
    /// /api/v1/Layers through the real Web API (Program.cs) in memory.
    /// </summary>
    [Trait("Category", "Integration")]
    public class LayersControllerTest : IClassFixture<CorsPipelineTest.ApiFactory>
    {
        private readonly CorsPipelineTest.ApiFactory _factory;

        public LayersControllerTest(CorsPipelineTest.ApiFactory factory)
        {
            _factory = factory;
        }

        [Fact(DisplayName = "Layers API - the list has every layer with its color, source date and feature count")]
        public async Task List()
        {
            using var response = await GetAsync("/api/v1/Layers");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("public, max-age=86400", response.Headers.CacheControl?.ToString());
            using var document = await ReadJsonAsync(response);
            var layers = document.RootElement.EnumerateArray().ToList();
            Assert.Equal(11, layers.Count);
            var sections = layers.Single(l => l.GetProperty("key").GetString() == "CemeterySections");
            Assert.Equal(227, sections.GetProperty("features").GetInt32());
            Assert.Equal("Green-Wood Cemetery (Alliance for Public Gardens GIS)", sections.GetProperty("source").GetString());
            var libraries = layers.Single(l => l.GetProperty("key").GetString() == "Libraries");
            Assert.Equal("point", libraries.GetProperty("geometry").GetString());
            Assert.Equal("2016-06-22", libraries.GetProperty("dataUpdated").GetString());
            Assert.Equal(216, libraries.GetProperty("features").GetInt32());
            Assert.Equal(JsonValueKind.Null, libraries.GetProperty("idField").ValueKind);
            var areas = layers.Single(l => l.GetProperty("key").GetString() == "NeighborhoodTabulationAreas");
            Assert.Equal(262, areas.GetProperty("features").GetInt32());
            Assert.Equal("#0E7490", areas.GetProperty("color").GetString());
            Assert.Equal("NYC Open Data 9nt8-h7nd", areas.GetProperty("source").GetString());
            Assert.Equal("NTA2020", areas.GetProperty("idField").GetString());
            var bikes = layers.Single(l => l.GetProperty("key").GetString() == "BikeRoutes");
            Assert.Equal("line", bikes.GetProperty("geometry").GetString());
            Assert.Equal(4532, bikes.GetProperty("features").GetInt32());
            Assert.Equal("NYC Open Data mzxg-pwib", bikes.GetProperty("source").GetString());
            var zones = layers.Single(l => l.GetProperty("key").GetString() == "ParkZones");
            Assert.Equal("polygon", zones.GetProperty("geometry").GetString());
            Assert.Equal(933, zones.GetProperty("features").GetInt32());
            Assert.Equal("#CA8A04", zones.GetProperty("color").GetString());
            Assert.Equal("NYC Open Data 4j29-i5ry", zones.GetProperty("source").GetString());
        }

        [Fact(DisplayName = "Layers API - an NTA by its code is one WGS84 feature with its name, code and CDTA")]
        public async Task Features_ById_Nta()
        {
            using var response = await GetAsync("/api/v1/Layers/NeighborhoodTabulationAreas?ids=MN0301");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/geo+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("public, max-age=86400", response.Headers.CacheControl?.ToString());
            using var document = await ReadJsonAsync(response);
            var feature = Assert.Single(document.RootElement.GetProperty("features").EnumerateArray());
            var properties = feature.GetProperty("properties");
            Assert.Equal("Chinatown-Two Bridges", properties.GetProperty("title").GetString());
            Assert.Equal("MN0301", properties.GetProperty("details").GetProperty("NTA code").GetString());
            Assert.Equal("MN03 Lower East Side-Chinatown (CD 3 Equivalent)", properties.GetProperty("details").GetProperty("CDTA").GetString());
            // Degrees, around Chinatown
            var points = Points(feature.GetProperty("geometry")).ToList();
            Assert.All(points, p => Assert.InRange(p.X, -74.01, -73.97));
            Assert.All(points, p => Assert.InRange(p.Y, 40.70, 40.73));
        }

        [Fact(DisplayName = "Layers API - historic districts by LP number in any case; an unknown id adds nothing")]
        public async Task Features_ById_HistoricDistricts()
        {
            using var response = await GetAsync("/api/v1/Layers/HistoricDistricts?ids=lp-00768,LP-99999");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = await ReadJsonAsync(response);
            var feature = Assert.Single(document.RootElement.GetProperty("features").EnumerateArray());
            Assert.Equal("SoHo-Cast Iron Historic District", feature.GetProperty("properties").GetProperty("title").GetString());
            Assert.Equal("LP-00768", feature.GetProperty("properties").GetProperty("details").GetProperty("LP number").GetString());
        }

        [Theory(DisplayName = "FeatureService - Chatham Square's NTA is MN0301 Chinatown-Two Bridges with either datum")]
        [InlineData("X=-73.9982&Y=40.7136&Datum=Wgs84")]
        [InlineData("X=984749.00&Y=199260.23&Datum=Nad83")]
        public async Task GeospatialLookup_ChathamSquare(string point)
        {
            using var response = await GetAsync($"/api/v1/FeatureService/geospatiallookup?{point}&Type=NeighborhoodTabulationAreas");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = await ReadJsonAsync(response);
            Assert.Equal("MN0301", document.RootElement.GetProperty("ntA2020").GetString());
            Assert.Equal("Chinatown-Two Bridges", document.RootElement.GetProperty("ntaName").GetString());
        }

        [Theory(DisplayName = "Layers API - ids on a layer without ids, too many, empty, malformed or with a bbox is 400")]
        [InlineData("/api/v1/Layers/Libraries?ids=Jefferson")]
        [InlineData("/api/v1/Layers/NeighborhoodTabulationAreas?ids=MN0101,MN0102,MN0201,MN0202,MN0203,MN0301,MN0302,MN0303,MN0401,MN0402,MN0501")]
        [InlineData("/api/v1/Layers/NeighborhoodTabulationAreas?ids=")]
        [InlineData("/api/v1/Layers/NeighborhoodTabulationAreas?ids=MN0301,")]
        [InlineData("/api/v1/Layers/NeighborhoodTabulationAreas?ids=MN%200301")]
        [InlineData("/api/v1/Layers/NeighborhoodTabulationAreas?ids=MN0301&bbox=-74,40.7,-73.9,40.8")]
        public async Task Features_ById_Errors(string uri)
        {
            using var response = await GetAsync(uri);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Null(response.Headers.CacheControl);
            using var problem = await ReadJsonAsync(response);
            Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("ids", out _));
        }

        [Fact(DisplayName = "Layers API - a layer's features in a box are GeoJSON, cacheable for a day")]
        public async Task Features()
        {
            using var response = await GetAsync("/api/v1/Layers/historicdistricts?bbox=-73.999,40.693,-73.993,40.697");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/geo+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("public, max-age=86400", response.Headers.CacheControl?.ToString());
            using var document = await ReadJsonAsync(response);
            Assert.Contains(document.RootElement.GetProperty("features").EnumerateArray(),
                f => f.GetProperty("properties").GetProperty("title").GetString() == "Brooklyn Heights Historic District");
        }

        [Fact(DisplayName = "Layers API - an unknown layer is 404, a bad box 400 with the field")]
        public async Task Errors()
        {
            using var unknown = await GetAsync("/api/v1/Layers/Subway?bbox=-74,40.7,-73.9,40.8");
            using var bad = await GetAsync("/api/v1/Layers/Libraries?bbox=-74,40.7");
            using var missing = await GetAsync("/api/v1/Layers/Libraries");

            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
            Assert.Null(bad.Headers.CacheControl);
            using var problem = await ReadJsonAsync(bad);
            Assert.True(problem.RootElement.GetProperty("errors").TryGetProperty("bbox", out _));
        }

        private static IEnumerable<(double X, double Y)> Points(JsonElement geometry)
        {
            var stack = new Stack<JsonElement>([geometry.GetProperty("coordinates")]);
            while (stack.Count > 0)
            {
                var element = stack.Pop();
                if (element[0].ValueKind == JsonValueKind.Number)
                {
                    yield return (element[0].GetDouble(), element[1].GetDouble());
                    continue;
                }

                foreach (var child in element.EnumerateArray())
                {
                    stack.Push(child);
                }
            }
        }

        private async Task<HttpResponseMessage> GetAsync(string uri)
        {
            using var client = _factory.CreateClient();
            return await client.GetAsync(uri, TestContext.Current.CancellationToken);
        }

        private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
            await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken), cancellationToken: TestContext.Current.CancellationToken);
    }
}
