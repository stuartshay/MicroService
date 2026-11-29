using MicroService.Service.Models;
using Microsoft.Extensions.Caching.Memory;
using NetTopologySuite.Features;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO.Converters;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace MicroService.Service.Services.Subway
{
    /// <summary>
    /// The MTA's subway entrances and exits (the Subway shape, data.ny.gov i9wp-a4ja) as GeoJSON
    /// points, by station complex or near a point.
    /// </summary>
    public class SubwayEntranceService
    {
        public const double DefaultRadiusMetres = 150;

        public const double MinRadiusMetres = 1;

        public const double MaxRadiusMetres = 1000;

        public const int MaxComplexes = 300;

        public const string ElevatorType = "Elevator";

        private const string CacheKey = "Subway:Entrances";

        // As long as the shapes stay in the shared cache (CachedShapefileDataReader)
        private static readonly TimeSpan Lifetime = TimeSpan.FromHours(3);

        private static readonly JsonSerializerOptions GeoJsonOptions = new()
        {
            Converters = { new GeoJsonConverterFactory() },
        };

        private static readonly GeometryFactory Factory = new(new PrecisionModel(), 4326);

        private readonly SubwayService _entrances;
        private readonly IMemoryCache _cache;

        public SubwayEntranceService(SubwayService entrances, IMemoryCache cache)
        {
            _entrances = entrances ?? throw new ArgumentNullException(nameof(entrances));
            _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        }

        /// <summary>
        /// The entrances of the given station complexes, by complex then station, as a GeoJSON
        /// FeatureCollection. A complex with no entrances adds none.
        /// </summary>
        public string GetByComplexesGeoJson(IReadOnlyCollection<int> complexes)
        {
            ArgumentNullException.ThrowIfNull(complexes);

            var wanted = complexes.ToHashSet();
            var entrances = GetEntrances()
                .Where(e => wanted.Contains(e.ComplexId))
                .OrderBy(e => e.ComplexId)
                .ThenBy(e => e.StationId);

            return ToGeoJson(entrances);
        }

        /// <summary>
        /// The entrances within <paramref name="radiusMetres"/> of a point, nearest first, as a GeoJSON
        /// FeatureCollection.
        /// </summary>
        public string GetNearGeoJson(double latitude, double longitude, double radiusMetres)
        {
            var entrances = GetEntrances()
                .Select(e => (Entrance: e, Distance: SubwayStationLookupService.Distance(latitude, longitude, e.Latitude, e.Longitude)))
                .Where(e => e.Distance <= radiusMetres)
                .OrderBy(e => e.Distance)
                .ThenBy(e => e.Entrance.StationId)
                .Select(e => e.Entrance);

            return ToGeoJson(entrances);
        }

        /// <summary>
        /// Parses comma-separated MTA complex ids (positive whole numbers), at most <see cref="MaxComplexes"/>.
        /// </summary>
        /// <returns>False with a message saying what is wrong.</returns>
        public static bool TryParseComplexes(string? value, out List<int> complexes, out string error)
        {
            complexes = [];
            error = string.Empty;

            var parts = (value ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                error = "complexes is one or more MTA complex ids separated by ',', e.g. complexes=611,612.";
                return false;
            }

            if (parts.Length > MaxComplexes)
            {
                error = $"complexes has {parts.Length} ids; the most is {MaxComplexes}.";
                return false;
            }

            foreach (var part in parts)
            {
                if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id < 1)
                {
                    error = $"complexes id '{part}' is not an MTA complex id (a whole number from 1).";
                    return false;
                }

                complexes.Add(id);
            }

            complexes = complexes.Distinct().ToList();
            return true;
        }

        /// <summary>
        /// Parses one <c>lat,lon</c> point in decimal degrees (invariant culture).
        /// </summary>
        /// <returns>False with a message saying what is wrong.</returns>
        public static bool TryParsePoint(string? value, out double latitude, out double longitude, out string error)
        {
            latitude = 0;
            longitude = 0;
            error = string.Empty;

            var values = (value ?? string.Empty).Split(',', StringSplitOptions.TrimEntries);
            if (values.Length != 2
                || !double.TryParse(values[0], NumberStyles.Float, CultureInfo.InvariantCulture, out latitude)
                || !double.TryParse(values[1], NumberStyles.Float, CultureInfo.InvariantCulture, out longitude)
                || !double.IsFinite(latitude)
                || !double.IsFinite(longitude))
            {
                error = $"near '{value}' is not one lat,lon point in decimal degrees, e.g. near=40.803889,-73.966944.";
                return false;
            }

            if (latitude is < -90 or > 90 || longitude is < -180 or > 180)
            {
                error = $"near '{value}' is out of range: latitude is -90 to 90 and longitude -180 to 180.";
                return false;
            }

            return true;
        }

        /// <summary>
        /// The feature for an entrance: a point with type, entry, exit, elevator, stationId,
        /// complexId, stopName and routes.
        /// </summary>
        internal static Feature ToFeature(SubwayEntrance entrance) => new(
            Factory.CreatePoint(new Coordinate(entrance.Longitude, entrance.Latitude)),
            new AttributesTable
            {
                { "type", entrance.Type },
                { "entry", entrance.Entry },
                { "exit", entrance.Exit },
                { "elevator", entrance.Elevator },
                { "stationId", entrance.StationId },
                { "complexId", entrance.ComplexId },
                { "stopName", entrance.StopName },
                { "routes", entrance.Routes },
            });

        /// <summary>
        /// An entrance from the shape: the point, and its flags read from the MTA's YES/NO and type.
        /// </summary>
        internal static SubwayEntrance? ToEntrance(SubwayShape shape)
        {
            if (shape.Geometry is not Point point || point.IsEmpty)
            {
                return null;
            }

            return new SubwayEntrance(
                shape.EntranceType,
                IsYes(shape.EntryAllowed),
                IsYes(shape.ExitAllowed),
                string.Equals(shape.EntranceType, ElevatorType, StringComparison.OrdinalIgnoreCase),
                shape.StationId,
                shape.ComplexId,
                shape.StopName,
                SubwayStationLookupService.ParseRoutes(shape.Routes).ToArray(),
                point.Y,
                point.X);
        }

        private static bool IsYes(string value) => string.Equals(value.Trim(), "YES", StringComparison.OrdinalIgnoreCase);

        private static string ToGeoJson(IEnumerable<SubwayEntrance> entrances)
        {
            var collection = new FeatureCollection();
            foreach (var entrance in entrances)
            {
                collection.Add(ToFeature(entrance));
            }

            return JsonSerializer.Serialize(collection, GeoJsonOptions);
        }

        private List<SubwayEntrance> GetEntrances() =>
            _cache.GetOrCreate(CacheKey, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = Lifetime;
                return _entrances.GetFeatureList()
                    .Select(ToEntrance)
                    .OfType<SubwayEntrance>()
                    .ToList();
            })!;
    }

    /// <summary>
    /// A subway entrance or exit.
    /// </summary>
    /// <param name="Type">The MTA entrance type, e.g. Stair, Elevator, Escalator, Station House.</param>
    /// <param name="Entry">True when it can be used to enter.</param>
    /// <param name="Exit">True when it can be used to leave.</param>
    /// <param name="Elevator">True when the type is Elevator.</param>
    /// <param name="StationId">MTA Station ID.</param>
    /// <param name="ComplexId">MTA Complex ID.</param>
    /// <param name="StopName">The station's name.</param>
    /// <param name="Routes">The station's daytime routes, 1-7 then letters.</param>
    /// <param name="Latitude">WGS84 latitude.</param>
    /// <param name="Longitude">WGS84 longitude.</param>
    internal sealed record SubwayEntrance(
        string Type,
        bool Entry,
        bool Exit,
        bool Elevator,
        int StationId,
        int ComplexId,
        string StopName,
        string[] Routes,
        double Latitude,
        double Longitude);
}
