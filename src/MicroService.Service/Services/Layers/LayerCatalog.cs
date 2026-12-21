using MicroService.Service.Models.Enum;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MicroService.Service.Services.Layers
{
    /// <summary>
    /// One detail a layer's features show: a label and the shapefile field it comes from.
    /// </summary>
    public sealed record LayerDetail(string Label, string Field);

    /// <summary>
    /// A shape a map can draw as a layer (docs/archive/map-layers-plan-2026-11.md): its name, geometry
    /// (polygon, point or line), color,
    /// the field that names a feature and the details a click shows. A layer with a label field
    /// gives each feature a short label the map writes on it, such as a cemetery section's number
    /// (docs/cemetery-sections-plan.md). A layer with an id field can be asked for features by id,
    /// such as an NTA code or an LP number (NavigatorMapsAPI docs/map-outlines-plan.md).
    /// </summary>
    public sealed record LayerDefinition(
        ShapeProperties Shape,
        string Name,
        string Geometry,
        string Color,
        string Source,
        string DataUpdated,
        string TitleField,
        IReadOnlyList<LayerDetail> Details,
        string? LabelField = null,
        string? IdField = null)
    {
        public string Key => Shape.ToString();
    }

    /// <summary>
    /// The layers a map can draw. Colors are distinct from one another and from the place markers;
    /// every app draws a layer in the color given here.
    /// </summary>
    public static class LayerCatalog
    {
        public const string Polygon = "polygon";
        public const string Point = "point";
        public const string Line = "line";

        private const string LpNumber = "lp_number";

        public static IReadOnlyList<LayerDefinition> All { get; } =
        [
            new(ShapeProperties.BoroughBoundaries, "Borough Boundaries", Polygon, "#6B7280",
                "NYC Open Data gthc-hcne", "2026-11-02", "BoroName", []),
            new(ShapeProperties.HistoricDistricts, "Historic Districts", Polygon, "#B45309",
                "NYC Open Data skyk-mpzq", "2026-06-18", "area_name",
                [new("LP number", LpNumber), new("Designated", "desdate")], IdField: LpNumber),
            new(ShapeProperties.ScenicLandmarks, "Scenic Landmarks", Polygon, "#047857",
                "NYC Open Data qexa-qpj6", "2026-06-18", "scen_lm_na",
                [new("LP number", LpNumber), new("Designated", "desdate")], IdField: LpNumber),
            new(ShapeProperties.PrivatelyOwnedPublicSpaces, "Privately Owned Public Spaces", Point, "#7C3AED",
                "NYC Open Data rvih-nhyn", "2026-11-05", "building_a",
                [new("Building", "building_n"), new("Space", "public_spa"), new("Hours", "hour_of_ac"), new("Amenities", "amenities_")]),
            new(ShapeProperties.Greenstreets, "Greenstreets", Polygon, "#65A30D",
                "NYC Open Data mk9u-qu7i", "2026-11-02", "location",
                [new("Property", "gispropnum"), new("Status", "featuresta")]),
            new(ShapeProperties.Libraries, "Libraries", Point, "#2563EB",
                "NYC Open Data feuq-due4", "2016-06-22", "name",
                [new("System", "system"), new("Street", "streetname"), new("Website", "url")]),
            new(ShapeProperties.PostOffices, "Post Offices", Point, "#DC2626",
                "NYC Open Data bdha-6eqy", "2014-11-18", "name",
                [new("Street", "streetname"), new("ZIP code", "zip")]),
            new(ShapeProperties.CemeterySections, "Cemetery Sections", Polygon, "#BE185D",
                "Green-Wood Cemetery (Alliance for Public Gardens GIS)", "2026-12-03", "name",
                [new("Cemetery", "cemetery")], LabelField: "section"),
            new(ShapeProperties.NeighborhoodTabulationAreas, "Neighborhood Tabulation Areas", Polygon, "#0E7490",
                "NYC Open Data 9nt8-h7nd", "2026-11-02", "NTAName",
                [new("NTA code", "NTA2020"), new("CDTA", "CDTAName")], IdField: "NTA2020"),
            new(ShapeProperties.BikeRoutes, "Bike Routes", Line, "#EA580C",
                "NYC Open Data mzxg-pwib", "2026-07-24", "street",
                [new("Lane", "lanes"), new("Route", "kind"), new("From", "fromstreet"), new("To", "tostreet"),
                 new("Direction", "direction"), new("Greenway", "greenway"), new("Installed", "installed")]),
            new(ShapeProperties.ParkZones, "Park Zones", Polygon, "#CA8A04",
                "NYC Open Data 4j29-i5ry", "2026-12-02", "name",
                [new("Zone", "zone"), new("Park", "park"), new("Location", "location"), new("Acres", "acres")]),
        ];

        private static readonly Dictionary<string, LayerDefinition> ByKey =
            All.ToDictionary(l => l.Key, StringComparer.OrdinalIgnoreCase);

        /// <summary>The layer with this key in any case, or null.</summary>
        public static LayerDefinition? Find(string? key) =>
            key is not null && ByKey.TryGetValue(key.Trim(), out var layer) ? layer : null;
    }
}
