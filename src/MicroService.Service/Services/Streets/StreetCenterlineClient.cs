using MicroService.Data.Enum;
using Microsoft.Extensions.Caching.Memory;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO.Converters;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MicroService.Service.Services.Streets
{
    /// <summary>
    /// One street name in the centerline, with its borough and how many segments it has.
    /// </summary>
    public sealed record StreetName(string Name, string Borough, int Segments);

    /// <summary>
    /// A street's segments and the centerline spelling they were found under; none when no spelling matched.
    /// </summary>
    public sealed record StreetSegments(string? Spelling, IReadOnlyList<Geometry> Segments);

    /// <summary>
    /// One segment of a street, under its centerline spelling.
    /// </summary>
    public sealed record StreetSegment(string Name, Geometry Shape);

    /// <summary>
    /// The city's Street Centerline (CSCL, NYC Open Data <c>inkn-q76z</c>), read through the Socrata
    /// API: a street's segments by name and borough, and street names matching a search. Answers are
    /// kept a day in memory; the centerline changes a few times a year.
    /// </summary>
    public class StreetCenterlineClient
    {
        /// <summary>
        /// The dataset's rows endpoint, relative to https://data.cityofnewyork.us/.
        /// </summary>
        public const string ResourcePath = "resource/inkn-q76z.json";

        private const int MaxSegments = 5000;

        private const int MaxSearchResults = 20;

        private static readonly TimeSpan Lifetime = TimeSpan.FromDays(1);

        private static readonly JsonSerializerOptions GeoJsonOptions = new()
        {
            Converters = { new GeoJsonConverterFactory() },
        };

        private readonly HttpClient _http;
        private readonly IMemoryCache _cache;

        public StreetCenterlineClient(HttpClient http, IMemoryCache cache)
        {
            _http = http ?? throw new ArgumentNullException(nameof(http));
            _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        }

        /// <summary>
        /// The segments of the street named <paramref name="name"/> (normalized, <see cref="StreetNames.Normalize"/>)
        /// in the borough, in WGS84, under the first of its <see cref="StreetNames.Spellings"/> the centerline has.
        /// </summary>
        public async Task<StreetSegments> GetSegmentsAsync(string name, Borough borough, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(name);
            var key = $"streets|segments|{(int)borough}|{name}";
            if (_cache.TryGetValue(key, out StreetSegments? cached) && cached is not null)
            {
                return cached;
            }

            var spellings = StreetNames.Spellings(name);
            var where = $"boroughcode='{(int)borough}' AND full_street_name in({string.Join(',', spellings.Select(n => $"'{Quote(n)}'"))})";
            var query = $"?$select=full_street_name,the_geom&$where={Uri.EscapeDataString(where)}&$limit={MaxSegments}";
            using var document = await GetJsonAsync(query, cancellationToken).ConfigureAwait(false);

            var bySpelling = new Dictionary<string, List<Geometry>>(StringComparer.Ordinal);
            foreach (var row in document.RootElement.EnumerateArray())
            {
                if (ToSegment(row) is var (spelling, geometry))
                {
                    if (!bySpelling.TryGetValue(spelling, out var list))
                    {
                        bySpelling[spelling] = list = [];
                    }

                    list.Add(geometry);
                }
            }

            // Two spellings can be two streets (EAST DR and E  DR), so only the first one found is used
            var found = spellings.FirstOrDefault(bySpelling.ContainsKey);
            var segments = new StreetSegments(found, found is null ? [] : bySpelling[found]);

            _cache.Set(key, segments, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = Lifetime,
                Size = (segments.Segments.Sum(s => s.NumPoints) * 16) + 64,
            });
            return segments;
        }

        /// <summary>
        /// The built streets in or through an area in WGS84: streets, boardwalks and step streets, not
        /// highways, ramps, alleys, driveways or park paths.
        /// </summary>
        public async Task<IReadOnlyList<StreetSegment>> GetStreetsAroundAsync(Envelope area, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(area);

            // Out to a thousandth of a degree, so buildings near each other share an answer
            var (west, south) = (Math.Floor(area.MinX * 1000) / 1000, Math.Floor(area.MinY * 1000) / 1000);
            var (east, north) = (Math.Ceiling(area.MaxX * 1000) / 1000, Math.Ceiling(area.MaxY * 1000) / 1000);
            var box = string.Create(CultureInfo.InvariantCulture, $"{west:F3} {south:F3},{east:F3} {south:F3},{east:F3} {north:F3},{west:F3} {north:F3},{west:F3} {south:F3}");
            var key = $"streets|around|{box}";
            if (_cache.TryGetValue(key, out IReadOnlyList<StreetSegment>? cached) && cached is not null)
            {
                return cached;
            }

            var where = $"status='2' AND rw_type in('1','5','7') AND intersects(the_geom,'POLYGON(({box}))')";
            var query = $"?$select=full_street_name,the_geom&$where={Uri.EscapeDataString(where)}&$limit={MaxSegments}";
            using var document = await GetJsonAsync(query, cancellationToken).ConfigureAwait(false);
            var segments = document.RootElement.EnumerateArray().Select(ToSegment).OfType<StreetSegment>().ToList();

            _cache.Set(key, segments, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = Lifetime,
                Size = (segments.Sum(s => s.Shape.NumPoints) * 16) + 64,
            });
            return segments;
        }

        /// <summary>
        /// The street names that contain <paramref name="text"/> (CSCL spelling), in one borough or all,
        /// most segments first.
        /// </summary>
        public async Task<IReadOnlyList<StreetName>> SearchAsync(string text, Borough? borough, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(text);
            var key = $"streets|search|{(borough is null ? 0 : (int)borough)}|{text}";
            if (_cache.TryGetValue(key, out IReadOnlyList<StreetName>? cached) && cached is not null)
            {
                return cached;
            }

            using var document = await GetJsonAsync(SearchQuery(text, borough), cancellationToken).ConfigureAwait(false);
            var names = document.RootElement.EnumerateArray()
                .Select(ToStreetName)
                .OfType<StreetName>()
                .ToList();

            _cache.Set(key, names, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = Lifetime,
                Size = (names.Count * 64) + 64,
            });
            return names;
        }

        /// <summary>
        /// The names containing any spelling of <paramref name="text"/> (CSCL pads a leading one-letter
        /// direction with two spaces), with their segment counts, most first.
        /// </summary>
        private static string SearchQuery(string text, Borough? borough)
        {
            var likes = StreetNames.Spellings(text).Select(t => $"upper(full_street_name) like '%{Quote(t)}%'");
            var where = $"({string.Join(" OR ", likes)})"
                + (borough is null ? string.Empty : $" AND boroughcode='{(int)borough}'");
            return "?$select=full_street_name,boroughcode,count(*) AS segments"
                + $"&$where={Uri.EscapeDataString(where)}"
                + "&$group=full_street_name,boroughcode&$order=segments DESC"
                + $"&$limit={MaxSearchResults}";
        }

        /// <summary>
        /// A row as a street's segment, or null without a name or a usable shape.
        /// </summary>
        private static StreetSegment? ToSegment(JsonElement row) =>
            Text(row, "full_street_name") is { } name && row.TryGetProperty("the_geom", out var shape) && shape.ValueKind == JsonValueKind.Object
                && shape.Deserialize<Geometry>(GeoJsonOptions) is { IsEmpty: false } geometry
                ? new StreetSegment(name, geometry)
                : null;

        /// <summary>
        /// A search row as a name, or null without a name or a known borough; a row without a count has 0.
        /// </summary>
        private static StreetName? ToStreetName(JsonElement row)
        {
            var name = Text(row, "full_street_name");
            if (string.IsNullOrWhiteSpace(name)
                || !int.TryParse(Text(row, "boroughcode"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
                || !Enum.IsDefined(typeof(Borough), number))
            {
                return null;
            }

            var segments = int.TryParse(Text(row, "segments"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) ? count : 0;
            return new StreetName(StreetNames.Collapse(name), ((Borough)number).ToString(), segments);
        }

        private static string? Text(JsonElement row, string property) =>
            row.TryGetProperty(property, out var value) ? value.GetString() : null;

        private async Task<JsonDocument> GetJsonAsync(string query, CancellationToken cancellationToken)
        {
            using var response = await _http.GetAsync(new Uri(ResourcePath + query, UriKind.Relative), cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                document.Dispose();
                throw new HttpRequestException("The street centerline did not return a list.");
            }

            return document;
        }

        // SoQL string literals double their single quotes
        private static string Quote(string value) => value.Replace("'", "''", StringComparison.Ordinal);
    }
}
