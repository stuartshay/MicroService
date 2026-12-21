using MicroService.Service.Models.Base;
using MicroService.Service.Models.Enum;
using MicroService.Service.Models.Enum.Attributes;

namespace MicroService.Service.Models
{
    /// <summary>
    /// A zone of a larger NYC park (NYC Parks, NYC Open Data 4j29-i5ry): one of the sections the
    /// park is inspected in, or a sitting area, as scripts/refresh-shapes.py writes it.
    /// </summary>
    [ShapeProperties(ShapeProperties.ParkZones)]
    public class ParkZoneShape : ShapeBase
    {
        /// <summary>The zone's id: M010-ZN34</summary>
        [FeatureCollection]
        [FeatureName("zone")]
        public string Zone { get; set; } = string.Empty;

        /// <summary>The zone's description, the park first: Central Park-Reservoir (Northwest)</summary>
        [FeatureCollection]
        [FeatureName("name")]
        public string Name { get; set; } = string.Empty;

        [FeatureCollection]
        [FeatureName("park")]
        public string Park { get; set; } = string.Empty;

        /// <summary>The park's property number: M010</summary>
        [FeatureCollection]
        [FeatureName("gispropnum")]
        public string PropertyNumber { get; set; } = string.Empty;

        /// <summary>Its bounds in words: West Drive To 92 St, Reservoir, East Drive, 97 St Transverse</summary>
        [FeatureCollection]
        [FeatureName("location")]
        public string Location { get; set; } = string.Empty;

        [FeatureCollection]
        [FeatureName("acres")]
        public double Acres { get; set; }

        /// <summary>B, M, Q, R or X</summary>
        [FeatureCollection]
        [FeatureName("borough")]
        public string Borough { get; set; } = string.Empty;

        /// <summary>The Parks district that looks after it: M-13</summary>
        [FeatureCollection]
        [FeatureName("district")]
        public string District { get; set; } = string.Empty;
    }
}
