using MicroService.Service.Services.Streets;
using MicroService.Test.Unit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Text.Json;
using Xunit;

namespace MicroService.Test.Controllers
{
    /// <summary>
    /// /api/v1/Streets through the real Web API (Program.cs) in memory, with a made-up Street Centerline.
    /// </summary>
    [Trait("Category", "Integration")]
    public class StreetsControllerTest : IClassFixture<StreetsControllerTest.ApiFactory>
    {
        // 7 m along the made-up avenue, 30 m deep
        private static readonly string Lot = JsonSerializer.Serialize(new
        {
            type = "Polygon",
            coordinates = new[] { new[] { FakeCenterline.At(15, 1100), FakeCenterline.At(45, 1100), FakeCenterline.At(45, 1107), FakeCenterline.At(15, 1107), FakeCenterline.At(15, 1100) } },
        });

        private readonly ApiFactory _factory;

        public StreetsControllerTest(ApiFactory factory)
        {
            _factory = factory;
        }

        [Fact(DisplayName = "Streets API - lines are GeoJSON with common spellings converted, cacheable for a day")]
        public async Task Lines()
        {
            using var response = await GetAsync(_factory, "/api/v1/Streets/lines?names=Fifth Avenue,5th Ave,West 42nd Street&borough=mn");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/geo+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("public, max-age=86400", response.Headers.CacheControl?.ToString());

            using var document = await ReadJsonAsync(response);
            var names = document.RootElement.GetProperty("features").EnumerateArray()
                .Select(f => f.GetProperty("properties").GetProperty("name").GetString());
            Assert.Equal(["5 AVE", "WEST 42 ST"], names);
        }

        [Fact(DisplayName = "Streets API - two spellings of one street draw it once")]
        public async Task Lines_OneLinePerStreet()
        {
            using var response = await GetAsync(_factory, "/api/v1/Streets/lines?names=W 42 ST,West 42nd Street&borough=MN");

            using var document = await ReadJsonAsync(response);
            Assert.Single(document.RootElement.GetProperty("features").EnumerateArray());
        }

        [Fact(DisplayName = "Streets API - with places, each street keeps the stretch along them and counts them")]
        public async Task Lines_WithPlaces()
        {
            var (lat1, lon1) = FakeCenterline.North(1000);
            var (lat2, lon2) = FakeCenterline.North(3000);
            using var response = await GetAsync(_factory, $"/api/v1/Streets/lines?names=5 AVE&borough=MN&places={lat1:F6},{lon1:F6};{lat2:F6},{lon2:F6}&margin=200");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = await ReadJsonAsync(response);
            var feature = Assert.Single(document.RootElement.GetProperty("features").EnumerateArray());
            Assert.Equal(2, feature.GetProperty("properties").GetProperty("places").GetInt32());
        }

        [Theory(DisplayName = "Streets API - bad lines requests are 400 with the field in error")]
        [InlineData("/api/v1/Streets/lines?borough=MN", "names")]
        [InlineData("/api/v1/Streets/lines?names=1,2,3,4,5,6,7,8,9,10,11&borough=MN", "names")]
        [InlineData("/api/v1/Streets/lines?names=5 AVE%25&borough=MN", "names")]
        [InlineData("/api/v1/Streets/lines?names=5 AVE", "borough")]
        [InlineData("/api/v1/Streets/lines?names=5 AVE&borough=NJ", "borough")]
        [InlineData("/api/v1/Streets/lines?names=5 AVE&borough=MN&simplify=51", "simplify")]
        [InlineData("/api/v1/Streets/lines?names=5 AVE&borough=MN&simplify=-1", "simplify")]
        [InlineData("/api/v1/Streets/lines?names=5 AVE&borough=MN&simplify=NaN", "simplify")]
        [InlineData("/api/v1/Streets/lines?names=5 AVE&borough=MN&places=40.75,-73.98&margin=-1", "margin")]
        [InlineData("/api/v1/Streets/lines?names=5 AVE&borough=MN&places=40.75,-73.98&margin=NaN", "margin")]
        [InlineData("/api/v1/Streets/lines?names=5 AVE&borough=MN&places=40.75,-73.98&radius=NaN", "radius")]
        [InlineData("/api/v1/Streets/lines?names=5 AVE&borough=MN&places=x", "places")]
        [InlineData("/api/v1/Streets/lines?names=5 AVE&borough=MN&places=40.75,-73.98&radius=5", "radius")]
        [InlineData("/api/v1/Streets/lines?names=5 AVE&borough=MN&places=40.75,-73.98&margin=2001", "margin")]
        public async Task Lines_BadRequest(string uri, string field)
        {
            using var response = await GetAsync(_factory, uri);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Null(response.Headers.CacheControl);
            using var document = await ReadJsonAsync(response);
            Assert.True(document.RootElement.GetProperty("errors").TryGetProperty(field, out _), $"No error for {field}");
        }

        [Fact(DisplayName = "Streets API - search lists matching names with their borough")]
        public async Task Search()
        {
            using var response = await GetAsync(_factory, "/api/v1/Streets/search?q=fifth avenue&borough=MN");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("public, max-age=86400", response.Headers.CacheControl?.ToString());
            using var document = await ReadJsonAsync(response);
            var first = document.RootElement[0];
            Assert.Equal("5 AVE", first.GetProperty("name").GetString());
            Assert.Equal("MN", first.GetProperty("borough").GetString());
            Assert.Equal(139, first.GetProperty("segments").GetInt32());
        }

        [Theory(DisplayName = "Streets API - bad searches are 400")]
        [InlineData("/api/v1/Streets/search?q=5", "q")]
        [InlineData("/api/v1/Streets/search", "q")]
        [InlineData("/api/v1/Streets/search?q=5 AVE;", "q")]
        [InlineData("/api/v1/Streets/search?q=5 AVE&borough=XX", "borough")]
        public async Task Search_BadRequest(string uri, string field)
        {
            using var response = await GetAsync(_factory, uri);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var document = await ReadJsonAsync(response);
            Assert.True(document.RootElement.GetProperty("errors").TryGetProperty(field, out _), $"No error for {field}");
        }

        [Fact(DisplayName = "Streets API - fronts are a shape's street sides, each with its street, line and viewing point")]
        public async Task Fronts()
        {
            using var response = await PostAsync(_factory, Lot);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = await ReadJsonAsync(response);
            var front = Assert.Single(document.RootElement.GetProperty("fronts").EnumerateArray());
            Assert.Equal("Fifth Avenue", front.GetProperty("street").GetString());
            Assert.Equal(7, front.GetProperty("metres").GetDouble());
            Assert.Equal(2, front.GetProperty("line").GetArrayLength());
            Assert.Equal(["lat", "lon"], front.GetProperty("point").EnumerateObject().Select(p => p.Name));
            Assert.Equal(0, document.RootElement.GetProperty("corners").GetArrayLength());
        }

        [Theory(DisplayName = "Streets API - a shape that isn't a building's in the city is 400")]
        [InlineData("5", "GeoJSON")]
        [InlineData("{}", "GeoJSON")]
        [InlineData("{\"type\":\"Polygon\"}", "GeoJSON")]
        [InlineData("{\"type\":\"Polygon\",\"coordinates\":[]}", "GeoJSON")]
        [InlineData("{\"type\":\"Polygon\",\"coordinates\":\"x\"}", "GeoJSON")]
        [InlineData("{\"type\":\"Polygon\",\"coordinates\":[[[-73.98,40.75],[-73.9801,40.75],[-73.98,40.7501]]]}", "GeoJSON")]
        [InlineData("{\"type\":\"Point\",\"coordinates\":[-73.98,40.75]}", "GeoJSON")]
        [InlineData("{\"type\":\"Polygon\",\"coordinates\":[[[null,null],[-73.9801,40.75],[-73.98,40.7501],[null,null]]]}", "GeoJSON")]
        [InlineData("{\"type\":\"Polygon\",\"coordinates\":[[[-73.98],[-73.9801],[-73.9802],[-73.98]]]}", "GeoJSON")]
        [InlineData("{\"type\":\"Polygon\",\"coordinates\":[[[40.75,-73.98],[40.7501,-73.98],[40.7501,-73.9801],[40.75,-73.98]]]}", "in or near New York City")]
        [InlineData("{\"type\":\"Polygon\",\"coordinates\":[[[-73.98,40.75],[-73.96,40.75],[-73.96,40.751],[-73.98,40.75]]]}", "1000 metres")]
        public async Task Fronts_BadRequest(string body, string message)
        {
            using var response = await PostAsync(_factory, body);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var document = await ReadJsonAsync(response);
            Assert.Contains(message, document.RootElement.GetProperty("errors").GetProperty("shape")[0].GetString(), StringComparison.Ordinal);
        }

        [Fact(DisplayName = "Streets API - a shape has at most 5000 positions")]
        public async Task Fronts_TooManyPositions()
        {
            static string Circle(int positions)
            {
                var ring = Enumerable.Range(0, positions - 1).Select(i => 2 * Math.PI * i / (positions - 1))
                    .Select(a => FakeCenterline.At(100 + (50 * Math.Cos(a)), 1100 + (50 * Math.Sin(a)))).ToList();
                ring.Add(ring[0]);
                return JsonSerializer.Serialize(new { type = "Polygon", coordinates = new[] { ring } });
            }

            using var most = await PostAsync(_factory, Circle(5000));
            using var tooMany = await PostAsync(_factory, Circle(5001));

            Assert.Equal(HttpStatusCode.OK, most.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
            using var document = await ReadJsonAsync(tooMany);
            Assert.Equal("shape has at most 5000 positions.", document.RootElement.GetProperty("errors").GetProperty("shape")[0].GetString());
        }

        [Fact(DisplayName = "Streets API - a shape across the Hudson has no fronts")]
        public async Task Fronts_JerseyCity()
        {
            await using var factory = new ApiFactory();
            factory.Centerline.Streets.Clear();

            using var response = await PostAsync(factory, "{\"type\":\"Polygon\",\"coordinates\":[[[-74.04,40.72],[-74.0398,40.72],[-74.0398,40.7202],[-74.04,40.72]]]}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = await ReadJsonAsync(response);
            Assert.Equal(0, document.RootElement.GetProperty("fronts").GetArrayLength());
        }

        [Theory(DisplayName = "Streets API - a body that isn't JSON is 400")]
        [InlineData("")]
        [InlineData("{")]
        public async Task Fronts_NotJson(string body)
        {
            using var response = await PostAsync(_factory, body);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact(DisplayName = "Streets API - 502 when NYC Open Data does not answer")]
        public async Task CenterlineDown()
        {
            await using var factory = new ApiFactory();
            factory.Centerline.Status = HttpStatusCode.ServiceUnavailable;

            using var lines = await GetAsync(factory, "/api/v1/Streets/lines?names=5 AVE&borough=MN");
            using var search = await GetAsync(factory, "/api/v1/Streets/search?q=5 AVE");
            using var fronts = await PostAsync(factory, Lot);

            Assert.Equal(HttpStatusCode.BadGateway, lines.StatusCode);
            Assert.Equal(HttpStatusCode.BadGateway, search.StatusCode);
            Assert.Equal(HttpStatusCode.BadGateway, fronts.StatusCode);
            Assert.Null(lines.Headers.CacheControl);
        }

        [Fact(DisplayName = "Streets API - 502 when NYC Open Data times out")]
        public async Task CenterlineTimesOut()
        {
            await using var factory = new ApiFactory();
            factory.Centerline.Failure = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.");

            using var lines = await GetAsync(factory, "/api/v1/Streets/lines?names=5 AVE&borough=MN");
            using var search = await GetAsync(factory, "/api/v1/Streets/search?q=5 AVE");
            using var fronts = await PostAsync(factory, Lot);

            Assert.Equal(HttpStatusCode.BadGateway, lines.StatusCode);
            Assert.Equal(HttpStatusCode.BadGateway, search.StatusCode);
            Assert.Equal(HttpStatusCode.BadGateway, fronts.StatusCode);
        }

        private static async Task<HttpResponseMessage> GetAsync(ApiFactory factory, string uri)
        {
            using var client = factory.CreateClient();
            return await client.GetAsync(uri, TestContext.Current.CancellationToken);
        }

        private static async Task<HttpResponseMessage> PostAsync(ApiFactory factory, string body)
        {
            using var client = factory.CreateClient();
            using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            return await client.PostAsync("/api/v1/Streets/fronts", content, TestContext.Current.CancellationToken);
        }

        private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
            await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken), cancellationToken: TestContext.Current.CancellationToken);

        public sealed class ApiFactory : WebApplicationFactory<Program>
        {
            public FakeCenterline Centerline { get; } = new();

            protected override void ConfigureWebHost(IWebHostBuilder builder)
            {
                builder.UseEnvironment("Docker");
                builder.UseSetting("ShapeConfiguration:ShapeRootDirectory", Path.Join(FindRepositoryRoot(), "files"));
                builder.ConfigureTestServices(services =>
                    services.AddHttpClient<StreetCenterlineClient>().ConfigurePrimaryHttpMessageHandler(() => Centerline));
            }

            private static string FindRepositoryRoot()
            {
                var directory = new DirectoryInfo(AppContext.BaseDirectory);
                while (directory != null && !File.Exists(Path.Join(directory.FullName, "MicroService.slnx")))
                {
                    directory = directory.Parent;
                }

                return directory?.FullName ?? throw new DirectoryNotFoundException("MicroService.slnx not found above the test output directory.");
            }
        }
    }
}
