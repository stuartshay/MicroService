using MicroService.Test.Extensions;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using Xunit;

namespace MicroService.Test.Controllers
{
    /// <summary>
    /// /api/v1/Subway through the real Web API (Program.cs) in memory.
    /// </summary>
    [Trait("Category", "Integration")]
    public class SubwayControllerTest : IClassFixture<CorsPipelineTest.ApiFactory>
    {
        private const string AllManhattanLines =
            "/api/v1/Subway/lines?services=1,2,3,4,5,6,7,A,B,C,D,E,F,J,L,M,N,Q,R,S,W,Z&borough=MN&simplify=5";

        // The 28 places of the stations map (Manhattan Subway and Railway Stations on the National Register)
        private const string StationsMapPlaces =
            "40.735274,-73.991055;40.746667,-73.994167;40.743333,-73.984444;40.746081,-73.982076;" +
            "40.768056,-73.982500;40.778510,-73.981930;40.783827,-73.980001;40.779444,-73.956111;" +
            "40.803889,-73.966944;40.807778,-73.964444;40.815581,-73.958372;40.820278,-73.936667;" +
            "40.840556,-73.940556;40.849505,-73.933596;40.850891,-73.938289;40.858889,-73.934722;" +
            "40.730102,-73.990852;40.726389,-73.995278;40.704088,-74.014523;40.713056,-74.004444;" +
            "40.712657,-74.004136;40.715556,-74.009722;40.712600,-74.006700;40.860593,-73.926345;" +
            "40.752710,-73.977240;40.755278,-73.987500;40.707710,-74.011717;40.731667,-74.001389";

        private static readonly string[] AreaTypes = ["Polygon", "MultiPolygon"];

        private static readonly string[] ComplexKinds = ["platform", "building"];

        private readonly CorsPipelineTest.ApiFactory _factory;
        private readonly ITestOutputHelper _output;

        public SubwayControllerTest(CorsPipelineTest.ApiFactory factory, ITestOutputHelper output)
        {
            _factory = factory;
            _output = output;
        }

        [Fact(DisplayName = "Subway API - services with colors, cacheable for a day")]
        public async Task Services()
        {
            using var response = await GetAsync("/api/v1/Subway/services");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("public, max-age=86400", response.Headers.CacheControl?.ToString());

            using var document = await ReadJsonAsync(response);
            var n = document.RootElement.EnumerateArray().Single(s => s.GetProperty("service").GetString() == "N");
            Assert.Equal("Broadway Express", n.GetProperty("name").GetString());
            Assert.Equal("#FCCC0A", n.GetProperty("color").GetString());
            Assert.Equal("#000000", n.GetProperty("textColor").GetString());
        }

        [Fact(DisplayName = "Subway API - lines are GeoJSON, cacheable for a day")]
        public async Task Lines()
        {
            using var response = await GetAsync(AllManhattanLines);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/geo+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("public, max-age=86400", response.Headers.CacheControl?.ToString());

            var body = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
            _output.WriteLine($"{AllManhattanLines}: {body.Length:N0} bytes, {Gzip(body):N0} gzipped");

            using var document = JsonDocument.Parse(body);
            var services = document.RootElement.GetProperty("features").EnumerateArray()
                .Select(f => f.GetProperty("properties").GetProperty("service").GetString())
                .ToList();

            // S is the 42 Street Shuttle in Manhattan; the Franklin Avenue and Rockaway Park shuttles are clipped away
            Assert.Equal(["1", "2", "3", "4", "5", "6", "7", "A", "B", "C", "D", "E", "F", "J", "L", "M", "N", "Q", "R", "ST", "W", "Z"], services);
        }

        [Fact(DisplayName = "Subway API - every service when none are named")]
        public async Task Lines_EveryService()
        {
            using var response = await GetAsync("/api/v1/Subway/lines");
            using var document = await ReadJsonAsync(response);

            Assert.Equal(27, document.RootElement.GetProperty("features").GetArrayLength());
        }

        [Theory(DisplayName = "Subway API - bad lines input is a 400 that names the problem")]
        [InlineData("/api/v1/Subway/lines?services=1,X,9", "services", "Unknown service codes: X, 9")]
        [InlineData("/api/v1/Subway/lines?borough=Manhattan", "borough", "Unknown borough 'Manhattan'")]
        [InlineData("/api/v1/Subway/lines?borough=1", "borough", "Unknown borough '1'")]
        [InlineData("/api/v1/Subway/lines?simplify=51", "simplify", "0 to 50")]
        [InlineData("/api/v1/Subway/lines?simplify=-1", "simplify", "0 to 50")]
        [InlineData("/api/v1/Subway/lines?simplify=NaN", "simplify", "0 to 50")]
        [InlineData("/api/v1/Subway/lines?simplify=five", "simplify", "not valid")]
        public async Task Lines_BadInput(string uri, string field, string message)
        {
            await AssertBadRequest(uri, field, message);
        }

        [Fact(DisplayName = "Subway API - every bad lines parameter is reported at once")]
        public async Task Lines_ReportsEveryProblem()
        {
            using var response = await GetAsync("/api/v1/Subway/lines?services=1,Q9&borough=XX&simplify=99");

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var document = await ReadJsonAsync(response);
            var errors = document.RootElement.GetProperty("errors");
            Assert.Contains("Q9", errors.GetProperty("services")[0].GetString());
            Assert.Contains("'XX'", errors.GetProperty("borough")[0].GetString());
            Assert.Contains("0 to 50", errors.GetProperty("simplify")[0].GetString());
        }

        [Theory(DisplayName = "Subway API - borough and service codes match regardless of case; blanks mean the defaults")]
        [InlineData("/api/v1/Subway/lines?services=l,s&borough=bk&simplify=0", new[] { "L", "SF" })]
        [InlineData("/api/v1/Subway/lines?services=SIR&borough=%20SI%20", new[] { "SIR" })]
        [InlineData("/api/v1/Subway/lines?services=,&borough=&simplify=50", null)]
        [InlineData("/api/v1/Subway/lines?services=1&borough=SI", new string[0])]
        public async Task Lines_CodesAndDefaults(string uri, string[]? expected)
        {
            using var response = await GetAsync(uri);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = await ReadJsonAsync(response);
            var services = document.RootElement.GetProperty("features").EnumerateArray()
                .Select(f => f.GetProperty("properties").GetProperty("service").GetString())
                .ToList();

            if (expected is null)
            {
                Assert.Equal(27, services.Count);
            }
            else
            {
                Assert.Equal(expected, services);
            }
        }

        [Fact(DisplayName = "Subway API - the stations map's lines trimmed to the stretch between its places")]
        public async Task Lines_Stretch()
        {
            var uri = $"{AllManhattanLines}&stations={StationsMapPlaces}&radius=150&stub=400";
            using var whole = await GetAsync(AllManhattanLines);
            using var response = await GetAsync(uri);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/geo+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("public, max-age=86400", response.Headers.CacheControl?.ToString());

            var wholeBody = await whole.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
            var body = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
            _output.WriteLine($"stretch: {body.Length:N0} bytes, {Gzip(body):N0} gzipped; whole: {wholeBody.Length:N0} bytes, {Gzip(wholeBody):N0} gzipped");
            Assert.True(body.Length < wholeBody.Length);

            using var document = JsonDocument.Parse(body);
            var stations = document.RootElement.GetProperty("features").EnumerateArray()
                .ToDictionary(
                    f => f.GetProperty("properties").GetProperty("service").GetString()!,
                    f => f.GetProperty("properties").GetProperty("stations").GetInt32());

            // Every service has a place on it in Manhattan
            Assert.Equal(["1", "2", "3", "4", "5", "6", "7", "A", "B", "C", "D", "E", "F", "J", "L", "M", "N", "Q", "R", "ST", "W", "Z"], stations.Keys);
            Assert.All(stations.Values, count => Assert.InRange(count, 1, 28));

            // With one place each, the E, L and 42 Street Shuttle are stubs
            Assert.Equal(["E", "L", "ST"], stations.Where(s => s.Value == 1).Select(s => s.Key));
        }

        [Fact(DisplayName = "Subway API - without stations, or with them blank, lines are whole and have no stations property")]
        public async Task Lines_WithoutStations()
        {
            using var response = await GetAsync("/api/v1/Subway/lines?services=1&borough=MN&radius=10&stub=0");
            using var blank = await GetAsync("/api/v1/Subway/lines?services=1&borough=MN&stations=%20");

            var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Equal(body, await blank.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

            using var document = JsonDocument.Parse(body);
            var properties = Assert.Single(document.RootElement.GetProperty("features").EnumerateArray()).GetProperty("properties");
            Assert.False(properties.TryGetProperty("stations", out _));
        }

        [Theory(DisplayName = "Subway API - bad stretch input is a 400 that names the problem")]
        [InlineData("/api/v1/Subway/lines?stations=x", "stations", "stations point 'x' is not lat,lon")]
        [InlineData("/api/v1/Subway/lines?stations=40.75", "stations", "is not lat,lon")]
        [InlineData("/api/v1/Subway/lines?stations=40.75,-200", "stations", "stations point '40.75,-200' is out of range")]
        [InlineData("/api/v1/Subway/lines?stations=;;", "stations", "stations is required")]
        [InlineData("/api/v1/Subway/lines?stations=40.75,-73.98&radius=9", "radius", "10 to 500")]
        [InlineData("/api/v1/Subway/lines?stations=40.75,-73.98&radius=501", "radius", "10 to 500")]
        [InlineData("/api/v1/Subway/lines?stations=40.75,-73.98&radius=NaN", "radius", "10 to 500")]
        [InlineData("/api/v1/Subway/lines?radius=wide", "radius", "not valid")]
        [InlineData("/api/v1/Subway/lines?stations=40.75,-73.98&stub=-1", "stub", "0 to 2000")]
        [InlineData("/api/v1/Subway/lines?stations=40.75,-73.98&stub=2001", "stub", "0 to 2000")]
        [InlineData("/api/v1/Subway/lines?stub=Infinity", "stub", "0 to 2000")]
        public async Task Lines_BadStretchInput(string uri, string field, string message)
        {
            await AssertBadRequest(uri, field, message);
        }

        [Fact(DisplayName = "Subway API - every bad stretch parameter is reported at once; more than 300 stations is a 400")]
        public async Task Lines_ReportsEveryStretchProblem()
        {
            var stations = string.Join(';', Enumerable.Repeat("40.75,-73.98", 301));
            using var response = await GetAsync($"/api/v1/Subway/lines?services=Q9&stations={stations}&radius=1&stub=5000");

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var document = await ReadJsonAsync(response);
            var errors = document.RootElement.GetProperty("errors");
            Assert.Contains("Q9", errors.GetProperty("services")[0].GetString());
            Assert.Contains("the most is 300", errors.GetProperty("stations")[0].GetString());
            Assert.Contains("10 to 500", errors.GetProperty("radius")[0].GetString());
            Assert.Contains("0 to 2000", errors.GetProperty("stub")[0].GetString());
        }

        [Fact(DisplayName = "Subway API - every bad stations parameter is reported at once")]
        public async Task Stations_ReportsEveryProblem()
        {
            using var response = await GetAsync("/api/v1/Subway/stations?near=x&radius=1");

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var document = await ReadJsonAsync(response);
            var errors = document.RootElement.GetProperty("errors");
            Assert.Contains("'x' is not lat,lon", errors.GetProperty("near")[0].GetString());
            Assert.Contains("10 to 500", errors.GetProperty("radius")[0].GetString());
        }

        [Fact(DisplayName = "Subway API - the default radius is 100 metres")]
        public async Task Stations_DefaultRadius()
        {
            // Wall St (4 5) is about 30 m from this point and Wall St (2 3) about 190 m
            using var response = await GetAsync("/api/v1/Subway/stations?near=40.70771,-74.011717");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = await ReadJsonAsync(response);
            var stations = document.RootElement.GetProperty("points")[0].GetProperty("stations").EnumerateArray().ToList();
            Assert.NotEmpty(stations);
            Assert.All(stations, s => Assert.True(s.GetProperty("distance").GetDouble() <= 100));
            Assert.DoesNotContain("2", document.RootElement.GetProperty("services").EnumerateArray().Select(s => s.GetString()));
        }

        [Fact(DisplayName = "Subway API - stations near points and their services")]
        public async Task Stations()
        {
            using var response = await GetAsync("/api/v1/Subway/stations?near=40.7527,-73.9772;40.70771,-74.011717&radius=60");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("public, max-age=86400", response.Headers.CacheControl?.ToString());

            using var document = await ReadJsonAsync(response);
            var points = document.RootElement.GetProperty("points");
            Assert.Equal(2, points.GetArrayLength());

            var wallStreet = Assert.Single(points[1].GetProperty("stations").EnumerateArray());
            Assert.Equal("Wall St", wallStreet.GetProperty("stopName").GetString());
            Assert.Equal(["4", "5"], wallStreet.GetProperty("routes").EnumerateArray().Select(r => r.GetString()));
            Assert.True(wallStreet.GetProperty("distance").GetDouble() <= 60);
            Assert.Contains("5", document.RootElement.GetProperty("services").EnumerateArray().Select(s => s.GetString()));
        }

        [Theory(DisplayName = "Subway API - bad stations input is a 400 that names the problem")]
        [InlineData("/api/v1/Subway/stations", "near", "near is required")]
        [InlineData("/api/v1/Subway/stations?near=40.75", "near", "is not lat,lon")]
        [InlineData("/api/v1/Subway/stations?near=40.75,-73.98&radius=5", "radius", "10 to 500")]
        [InlineData("/api/v1/Subway/stations?near=40.75,-73.98&radius=501", "radius", "10 to 500")]
        [InlineData("/api/v1/Subway/stations?near=40.75,-73.98&radius=Infinity", "radius", "10 to 500")]
        [InlineData("/api/v1/Subway/stations?near=40.75,-73.98&radius=wide", "radius", "not valid")]
        [InlineData("/api/v1/Subway/stations?near=40.75,-200", "near", "is out of range")]
        public async Task Stations_BadInput(string uri, string field, string message)
        {
            await AssertBadRequest(uri, field, message);
        }

        [Fact(DisplayName = "Subway API - more than 300 points is a 400")]
        public async Task Stations_TooManyPoints()
        {
            var near = string.Join(';', Enumerable.Repeat("40.75,-73.98", 301));

            await AssertBadRequest($"/api/v1/Subway/stations?near={near}", "near", "the most is 300");
        }

        [Fact(DisplayName = "Subway API - entrances near a point are GeoJSON points, nearest first, cacheable for a day")]
        public async Task Entrances_Near()
        {
            // The Cathedral Parkway-110 St station of the 1, on the stations map
            using var response = await GetAsync("/api/v1/Subway/entrances?near=40.803889,-73.966944&radius=150");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/geo+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("public, max-age=86400", response.Headers.CacheControl?.ToString());

            using var document = await ReadJsonAsync(response);
            Assert.Equal("FeatureCollection", document.RootElement.GetProperty("type").GetString());
            var features = document.RootElement.GetProperty("features").EnumerateArray().ToList();

            // Its three stairs: 27, 59 and 62 m away
            Assert.Equal(3, features.Count);
            Assert.All(features, f => Assert.Equal("Point", f.GetProperty("geometry").GetProperty("type").GetString()));
            var nearest = features[0].GetProperty("geometry").GetProperty("coordinates");
            Assert.Equal(-73.9666339, nearest[0].GetDouble(), 7);
            Assert.Equal(40.8039646, nearest[1].GetDouble(), 7);

            var properties = features[0].GetProperty("properties");
            Assert.Equal("Stair", properties.GetProperty("type").GetString());
            Assert.True(properties.GetProperty("entry").GetBoolean());
            Assert.True(properties.GetProperty("exit").GetBoolean());
            Assert.False(properties.GetProperty("elevator").GetBoolean());
            Assert.Equal(308, properties.GetProperty("stationId").GetInt32());
            Assert.Equal(308, properties.GetProperty("complexId").GetInt32());
            Assert.Equal("Cathedral Pkwy (110 St)", properties.GetProperty("stopName").GetString());
            Assert.Equal(["1"], properties.GetProperty("routes").EnumerateArray().Select(r => r.GetString()));
            Assert.Equal(
                ["type", "entry", "exit", "elevator", "stationId", "complexId", "stopName", "routes"],
                properties.EnumerateObject().Select(p => p.Name));
        }

        [Fact(DisplayName = "Subway API - the entrances' default radius is 150 metres")]
        public async Task Entrances_DefaultRadius()
        {
            using var near = await GetAsync("/api/v1/Subway/entrances?near=40.803889,-73.966944");
            using var wider = await GetAsync("/api/v1/Subway/entrances?near=40.803889,-73.966944&radius=1000");
            using var narrow = await GetAsync("/api/v1/Subway/entrances?near=40.803889,-73.966944&radius=1");

            using var nearDocument = await ReadJsonAsync(near);
            using var widerDocument = await ReadJsonAsync(wider);
            using var narrowDocument = await ReadJsonAsync(narrow);
            Assert.Equal(3, nearDocument.RootElement.GetProperty("features").GetArrayLength());
            Assert.True(widerDocument.RootElement.GetProperty("features").GetArrayLength() > 3);
            Assert.Equal(0, narrowDocument.RootElement.GetProperty("features").GetArrayLength());
        }

        [Fact(DisplayName = "Subway API - entrances of complexes, with their elevator and entry flags")]
        public async Task Entrances_Complexes()
        {
            // Times Sq-42 St/Port Authority Bus Terminal (611) and Lexington Av/51-53 Sts (612)
            using var response = await GetAsync("/api/v1/Subway/entrances?complexes=611,612");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/geo+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("public, max-age=86400", response.Headers.CacheControl?.ToString());

            using var document = await ReadJsonAsync(response);
            var properties = document.RootElement.GetProperty("features").EnumerateArray()
                .Select(f => f.GetProperty("properties"))
                .ToList();

            Assert.Equal(49, properties.Count);
            Assert.Equal(28, properties.Count(p => p.GetProperty("complexId").GetInt32() == 611));
            Assert.Equal(21, properties.Count(p => p.GetProperty("complexId").GetInt32() == 612));

            // By complex, then station
            var order = properties.Select(p => (p.GetProperty("complexId").GetInt32(), p.GetProperty("stationId").GetInt32())).ToList();
            Assert.Equal(order.OrderBy(o => o.Item1).ThenBy(o => o.Item2), order);

            // One elevator, at Times Sq: elevator is true exactly when the type is Elevator
            var elevators = properties.Where(p => p.GetProperty("elevator").GetBoolean()).ToList();
            var elevator = Assert.Single(elevators);
            Assert.Equal("Elevator", elevator.GetProperty("type").GetString());
            Assert.Equal(611, elevator.GetProperty("complexId").GetInt32());
            Assert.All(properties.Except(elevators), p => Assert.NotEqual("Elevator", p.GetProperty("type").GetString()));

            // One way in that is exit only
            var exitOnly = Assert.Single(properties, p => !p.GetProperty("entry").GetBoolean());
            Assert.True(exitOnly.GetProperty("exit").GetBoolean());

            Assert.Equal(
                ["1", "2", "3", "7", "A", "C", "E", "N", "Q", "R", "S", "W"],
                properties.First(p => p.GetProperty("complexId").GetInt32() == 611).GetProperty("routes").EnumerateArray().Select(r => r.GetString()));
        }

        [Fact(DisplayName = "Subway API - an entrance that is entry only has exit false")]
        public async Task Entrances_EntryOnly()
        {
            // Brighton Beach (55): an escalator that only goes in
            using var response = await GetAsync("/api/v1/Subway/entrances?complexes=55");

            using var document = await ReadJsonAsync(response);
            var properties = document.RootElement.GetProperty("features").EnumerateArray()
                .Select(f => f.GetProperty("properties"))
                .ToList();

            Assert.Equal(8, properties.Count);
            var entryOnly = Assert.Single(properties, p => !p.GetProperty("exit").GetBoolean());
            Assert.Equal("Escalator", entryOnly.GetProperty("type").GetString());
            Assert.True(entryOnly.GetProperty("entry").GetBoolean());
            Assert.False(entryOnly.GetProperty("elevator").GetBoolean());
        }

        [Fact(DisplayName = "Subway API - a complex has its stations' entrances only (61 St-Woodside, elevator included)")]
        public async Task Entrances_WoodsideComplex()
        {
            using var woodside = await GetAsync("/api/v1/Subway/entrances?complexes=456");
            using var fiftySecond = await GetAsync("/api/v1/Subway/entrances?complexes=457");

            using var woodsideDocument = await ReadJsonAsync(woodside);
            using var fiftySecondDocument = await ReadJsonAsync(fiftySecond);
            var woodsideProperties = woodsideDocument.RootElement.GetProperty("features").EnumerateArray().Select(f => f.GetProperty("properties")).ToList();
            var fiftySecondNames = fiftySecondDocument.RootElement.GetProperty("features").EnumerateArray()
                .Select(f => f.GetProperty("properties").GetProperty("stopName").GetString()).Distinct();

            Assert.All(woodsideProperties, p => Assert.Equal("61 St-Woodside", p.GetProperty("stopName").GetString()));
            Assert.Contains(woodsideProperties, p => p.GetProperty("elevator").GetBoolean());
            Assert.Equal(["52 St"], fiftySecondNames);
        }

        [Fact(DisplayName = "Subway API - an unknown complex has no entrances; repeated ids count once")]
        public async Task Entrances_UnknownAndRepeatedComplexes()
        {
            using var unknown = await GetAsync("/api/v1/Subway/entrances?complexes=99999");
            using var repeated = await GetAsync("/api/v1/Subway/entrances?complexes=308,%20308");

            Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
            using var unknownDocument = await ReadJsonAsync(unknown);
            using var repeatedDocument = await ReadJsonAsync(repeated);
            Assert.Equal(0, unknownDocument.RootElement.GetProperty("features").GetArrayLength());
            Assert.Equal(3, repeatedDocument.RootElement.GetProperty("features").GetArrayLength());
        }

        [Theory(DisplayName = "Subway API - bad entrances input is a 400 that names the problem")]
        [InlineData("/api/v1/Subway/entrances", "complexes", "exactly one of complexes")]
        [InlineData("/api/v1/Subway/entrances?complexes=611&near=40.80,-73.96", "complexes", "exactly one of complexes")]
        // A blank value is a missing one
        [InlineData("/api/v1/Subway/entrances?complexes=", "complexes", "exactly one of complexes")]
        [InlineData("/api/v1/Subway/entrances?near=", "complexes", "exactly one of complexes")]
        [InlineData("/api/v1/Subway/entrances?complexes=,", "complexes", "one or more MTA complex ids")]
        [InlineData("/api/v1/Subway/entrances?complexes=611,x", "complexes", "'x' is not an MTA complex id")]
        [InlineData("/api/v1/Subway/entrances?complexes=0", "complexes", "'0' is not an MTA complex id")]
        [InlineData("/api/v1/Subway/entrances?complexes=-5", "complexes", "'-5' is not an MTA complex id")]
        [InlineData("/api/v1/Subway/entrances?complexes=611&radius=100", "radius", "radius goes with near")]
        [InlineData("/api/v1/Subway/entrances?near=40.80", "near", "is not one lat,lon point")]
        [InlineData("/api/v1/Subway/entrances?near=40.80,-73.96;40.81,-73.95", "near", "is not one lat,lon point")]
        [InlineData("/api/v1/Subway/entrances?near=40.80,-200", "near", "is out of range")]
        [InlineData("/api/v1/Subway/entrances?near=40.80,-73.96&radius=0.5", "radius", "1 to 1000")]
        [InlineData("/api/v1/Subway/entrances?near=40.80,-73.96&radius=1001", "radius", "1 to 1000")]
        [InlineData("/api/v1/Subway/entrances?near=40.80,-73.96&radius=NaN", "radius", "1 to 1000")]
        [InlineData("/api/v1/Subway/entrances?near=40.80,-73.96&radius=wide", "radius", "not valid")]
        public async Task Entrances_BadRequest(string uri, string field, string message)
        {
            await AssertBadRequest(uri, field, message);
        }

        [Fact(DisplayName = "FeatureService - the nearest entrance (the Subway shape) is an MTA 2024 entrance")]
        public async Task FeatureService_NearestEntrance()
        {
            // The smoke check's lookup: Junction Blvd & Roosevelt Ave in NAD83
            using var response = await GetAsync("/api/v1/FeatureService/geospatiallookup?X=1021192.94&Y=212550.02&Datum=Nad83&Type=Subway");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = await ReadJsonAsync(response);
            Assert.Equal("Junction Blvd", document.RootElement.GetProperty("stopName").GetString());
            Assert.Equal(451, document.RootElement.GetProperty("stationId").GetInt32());
            Assert.Equal("7", document.RootElement.GetProperty("routes").GetString());
            Assert.Equal("Stair", document.RootElement.GetProperty("entranceType").GetString());
        }

        [Fact(DisplayName = "Subway API - more than 300 complexes is a 400")]
        public async Task Entrances_TooManyComplexes()
        {
            var complexes = string.Join(',', Enumerable.Range(1, 301));

            await AssertBadRequest($"/api/v1/Subway/entrances?complexes={complexes}", "complexes", "the most is 300");
        }

        [Fact(DisplayName = "Subway API - outlines of complexes are OSM platforms and buildings, cacheable for a day")]
        public async Task Outlines_Complexes()
        {
            // Times Sq-42 St (611): eight platforms and the station building; Lexington Av/51-53 Sts (612): three and a building
            using var response = await GetAsync("/api/v1/Subway/outlines?complexes=612,611");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/geo+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("public, max-age=86400", response.Headers.CacheControl?.ToString());

            using var document = await ReadJsonAsync(response);
            Assert.Equal("FeatureCollection", document.RootElement.GetProperty("type").GetString());
            Assert.Equal("© OpenStreetMap contributors", document.RootElement.GetProperty("attribution").GetString());
            Assert.Equal("ODbL-1.0", document.RootElement.GetProperty("license").GetString());

            var features = document.RootElement.GetProperty("features").EnumerateArray().ToList();
            var properties = features.Select(f => f.GetProperty("properties")).ToList();
            Assert.Equal(13, features.Count);
            Assert.Equal(9, properties.Count(p => p.GetProperty("complexId").GetInt32() == 611));
            Assert.Equal(4, properties.Count(p => p.GetProperty("complexId").GetInt32() == 612));

            // By complex
            var complexIds = properties.Select(p => p.GetProperty("complexId").GetInt32()).ToList();
            Assert.Equal(complexIds.Order(), complexIds);

            var building = Assert.Single(properties, p => p.GetProperty("kind").GetString() == "building" && p.GetProperty("complexId").GetInt32() == 611);
            Assert.Equal("relation/11171765", building.GetProperty("osmId").GetString());
            Assert.Equal(JsonValueKind.Null, building.GetProperty("level").ValueKind);

            Assert.All(features, f => Assert.Contains(f.GetProperty("geometry").GetProperty("type").GetString(), AreaTypes));
            Assert.All(properties, p =>
            {
                Assert.Contains(p.GetProperty("kind").GetString(), ComplexKinds);
                Assert.Equal("OpenStreetMap", p.GetProperty("source").GetString());
                Assert.Equal("© OpenStreetMap contributors", p.GetProperty("attribution").GetString());
            });

            var platform = properties.First(p => p.GetProperty("osmId").GetString() == "way/513706084");
            Assert.Equal(
                ["kind", "name", "level", "complexId", "osmId", "source", "attribution"],
                platform.EnumerateObject().Select(p => p.Name));
            Assert.Equal("Times Square–42nd Street (7)", platform.GetProperty("name").GetString());
            Assert.Equal(-4, platform.GetProperty("level").GetInt32());
        }

        [Fact(DisplayName = "Subway API - Cathedral Pkwy (110 St), complex 308, has its two platforms")]
        public async Task Outlines_CathedralParkway()
        {
            using var response = await GetAsync("/api/v1/Subway/outlines?complexes=308");

            using var document = await ReadJsonAsync(response);
            var properties = document.RootElement.GetProperty("features").EnumerateArray().Select(f => f.GetProperty("properties")).ToList();

            Assert.Equal(["way/449067973", "way/449067974"], properties.Select(p => p.GetProperty("osmId").GetString()));
            Assert.All(properties, p =>
            {
                Assert.Equal("platform", p.GetProperty("kind").GetString());
                Assert.Equal("110th Street-Cathedral Parkway", p.GetProperty("name").GetString());
                Assert.Equal(-1, p.GetProperty("level").GetInt32());
                Assert.Equal(308, p.GetProperty("complexId").GetInt32());
            });
        }

        [Fact(DisplayName = "Subway API - outlines near the closed IRT City Hall station are its loop track and the station")]
        public async Task Outlines_NearCityHall()
        {
            using var response = await GetAsync("/api/v1/Subway/outlines?near=40.7126,-74.0067&radius=60");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("public, max-age=86400", response.Headers.CacheControl?.ToString());

            using var document = await ReadJsonAsync(response);
            var features = document.RootElement.GetProperty("features").EnumerateArray().ToList();

            // Nearest first: the IRT City Hall Loop (way 821671638) about 2 m away, the station node about 5 m
            Assert.Equal(2, features.Count);
            var track = features[0];
            var station = features[1];
            Assert.Equal("LineString", track.GetProperty("geometry").GetProperty("type").GetString());
            Assert.Equal("Point", station.GetProperty("geometry").GetProperty("type").GetString());

            var trackProperties = track.GetProperty("properties");
            Assert.Equal("track", trackProperties.GetProperty("kind").GetString());
            Assert.Equal("way/821671638", trackProperties.GetProperty("osmId").GetString());
            Assert.Equal(-2, trackProperties.GetProperty("level").GetInt32());

            var stationProperties = station.GetProperty("properties");
            Assert.Equal("closedStation", stationProperties.GetProperty("kind").GetString());
            Assert.Equal("node/1967476778", stationProperties.GetProperty("osmId").GetString());
            Assert.Equal(JsonValueKind.Null, stationProperties.GetProperty("level").ValueKind);

            // Both carry the closed station's name and wikidata, and no complex
            foreach (var properties in new[] { trackProperties, stationProperties })
            {
                Assert.Equal("City Hall", properties.GetProperty("name").GetString());
                Assert.Equal("Q2254337", properties.GetProperty("wikidata").GetString());
                Assert.Equal(JsonValueKind.Null, properties.GetProperty("complexId").ValueKind);
                Assert.Equal("© OpenStreetMap contributors", properties.GetProperty("attribution").GetString());
            }

            Assert.Equal(
                ["kind", "name", "level", "complexId", "osmId", "wikidata", "source", "attribution"],
                trackProperties.EnumerateObject().Select(p => p.Name));
        }

        [Fact(DisplayName = "Subway API - the outlines' default radius is 150 metres, and a wider one finds the platforms")]
        public async Task Outlines_DefaultRadius()
        {
            using var near = await GetAsync("/api/v1/Subway/outlines?near=40.7126,-74.0067");
            using var narrow = await GetAsync("/api/v1/Subway/outlines?near=40.7126,-74.0067&radius=1");

            using var nearDocument = await ReadJsonAsync(near);
            using var narrowDocument = await ReadJsonAsync(narrow);
            var osmIds = nearDocument.RootElement.GetProperty("features").EnumerateArray()
                .Select(f => f.GetProperty("properties").GetProperty("osmId").GetString())
                .ToList();

            // The BMT City Hall platform 62 m away, then Chambers St-WTC and Brooklyn Bridge-City Hall's
            Assert.Equal(["way/821671638", "node/1967476778", "way/907577713"], osmIds.Take(3));
            Assert.Contains("way/905647493", osmIds);
            Assert.Equal(0, narrowDocument.RootElement.GetProperty("features").GetArrayLength());
        }

        [Fact(DisplayName = "Subway API - complex 20 is the BMT City Hall platform; 622 has Brooklyn Bridge-City Hall's, not it")]
        public async Task Outlines_CityHallComplexes()
        {
            using var bmt = await GetAsync("/api/v1/Subway/outlines?complexes=20");
            using var brooklynBridge = await GetAsync("/api/v1/Subway/outlines?complexes=622");

            using var bmtDocument = await ReadJsonAsync(bmt);
            using var brooklynBridgeDocument = await ReadJsonAsync(brooklynBridge);

            var cityHall = Assert.Single(bmtDocument.RootElement.GetProperty("features").EnumerateArray()).GetProperty("properties");
            Assert.Equal("way/907577713", cityHall.GetProperty("osmId").GetString());
            Assert.Equal("City Hall", cityHall.GetProperty("name").GetString());
            Assert.Equal("platform", cityHall.GetProperty("kind").GetString());
            Assert.Equal(20, cityHall.GetProperty("complexId").GetInt32());

            var properties = brooklynBridgeDocument.RootElement.GetProperty("features").EnumerateArray().Select(f => f.GetProperty("properties")).ToList();
            var osmIds = properties.Select(p => p.GetProperty("osmId").GetString()).ToList();
            Assert.Contains("way/905647492", osmIds);
            Assert.Contains("way/905647493", osmIds);
            Assert.DoesNotContain("way/907577713", osmIds);
            Assert.Equal(2, properties.Count(p => p.GetProperty("name").GetString()!.StartsWith("Brooklyn Bridge-City Hall", StringComparison.Ordinal)));

            // A closed station and its track have no complex, so complexes= never returns them
            Assert.All(properties, p => Assert.Equal(622, p.GetProperty("complexId").GetInt32()));
        }

        [Fact(DisplayName = "Subway API - an unknown complex has no outlines")]
        public async Task Outlines_UnknownComplex()
        {
            using var response = await GetAsync("/api/v1/Subway/outlines?complexes=99999");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = await ReadJsonAsync(response);
            Assert.Equal(0, document.RootElement.GetProperty("features").GetArrayLength());
            Assert.Equal("© OpenStreetMap contributors", document.RootElement.GetProperty("attribution").GetString());
        }

        [Theory(DisplayName = "Subway API - bad outlines input is a 400 that names the problem")]
        [InlineData("/api/v1/Subway/outlines", "complexes", "exactly one of complexes")]
        [InlineData("/api/v1/Subway/outlines?complexes=611&near=40.80,-73.96", "complexes", "exactly one of complexes")]
        [InlineData("/api/v1/Subway/outlines?complexes=", "complexes", "exactly one of complexes")]
        [InlineData("/api/v1/Subway/outlines?complexes=,", "complexes", "one or more MTA complex ids")]
        [InlineData("/api/v1/Subway/outlines?complexes=611,x", "complexes", "'x' is not an MTA complex id")]
        [InlineData("/api/v1/Subway/outlines?complexes=0", "complexes", "'0' is not an MTA complex id")]
        [InlineData("/api/v1/Subway/outlines?complexes=611&radius=100", "radius", "radius goes with near")]
        [InlineData("/api/v1/Subway/outlines?near=40.80", "near", "is not one lat,lon point")]
        [InlineData("/api/v1/Subway/outlines?near=40.80,-200", "near", "is out of range")]
        [InlineData("/api/v1/Subway/outlines?near=40.80,-73.96&radius=0.5", "radius", "1 to 1000")]
        [InlineData("/api/v1/Subway/outlines?near=40.80,-73.96&radius=1001", "radius", "1 to 1000")]
        [InlineData("/api/v1/Subway/outlines?near=40.80,-73.96&radius=NaN", "radius", "1 to 1000")]
        [InlineData("/api/v1/Subway/outlines?near=40.80,-73.96&radius=wide", "radius", "not valid")]
        public async Task Outlines_BadRequest(string uri, string field, string message)
        {
            await AssertBadRequest(uri, field, message);
        }

        [Fact(DisplayName = "Subway API - more than 300 outline complexes is a 400")]
        public async Task Outlines_TooManyComplexes()
        {
            var complexes = string.Join(',', Enumerable.Range(1, 301));

            await AssertBadRequest($"/api/v1/Subway/outlines?complexes={complexes}", "complexes", "the most is 300");
        }

        private async Task AssertBadRequest(string uri, string field, string message)
        {
            using var response = await GetAsync(uri);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Null(response.Headers.CacheControl);

            using var document = await ReadJsonAsync(response);
            var errors = document.RootElement.GetProperty("errors").GetProperty(field).EnumerateArray().Select(e => e.GetString());
            Assert.Contains(errors, e => e!.Contains(message, StringComparison.Ordinal));
        }

        private async Task<HttpResponseMessage> GetAsync(string uri)
        {
            using var client = _factory.CreateClient();
            return await client.GetAsync(uri, TestContext.Current.CancellationToken);
        }

        private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response) =>
            await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken), cancellationToken: TestContext.Current.CancellationToken);

        private static long Gzip(byte[] body)
        {
            using var output = new MemoryStream();
            using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
            {
                gzip.Write(body);
            }

            return output.Length;
        }
    }
}
