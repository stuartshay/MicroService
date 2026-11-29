using MicroService.Service.Configuration;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO.Converters;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MicroService.Service.Services.Subway
{
    /// <summary>
    /// The subway station outlines from OpenStreetMap (files/Subway_Station_Outlines/outlines.geojson,
    /// written by scripts/refresh-outlines.py, under the ODbL): platform areas and station buildings
    /// tied to an MTA complex, and closed stations with their track. By complex or near a point.
    /// </summary>
    public class SubwayOutlineService
    {
        public const double DefaultRadiusMetres = 150;

        public const double MinRadiusMetres = 1;

        public const double MaxRadiusMetres = 1000;

        public const string Attribution = "© OpenStreetMap contributors";

        public const string License = "ODbL-1.0";

        public const string Folder = "Subway_Station_Outlines";

        public const string FileName = "outlines.geojson";

        // The kinds a complexes= lookup returns; tracks and closed stations have no complex
        private static readonly HashSet<string> ComplexKinds = new(StringComparer.Ordinal) { "platform", "building" };

        private const string CacheKey = "Subway:Outlines";

        // As long as the shapes stay in the shared cache (CachedShapefileDataReader)
        private static readonly TimeSpan Lifetime = TimeSpan.FromHours(3);

        private static readonly JsonSerializerOptions GeoJsonOptions = new()
        {
            Converters = { new GeoJsonConverterFactory() },
        };

        private readonly string _path;
        private readonly IMemoryCache _cache;

        /// <summary>
        /// Reads the outlines from the shape root (ShapeConfiguration:ShapeRootDirectory): the
        /// files-shapes mount in Cloud Run, the repository's files/ folder elsewhere.
        /// </summary>
        public SubwayOutlineService(IOptions<ApplicationOptions> options, IMemoryCache cache)
        {
            ArgumentNullException.ThrowIfNull(options);
            var root = options.Value.ShapeConfiguration?.ShapeSystemRootDirectory
                ?? throw new InvalidOperationException("ShapeConfiguration:ShapeRootDirectory configuration is required.");
            _path = Path.Join(root, Folder, FileName);
            _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        }

        /// <summary>
        /// The platforms and buildings of the given station complexes, by complex (then in the
        /// file's order), as a GeoJSON FeatureCollection. A complex with no outline adds none.
        /// </summary>
        public string GetByComplexesGeoJson(IReadOnlyCollection<int> complexes)
        {
            ArgumentNullException.ThrowIfNull(complexes);

            var wanted = complexes.ToHashSet();
            var outlines = GetOutlines()
                .Where(o => o.ComplexId is int id && wanted.Contains(id) && ComplexKinds.Contains(o.Kind))
                .OrderBy(o => o.ComplexId);

            return ToGeoJson(outlines);
        }

        /// <summary>
        /// Every outline (any kind) whose geometry comes within <paramref name="radiusMetres"/> of a
        /// point, nearest first, as a GeoJSON FeatureCollection.
        /// </summary>
        public string GetNearGeoJson(double latitude, double longitude, double radiusMetres)
        {
            var outlines = GetOutlines()
                .Where(o => MayBeWithin(o.Geometry.EnvelopeInternal, latitude, longitude, radiusMetres))
                .Select(o => (Outline: o, Distance: DistanceMetres(o.Geometry, latitude, longitude)))
                .Where(o => o.Distance <= radiusMetres)
                .OrderBy(o => o.Distance)
                .Select(o => o.Outline);

            return ToGeoJson(outlines);
        }

        /// <summary>
        /// Metres from a point to a WGS84 geometry (0 inside a polygon), in an equirectangular
        /// projection around the point: within the 1000 m radius it is off by well under a metre.
        /// </summary>
        internal static double DistanceMetres(Geometry geometry, double latitude, double longitude)
        {
            var projected = geometry.Copy();
            projected.Apply(new LocalMetresFilter(latitude, longitude));
            return projected.Distance(projected.Factory.CreatePoint(new Coordinate(0, 0)));
        }

        /// <summary>
        /// The outlines in a GeoJSON FeatureCollection (the file's format), in file order.
        /// </summary>
        internal static List<SubwayOutline> Parse(string json)
        {
            var document = JsonNode.Parse(json)?.AsObject()
                ?? throw new InvalidDataException("The station outlines are not a GeoJSON FeatureCollection.");
            var features = document["features"]?.AsArray()
                ?? throw new InvalidDataException("The station outlines have no features.");

            return features
                .OfType<JsonObject>()
                .Select(ToOutline)
                .ToList();
        }

        private static SubwayOutline ToOutline(JsonObject feature)
        {
            var properties = feature["properties"]?.AsObject()
                ?? throw new InvalidDataException("A station outline has no properties.");
            var geometry = feature["geometry"].Deserialize<Geometry>(GeoJsonOptions)
                ?? throw new InvalidDataException($"Station outline {properties["osmId"]} has no geometry.");

            return new SubwayOutline(
                properties["kind"]?.GetValue<string>() ?? string.Empty,
                properties["complexId"]?.GetValue<int>(),
                geometry,
                feature);
        }

        /// <summary>
        /// False when the envelope is surely farther than the radius from the point (a cheap test
        /// before the distance).
        /// </summary>
        private static bool MayBeWithin(Envelope envelope, double latitude, double longitude, double radiusMetres)
        {
            var latitudeDegrees = radiusMetres / LocalMetresFilter.MetresPerDegree;
            var longitudeDegrees = latitudeDegrees / Math.Max(Math.Cos(latitude * Math.PI / 180), 0.01);
            return longitude >= envelope.MinX - longitudeDegrees && longitude <= envelope.MaxX + longitudeDegrees
                && latitude >= envelope.MinY - latitudeDegrees && latitude <= envelope.MaxY + latitudeDegrees;
        }

        private static string ToGeoJson(IEnumerable<SubwayOutline> outlines)
        {
            var features = new JsonArray();
            foreach (var outline in outlines)
            {
                features.Add(outline.Feature.DeepClone());
            }

            var collection = new JsonObject
            {
                ["type"] = "FeatureCollection",
                ["attribution"] = Attribution,
                ["license"] = License,
                ["features"] = features,
            };
            return collection.ToJsonString();
        }

        private List<SubwayOutline> GetOutlines() =>
            _cache.GetOrCreate(CacheKey, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = Lifetime;
                return Parse(File.ReadAllText(_path));
            })!;

        /// <summary>
        /// Moves lon/lat coordinates to metres east and north of an origin.
        /// </summary>
        private sealed class LocalMetresFilter : ICoordinateSequenceFilter
        {
            // Metres per degree on the mean Earth radius (6,371,008.8 m)
            internal const double MetresPerDegree = 6_371_008.8 * Math.PI / 180;

            private readonly double _latitude;
            private readonly double _longitude;
            private readonly double _scale;

            public LocalMetresFilter(double latitude, double longitude)
            {
                _latitude = latitude;
                _longitude = longitude;
                _scale = Math.Cos(latitude * Math.PI / 180);
            }

            public bool Done => false;

            public bool GeometryChanged => true;

            public void Filter(CoordinateSequence seq, int i)
            {
                seq.SetX(i, (seq.GetX(i) - _longitude) * _scale * MetresPerDegree);
                seq.SetY(i, (seq.GetY(i) - _latitude) * MetresPerDegree);
            }
        }
    }

    /// <summary>
    /// A station outline: its kind (platform, building, track or closedStation), MTA complex (none
    /// for track and closedStation), geometry, and the GeoJSON feature it is served as.
    /// </summary>
    internal sealed record SubwayOutline(string Kind, int? ComplexId, Geometry Geometry, JsonObject Feature);
}
