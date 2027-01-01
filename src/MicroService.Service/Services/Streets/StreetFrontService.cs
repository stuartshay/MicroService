using NetTopologySuite.Algorithm;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Utilities;
using NetTopologySuite.Index.Strtree;
using NetTopologySuite.Simplify;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MicroService.Service.Services.Streets
{
    /// <summary>
    /// The sides of a shape, such as a tax lot, that face a street, and where a visitor stands to see each.
    /// It only proposes: a lot can hold more than one building, and a square across the street can put a
    /// better point further away.
    /// </summary>
    public class StreetFrontService
    {
        /// <summary>
        /// The furthest a street's centre line can be from a side that faces it.
        /// </summary>
        public const double MaxStreetMetres = 30;

        /// <summary>
        /// The widest and highest shape a request takes: a large campus, not a park.
        /// </summary>
        public const double MaxShapeMetres = 1000;

        /// <summary>
        /// The most positions a shape has; the city's most detailed lots have a few hundred.
        /// </summary>
        public const int MaxShapePositions = 5000;

        /// <summary>
        /// The most positions a front's line has.
        /// </summary>
        public const int MaxLinePositions = 8;

        private const double MetresPerDegree = 111_320;

        private const int CoordinateDecimals = 6;

        // Closer than this, the line runs along the wall or through the lot, not past it
        private const double MinStreetMetres = 2;

        // The far roadway of an avenue with a median
        private const double MaxFarRoadwayMetres = 60;

        // From the building line across to the sidewalk, not the wall behind it
        private const double SidewalkMetres = 3;

        private const double MinFrontMetres = 4;

        // Smaller steps in a side than this don't bend it
        private const double StraightMetres = 0.5;

        // Two fronts still meet across a cut-off corner this long
        private const double MaxCornerCutMetres = 8;

        // A point further from the corner than this is down the street, not across it
        private const double MaxCornerMetres = 60;

        // Sine of the angle between the view and the street: a cut-off corner (45 degrees) faces neither street
        private const double MinFacingSine = 0.8;

        // A turn sharper than 45 degrees starts another front, even on the same street
        private static readonly double MinStraightOnCosine = Math.Cos(Math.PI / 4);

        private static readonly GeometryFactory Factory = new();

        private readonly StreetCenterlineClient _centerline;

        public StreetFrontService(StreetCenterlineClient centerline)
        {
            _centerline = centerline ?? throw new ArgumentNullException(nameof(centerline));
        }

        /// <summary>
        /// The street sides of a polygon or multipolygon in WGS84, longest first, with the corners where two meet.
        /// </summary>
        public async Task<StreetFronts> GetFrontsAsync(Geometry shape, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(shape);
            var plane = new Plane(shape.EnvelopeInternal.Centre);
            var around = shape.EnvelopeInternal.Copy();
            around.ExpandBy(MaxFarRoadwayMetres / plane.MetresPerLongitude, MaxFarRoadwayMetres / MetresPerDegree);

            var nearby = await _centerline.GetStreetsAroundAsync(around, cancellationToken).ConfigureAwait(false);
            var streets = new Streets(nearby, plane);

            var flat = shape.Copy();
            flat.Apply(new ToPlane(plane));
            flat.GeometryChanged();

            var fronts = new List<StreetFront>();
            var corners = new List<StreetCorner>();
            foreach (var runs in PolygonExtracter.GetPolygons(flat).OfType<Polygon>().Where(p => !p.IsEmpty).Select(p => Runs(Sides(p, flat, streets))))
            {
                fronts.AddRange(runs.Select(run => ToFront(run, flat, streets, plane)));
                corners.AddRange(Corners(runs, plane));
            }

            return new StreetFronts([.. fronts.OrderByDescending(f => f.Metres)], corners);
        }

        /// <summary>
        /// The outline's sides in order, counterclockwise, without the small steps, each with the street it faces.
        /// </summary>
        private static List<Side> Sides(Polygon polygon, Geometry shape, Streets streets)
        {
            var ring = polygon.ExteriorRing.Coordinates;
            if (!Orientation.IsCCW(ring))
            {
                ring = [.. ring.Reverse()];
            }

            // Start at the point furthest from the middle: it is a corner, so no side is cut in two
            var points = ring[..^1];
            var centre = polygon.EnvelopeInternal.Centre;
            var start = Array.IndexOf(points, points.MaxBy(p => p.Distance(centre)));
            points = [.. points[start..], .. points[..start], points[start]];
            points = DouglasPeuckerLineSimplifier.Simplify(points, StraightMetres);

            return [.. points.Zip(points.Skip(1)).Where(p => p.First.Distance(p.Second) > 0).Select(p => ToSide(p.First, p.Second, shape, streets))];
        }

        private static Side ToSide(Coordinate from, Coordinate to, Geometry shape, Streets streets)
        {
            var metres = from.Distance(to);
            var (east, north) = ((to.X - from.X) / metres, (to.Y - from.Y) / metres);

            // The outline runs counterclockwise, so the street is on the right
            var side = new Side(from, to, new Coordinate(north, -east), metres, null);
            return side with { View = Passing(side, shape, streets) };
        }

        /// <summary>
        /// The street that runs along a side: the one seen from at least two of its quarter, middle and three
        /// quarter points, so the end of a street that only touches the side isn't one. Null without one.
        /// </summary>
        private static View? Passing(Side side, Geometry shape, Streets streets)
        {
            double[] parts = [0.5, 0.25, 0.75];
            return parts
                .Select(part => Look(side.At(side.Metres * part), side.Out, shape, streets))
                .OfType<View>()
                .GroupBy(view => view.Street)
                .FirstOrDefault(seen => seen.Count() >= 2)?
                .First();
        }

        /// <summary>
        /// The street straight out from a side: the nearest one that runs along it, when the shape itself isn't
        /// in between. Null without one.
        /// </summary>
        private static View? Look(Coordinate from, Coordinate towards, Geometry shape, Streets streets)
        {
            var crossings = streets.Crossings(from, towards);
            if (crossings.Count == 0)
            {
                return null;
            }

            // A straightened curve runs a little inside the wall, so the view starts just past it
            var (name, near) = crossings.MinBy(c => c.Metres);
            if (near > MaxStreetMetres || shape.Intersects(Factory.CreateLineString([Along(from, towards, StraightMetres + 0.1), Along(from, towards, near)])))
            {
                return null;
            }

            // The building line to the near roadway is as far as the far roadway to the other side. An
            // avenue with a median has two centre lines; on any other street near and far are the same.
            // In an alley-wide street half of that is still across.
            var far = crossings.Where(c => c.Name == name).Max(c => c.Metres);
            return new View(name, far + Math.Max(near - SidewalkMetres, near / 2));
        }

        /// <summary>
        /// How far along the view it crosses a street's segment, or null when it misses it or the street runs away from it.
        /// </summary>
        private static double? Crossing(Coordinate from, Coordinate towards, Coordinate a, Coordinate b)
        {
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var cross = (towards.X * dy) - (towards.Y * dx);
            if (Math.Abs(cross) <= MinFacingSine * a.Distance(b))
            {
                return null;
            }

            var along = (((a.X - from.X) * towards.Y) - ((a.Y - from.Y) * towards.X)) / cross;
            return along is >= 0 and <= 1 ? (((a.X - from.X) * dy) - ((a.Y - from.Y) * dx)) / cross : null;
        }

        /// <summary>
        /// The fronts: sides next to each other on one street, as a curved front is, with the gap to the next one.
        /// </summary>
        private static List<Run> Runs(List<Side> sides)
        {
            if (sides.Count == 0)
            {
                return [];
            }

            // Start where a front starts, so none is cut in two
            var first = Enumerable.Range(0, sides.Count).FirstOrDefault(i => !Continues(sides[(i + sides.Count - 1) % sides.Count], sides[i]));
            var runs = new List<Run>();
            var lead = 0.0;
            List<Side> current = [];
            foreach (var side in sides[first..].Concat(sides[..first]))
            {
                if (current.Count > 0 && !Continues(current[^1], side))
                {
                    Close();
                }

                current.Add(side);
            }

            Close();
            return runs.Count == 0 ? runs : [.. runs.SkipLast(1), runs[^1] with { GapAfter = runs[^1].GapAfter + lead }];

            void Close()
            {
                var metres = current.Sum(s => s.Metres);
                if (current[0].View is not null && metres >= MinFrontMetres)
                {
                    runs.Add(new Run(current, metres, 0));
                }
                else if (runs.Count > 0)
                {
                    runs[^1] = runs[^1] with { GapAfter = runs[^1].GapAfter + metres };
                }
                else
                {
                    lead += metres;
                }

                current = [];
            }
        }

        private static bool Continues(Side side, Side next) =>
            side.View?.Street == next.View?.Street
            && (side.View is null || (side.Out.X * next.Out.X) + (side.Out.Y * next.Out.Y) > MinStraightOnCosine);

        private static StreetFront ToFront(Run run, Geometry shape, Streets streets, Plane plane)
        {
            // The side that holds the middle of the front, and the view from there
            var before = 0.0;
            var index = 0;
            while (index < run.Sides.Count - 1 && before + run.Sides[index].Metres < run.Metres / 2)
            {
                before += run.Sides[index].Metres;
                index++;
            }

            var side = run.Sides[index];
            var middle = side.At((run.Metres / 2) - before);
            var view = Look(middle, side.Out, shape, streets) is { } seen && seen.Street == side.View!.Street ? seen : side.View!;

            return new StreetFront(
                StreetNames.Display(view.Street),
                [.. Line(run).Select(plane.ToPosition)],
                Math.Round(run.Metres, 1),
                plane.ToPosition(Along(middle, side.Out, view.Metres)));
        }

        private static Coordinate[] Line(Run run)
        {
            Coordinate[] all = [run.Sides[0].From, .. run.Sides.Select(s => s.To)];
            var line = all;
            for (var tolerance = StraightMetres * 2; line.Length > MaxLinePositions; tolerance *= 1.5)
            {
                line = DouglasPeuckerLineSimplifier.Simplify(all, tolerance);
            }

            return line;
        }

        /// <summary>
        /// The corners where a front on one street meets the next on another, as seen from diagonally across.
        /// </summary>
        private static IEnumerable<StreetCorner> Corners(List<Run> runs, Plane plane)
        {
            for (var i = 0; i < runs.Count; i++)
            {
                var (run, next) = (runs[i], runs[(i + 1) % runs.Count]);
                var (a, b) = (run.Sides[^1], next.Sides[0]);
                if (run.GapAfter <= MaxCornerCutMetres && a.View!.Street != b.View!.Street && Across(a, b) is { } point)
                {
                    yield return new StreetCorner([StreetNames.Display(a.View.Street), StreetNames.Display(b.View.Street)], plane.ToPosition(point));
                }
            }
        }

        /// <summary>
        /// Where the far sidewalks of two sides' streets meet, or null when the sides don't make an outer corner.
        /// </summary>
        private static Coordinate? Across(Side a, Side b)
        {
            var turn = (a.Out.X * b.Out.Y) - (a.Out.Y * b.Out.X);
            if (turn <= 0.1)
            {
                return null;
            }

            // The point whose distance out from each side is that side's view
            var outA = (a.To.X * a.Out.X) + (a.To.Y * a.Out.Y) + a.View!.Metres;
            var outB = (b.From.X * b.Out.X) + (b.From.Y * b.Out.Y) + b.View!.Metres;
            var point = new Coordinate(((outA * b.Out.Y) - (outB * a.Out.Y)) / turn, ((outB * a.Out.X) - (outA * b.Out.X)) / turn);
            return point.Distance(a.To) <= MaxCornerMetres ? point : null;
        }

        private static Coordinate Along(Coordinate from, Coordinate direction, double metres) =>
            new(from.X + (direction.X * metres), from.Y + (direction.Y * metres));

        /// <summary>
        /// The street a side looks at, and how far out its far sidewalk is.
        /// </summary>
        private sealed record View(string Street, double Metres);

        private sealed record Side(Coordinate From, Coordinate To, Coordinate Out, double Metres, View? View)
        {
            public Coordinate At(double metres) => Along(From, new Coordinate(-Out.Y, Out.X), metres);
        }

        private sealed record Run(List<Side> Sides, double Metres, double GapAfter);

        /// <summary>
        /// The straight pieces of the centre lines near the shape, found by where they are.
        /// </summary>
        private sealed class Streets
        {
            private readonly STRtree<(string Name, Coordinate A, Coordinate B)> _pieces = new();

            public Streets(IEnumerable<StreetSegment> segments, Plane plane)
            {
                foreach (var (name, shape) in segments)
                {
                    foreach (var line in LineStringExtracter.GetLines(shape).Select(l => l.Coordinates.Select(plane.ToMetres).ToList()))
                    {
                        foreach (var (a, b) in line.Zip(line.Skip(1)))
                        {
                            _pieces.Insert(new Envelope(a, b), (name, a, b));
                        }
                    }
                }
            }

            /// <summary>
            /// The streets a view crosses that run along the side it is from, and how far out.
            /// </summary>
            public List<(string Name, double Metres)> Crossings(Coordinate from, Coordinate towards) =>
                [.. _pieces.Query(new Envelope(from, Along(from, towards, MaxFarRoadwayMetres)))
                    .Select(piece => (piece.Name, Metres: Crossing(from, towards, piece.A, piece.B)))
                    .Where(c => c.Metres is >= MinStreetMetres and <= MaxFarRoadwayMetres)
                    .Select(c => (c.Name, c.Metres!.Value))];
        }

        /// <summary>
        /// Metres east and north of a middle point; exact enough over one lot.
        /// </summary>
        private sealed class Plane(Coordinate middle)
        {
            public double MetresPerLongitude { get; } = MetresPerDegree * Math.Cos(middle.Y * Math.PI / 180);

            public Coordinate ToMetres(Coordinate at) =>
                new((at.X - middle.X) * MetresPerLongitude, (at.Y - middle.Y) * MetresPerDegree);

            public StreetPosition ToPosition(Coordinate at) => new(
                Math.Round(middle.Y + (at.Y / MetresPerDegree), CoordinateDecimals),
                Math.Round(middle.X + (at.X / MetresPerLongitude), CoordinateDecimals));
        }

        private sealed class ToPlane(Plane plane) : ICoordinateFilter
        {
            public void Filter(Coordinate coord)
            {
                var metres = plane.ToMetres(coord);
                (coord.X, coord.Y) = (metres.X, metres.Y);
            }
        }
    }
}
