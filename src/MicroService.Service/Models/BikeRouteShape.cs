using MicroService.Service.Models.Base;
using MicroService.Service.Models.Enum;
using MicroService.Service.Models.Enum.Attributes;

namespace MicroService.Service.Models
{
    /// <summary>
    /// A bike route (NYC DOT, NYC Open Data mzxg-pwib) as scripts/refresh-shapes.py writes it: the
    /// current routes only, each the street segments that share its details, with readable fields.
    /// </summary>
    [ShapeProperties(ShapeProperties.BikeRoutes)]
    public class BikeRouteShape : ShapeBase
    {
        /// <summary>The street or path: RIVERSIDE DR, HUDSON RIVER GREENWAY</summary>
        [FeatureCollection]
        [FeatureName("street")]
        public string Street { get; set; } = string.Empty;

        [FeatureCollection]
        [FeatureName("fromstreet")]
        public string FromStreet { get; set; } = string.Empty;

        [FeatureCollection]
        [FeatureName("tostreet")]
        public string ToStreet { get; set; } = string.Empty;

        /// <summary>DOT's facility class: I, II, III or L</summary>
        [FeatureCollection]
        [FeatureName("class")]
        public string Class { get; set; } = string.Empty;

        /// <summary>The class in words: Path or protected lane, Bike lane, Shared route or Link</summary>
        [FeatureCollection]
        [FeatureName("kind")]
        public string Kind { get; set; } = string.Empty;

        /// <summary>The lane types on its sides, each once: Protected, Conventional / Shared</summary>
        [FeatureCollection]
        [FeatureName("lanes")]
        public string Lanes { get; set; } = string.Empty;

        /// <summary>One-way or Two-way</summary>
        [FeatureCollection]
        [FeatureName("direction")]
        public string Direction { get; set; } = string.Empty;

        /// <summary>The year DOT installed it</summary>
        [FeatureCollection]
        [FeatureName("installed")]
        public int Installed { get; set; }

        /// <summary>The greenway system it is part of, such as Manhattan Waterfront; empty for a street route</summary>
        [FeatureCollection]
        [FeatureName("greenway")]
        public string Greenway { get; set; } = string.Empty;

        /// <summary>1 Manhattan, 2 Bronx, 3 Brooklyn, 4 Queens, 5 Staten Island</summary>
        [FeatureCollection]
        [FeatureName("boro")]
        public int BoroCode { get; set; }

        /// <summary>How many of DOT's street segments the route joins</summary>
        [FeatureCollection]
        [FeatureName("segments")]
        public int Segments { get; set; }
    }
}
