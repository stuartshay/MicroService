using MicroService.Service.Services.Streets;
using Microsoft.Extensions.Caching.Memory;
using NetTopologySuite.Geometries;
using Xunit;

namespace MicroService.Test.Unit
{
    /// <summary>
    /// A shape's street sides, on made-up streets: Fifth Avenue runs north through east 0, and the tests
    /// add others. Positions are metres east and north of its south end.
    /// </summary>
    public class StreetFrontServiceTest
    {
        private readonly FakeCenterline _fake = new();
        private readonly StreetFrontService _service;

        public StreetFrontServiceTest()
        {
            _fake.Streets.Clear();
            _fake.Streets["5 AVE"] = [Line((0, -500), (0, 500))];
            _service = new StreetFrontService(new StreetCenterlineClient(
                new HttpClient(_fake) { BaseAddress = new Uri("https://example.test/") }, new MemoryCache(new MemoryCacheOptions())));
        }

        [Fact(DisplayName = "Street fronts - a building in a row has one, seen from the far sidewalk")]
        public async Task OneFront()
        {
            var found = await GetAsync(Shape((15, 100), (45, 100), (45, 107), (15, 107)));

            var front = Assert.Single(found.Fronts);
            Assert.Equal("Fifth Avenue", front.Street);
            Assert.Equal(7, front.Metres);
            AssertLine(front.Line, (15, 107), (15, 100));

            // 15 m to the centre line, 15 m on to the other side, less 3 m of sidewalk
            AssertAt(front.Point, -12, 103.5);
            Assert.Empty(found.Corners);
        }

        [Fact(DisplayName = "Street fronts - which way round the shape is drawn makes no difference")]
        public async Task EitherDirection()
        {
            var found = await GetAsync(Shape((15, 107), (45, 107), (45, 100), (15, 100)));

            AssertAt(Assert.Single(found.Fronts).Point, -12, 103.5);
        }

        [Fact(DisplayName = "Street fronts - a corner building has two, longest first, and a point diagonally across")]
        public async Task Corner()
        {
            _fake.Streets["W  42 ST"] = [Line((-300, 0), (300, 0))];

            var found = await GetAsync(Shape((15, 10), (35, 10), (35, 40), (15, 40)));

            Assert.Equal([("Fifth Avenue", 30), ("West 42nd Street", 20)], found.Fronts.Select(f => (f.Street, f.Metres)));
            AssertAt(found.Fronts[0].Point, -12, 25);
            AssertAt(found.Fronts[1].Point, 25, -7);

            var corner = Assert.Single(found.Corners);
            Assert.Equal(["Fifth Avenue", "West 42nd Street"], corner.Streets);
            AssertAt(corner.Point, -12, -7);
        }

        [Fact(DisplayName = "Street fronts - a cut-off corner isn't a front of its own, and the two sides still meet")]
        public async Task ChamferedCorner()
        {
            _fake.Streets["W  42 ST"] = [Line((-300, 0), (300, 0))];

            var found = await GetAsync(Shape((19, 10), (35, 10), (35, 40), (15, 40), (15, 14)));

            Assert.Equal(["Fifth Avenue", "West 42nd Street"], found.Fronts.Select(f => f.Street));
            AssertAt(Assert.Single(found.Corners).Point, -12, -7);
        }

        [Fact(DisplayName = "Street fronts - sides that run on in a line are one")]
        public async Task JoinsSidesInLine()
        {
            var found = await GetAsync(Shape((15, 110), (15, 100), (45, 100), (45, 130), (15, 130), (15.2, 120)));

            var front = Assert.Single(found.Fronts);
            Assert.Equal(30, front.Metres);
            AssertLine(front.Line, (15, 130), (15, 100));
        }

        [Fact(DisplayName = "Street fronts - a curved side is one front with at most 8 positions")]
        public async Task CurvedFront()
        {
            // A quarter of a circle of 60 m, along a street that curves 15 m outside it
            _fake.Streets.Clear();
            _fake.Streets["ASTOR PL"] = [Line([.. Arc(75, 30)])];

            var found = await GetAsync(Shape([(0, 0), .. Arc(60, 30)]));

            var front = Assert.Single(found.Fronts);
            Assert.Equal("Astor Place", front.Street);
            Assert.InRange(front.Line.Count, 4, 8);
            Assert.InRange(front.Metres, 92, 94.3);

            // The line follows the curve in straight pieces, so its middle is within a few metres of the curve's
            var middle = (60 + 27) / Math.Sqrt(2);
            AssertAt(front.Point, middle, middle, within: 3);
        }

        [Fact(DisplayName = "Street fronts - across an avenue with a median, the point is past both its centre lines")]
        public async Task DividedAvenue()
        {
            _fake.Streets.Clear();
            _fake.Streets["PARK AVE"] = [Line((0, -500), (0, 500)), Line((-20, 500), (-20, -500))];

            var found = await GetAsync(Shape((10, 100), (40, 100), (40, 120), (10, 120)));

            // 10 m to the near line and 30 m to the far one: 40 m wide
            AssertAt(Assert.Single(found.Fronts).Point, -27, 110);
        }

        [Fact(DisplayName = "Street fronts - a court's wall behind the building's own wing isn't one")]
        public async Task CourtBehindItsOwnWing()
        {
            var found = await GetAsync(Shape((15, 0), (40, 0), (40, 30), (25, 30), (25, 10), (20, 10), (20, 30), (15, 30)));

            Assert.Equal(30, Assert.Single(found.Fronts).Metres);
        }

        [Fact(DisplayName = "Street fronts - a shape in several parts has the sides of each")]
        public async Task SeveralParts()
        {
            var shape = new MultiPolygon([Shape((15, 100), (45, 100), (45, 107), (15, 107)), Shape((15, 200), (45, 200), (45, 220), (15, 220))]);

            var found = await GetAsync(shape);

            Assert.Equal([20, 7], found.Fronts.Select(f => f.Metres));
        }

        [Theory(DisplayName = "Street fronts - none without a street near and along a side of some length")]
        [InlineData(31, 20)]
        [InlineData(15, 3.9)]
        [InlineData(1, 20)]
        public async Task NoFront(double east, double length)
        {
            var found = await GetAsync(Shape((east, 100), (east + 30, 100), (east + 30, 100 + length), (east, 100 + length)));

            Assert.Empty(found.Fronts);
            Assert.Empty(found.Corners);
        }

        [Theory(DisplayName = "Street fronts - a street passes a side when it runs along at least half of it")]
        [InlineData(95, 105, 0)]
        [InlineData(0, 140, 1)]
        [InlineData(0, 105, 1)]
        [InlineData(0, 60, 0)]
        public async Task StreetAlongPartOfTheSide(double from, double to, int fronts)
        {
            _fake.Streets["5 AVE"] = [Line((0, from), (0, to))];

            Assert.Equal(fronts, (await GetAsync(Shape((15, 50), (45, 50), (45, 150), (15, 150)))).Fronts.Count);
        }

        [Fact(DisplayName = "Street fronts - on the narrowest street the point is still across its centre line")]
        public async Task NarrowStreet()
        {
            var found = await GetAsync(Shape((2.5, 100), (30, 100), (30, 110), (2.5, 110)));

            AssertAt(Assert.Single(found.Fronts).Point, -1.25, 105);
        }

        [Fact(DisplayName = "Street fronts - sharp and inward corners have no point across")]
        public async Task NoCornerAcross()
        {
            // Inward: the two streets cross inside an L; sharp: two streets that meet at 20 degrees
            _fake.Streets["W  42 ST"] = [Line((-300, 0), (300, 0))];
            var inward = await GetAsync(Shape((-15, 15), (-15, 40), (-40, 40), (-40, -40), (40, -40), (40, -15), (-15, -15)));
            Assert.Empty(inward.Corners);

            _fake.Streets.Clear();
            _fake.Streets["BROADWAY"] = [Line((-15, 0), (-15, 300))];
            _fake.Streets["7 AVE"] = [Line((20, 0), (129, 300))];
            _fake.Streets["W  46 ST"] = [];
            var sharp = await GetAsync(Shape((0, 20), (43.7, 140), (0, 140)));
            Assert.Equal(["Broadway", "Seventh Avenue"], sharp.Fronts.Select(f => f.Street).Order());
            Assert.Empty(sharp.Corners);
        }

        [Fact(DisplayName = "Street fronts - a shape without an area has none")]
        public async Task NoArea()
        {
            Assert.Empty((await GetAsync(Shape((15, 100), (15, 100), (15, 100)))).Fronts);
            Assert.Empty((await GetAsync(Shape((15, 100), (45, 100), (45, 100)))).Corners);
        }

        [Fact(DisplayName = "Street fronts - an outline that crosses itself doesn't fail")]
        public async Task CrossesItself()
        {
            Assert.NotNull(await GetAsync(Shape((15, 100), (45, 130), (45, 100), (15, 130))));
        }

        [Fact(DisplayName = "Street fronts - a street that ends before the side doesn't pass it")]
        public async Task StreetEndsBefore()
        {
            _fake.Streets["5 AVE"] = [Line((0, -500), (0, 90))];

            Assert.Empty((await GetAsync(Shape((15, 100), (45, 100), (45, 107), (15, 107)))).Fronts);
        }

        [Fact(DisplayName = "Street fronts - asks for the built streets around the shape, once a day")]
        public async Task AsksForTheArea()
        {
            var shape = Shape((15, 100), (45, 100), (45, 107), (15, 107));
            await GetAsync(shape);
            await GetAsync(shape);

            var query = Assert.Single(_fake.Queries);
            Assert.Contains("status='2' AND rw_type in('1','5','7') AND intersects(the_geom,'POLYGON((", query, StringComparison.Ordinal);
        }

        private static IEnumerable<(double East, double North)> Arc(double radius, int steps) =>
            Enumerable.Range(0, steps + 1).Select(i => Math.PI / 2 * i / steps).Select(a => (radius * Math.Cos(a), radius * Math.Sin(a)));

        private static double[][] Line(params (double East, double North)[] points) =>
            [.. points.Select(p => FakeCenterline.At(p.East, p.North))];

        private static Polygon Shape(params (double East, double North)[] points)
        {
            var ring = Line(points).Select(p => new Coordinate(p[0], p[1])).ToList();
            ring.Add(ring[0].Copy());
            return new Polygon(new LinearRing([.. ring]));
        }

        private static void AssertLine(IReadOnlyList<StreetPosition> line, params (double East, double North)[] expected)
        {
            Assert.Equal(expected.Length, line.Count);
            var ends = Math.Abs(line[0].Lat - FakeCenterline.At(expected[0].East, expected[0].North)[1]) < 1e-5 ? expected : expected.Reverse();
            foreach (var (position, at) in line.Zip(ends))
            {
                AssertAt(position, at.East, at.North);
            }
        }

        private static void AssertAt(StreetPosition position, double east, double north, double within = 0.2)
        {
            var expected = FakeCenterline.At(east, north);
            var metres = FakeCenterline.MetresPerDegree;
            Assert.InRange((position.Lon - expected[0]) * metres * Math.Cos(expected[1] * Math.PI / 180), -within, within);
            Assert.InRange((position.Lat - expected[1]) * metres, -within, within);
        }

        private Task<StreetFronts> GetAsync(Geometry shape) => _service.GetFrontsAsync(shape, TestContext.Current.CancellationToken);
    }
}
