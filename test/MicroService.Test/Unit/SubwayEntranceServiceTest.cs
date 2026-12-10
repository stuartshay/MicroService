using MicroService.Service.Models;
using MicroService.Service.Services.Subway;
using NetTopologySuite.Geometries;
using Xunit;

namespace MicroService.Test.Unit
{
    [Trait("Category", "Unit")]
    public class SubwayEntranceServiceTest
    {
        private static readonly GeometryFactory Factory = new(new PrecisionModel(), 4326);

        [Theory(DisplayName = "Subway entrances - elevator is true exactly when the type is Elevator")]
        [InlineData("Elevator", true)]
        [InlineData("elevator", true)]
        [InlineData("Stair", false)]
        [InlineData("Escalator", false)]
        [InlineData("Stair/Escalator", false)]
        [InlineData("", false)]
        public void ToEntrance_Elevator(string type, bool elevator)
        {
            var entrance = SubwayEntranceService.ToEntrance(Shape(type, "YES", "YES"));

            Assert.NotNull(entrance);
            Assert.Equal(elevator, entrance.Elevator);
            Assert.Equal(type, entrance.Type);
        }

        [Theory(DisplayName = "Subway entrances - entry and exit read the MTA's YES and NO")]
        [InlineData("YES", "YES", true, true)]
        [InlineData("NO", "YES", false, true)]
        [InlineData("YES", "NO", true, false)]
        [InlineData(" yes ", "", true, false)]
        public void ToEntrance_EntryAndExit(string entry, string exit, bool expectedEntry, bool expectedExit)
        {
            var entrance = SubwayEntranceService.ToEntrance(Shape("Stair", entry, exit));

            Assert.NotNull(entrance);
            Assert.Equal(expectedEntry, entrance.Entry);
            Assert.Equal(expectedExit, entrance.Exit);
        }

        [Fact(DisplayName = "Subway entrances - a feature has the point and the eight properties")]
        public void ToFeature_PointAndProperties()
        {
            var entrance = SubwayEntranceService.ToEntrance(Shape("Elevator", "YES", "NO"))!;

            var feature = SubwayEntranceService.ToFeature(entrance);

            var point = Assert.IsType<Point>(feature.Geometry);
            Assert.Equal(-73.966413, point.X);
            Assert.Equal(40.8042714, point.Y);
            Assert.Equal(
                ["type", "entry", "exit", "elevator", "stationId", "complexId", "stopName", "routes"],
                feature.Attributes.GetNames());
            Assert.Equal("Elevator", feature.Attributes["type"]);
            Assert.True(Assert.IsType<bool>(feature.Attributes["entry"]));
            Assert.False(Assert.IsType<bool>(feature.Attributes["exit"]));
            Assert.True(Assert.IsType<bool>(feature.Attributes["elevator"]));
            Assert.Equal(308, feature.Attributes["stationId"]);
            Assert.Equal(611, feature.Attributes["complexId"]);
            Assert.Equal("Cathedral Pkwy (110 St)", feature.Attributes["stopName"]);
            Assert.Equal(["1", "2", "A"], (string[])feature.Attributes["routes"]);
        }

        [Fact(DisplayName = "Subway entrances - a feature without a point is left out")]
        public void ToEntrance_NoPoint()
        {
            var shape = Shape("Stair", "YES", "YES");
            shape.Geometry = Factory.CreatePoint();

            Assert.Null(SubwayEntranceService.ToEntrance(shape));
        }

        [Theory(DisplayName = "Subway entrances - complexes are positive whole numbers, repeats counted once")]
        [InlineData("611,612", new[] { 611, 612 })]
        [InlineData(" 611 , 611 ,612", new[] { 611, 612 })]
        [InlineData("611,,612", new[] { 611, 612 })]
        public void TryParseComplexes_Valid(string value, int[] expected)
        {
            Assert.True(SubwayEntranceService.TryParseComplexes(value, out var complexes, out var error));
            Assert.Equal(expected, complexes);
            Assert.Empty(error);
        }

        [Theory(DisplayName = "Subway entrances - bad complexes say what is wrong")]
        [InlineData(null, "one or more MTA complex ids")]
        [InlineData(" , ", "one or more MTA complex ids")]
        [InlineData("611,abc", "'abc' is not an MTA complex id")]
        [InlineData("1.5", "'1.5' is not an MTA complex id")]
        [InlineData("+3", "'+3' is not an MTA complex id")]
        [InlineData("0", "'0' is not an MTA complex id")]
        [InlineData("99999999999", "'99999999999' is not an MTA complex id")]
        public void TryParseComplexes_Invalid(string? value, string message)
        {
            Assert.False(SubwayEntranceService.TryParseComplexes(value, out _, out var error));
            Assert.Contains(message, error, StringComparison.Ordinal);
        }

        [Theory(DisplayName = "Subway entrances - near is one lat,lon point")]
        [InlineData("40.803889,-73.966944", true)]
        [InlineData(" 40.803889 , -73.966944 ", true)]
        [InlineData("40.803889", false)]
        [InlineData("40.8,-73.9,1", false)]
        [InlineData("40,8;-73,9", false)]
        [InlineData("91,-73.9", false)]
        [InlineData("40.8,-181", false)]
        [InlineData("Infinity,-73.9", false)]
        [InlineData(null, false)]
        public void TryParsePoint(string? value, bool valid)
        {
            Assert.Equal(valid, SubwayEntranceService.TryParsePoint(value, out var latitude, out var longitude, out var error));
            if (valid)
            {
                Assert.Equal(40.803889, latitude);
                Assert.Equal(-73.966944, longitude);
                Assert.Empty(error);
            }
            else
            {
                Assert.NotEmpty(error);
            }
        }

        private static SubwayShape Shape(string type, string entry, string exit) => new()
        {
            StationId = 308,
            ComplexId = 611,
            StopName = "Cathedral Pkwy (110 St)",
            Routes = "A 2 1",
            EntranceType = type,
            EntryAllowed = entry,
            ExitAllowed = exit,
            Geometry = Factory.CreatePoint(new Coordinate(-73.966413, 40.8042714)),
        };
    }
}
