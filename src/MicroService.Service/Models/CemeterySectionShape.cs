using MicroService.Service.Models.Base;
using MicroService.Service.Models.Enum;
using MicroService.Service.Models.Enum.Attributes;

namespace MicroService.Service.Models
{
    /// <summary>
    /// A burial section of Green-Wood Cemetery, from the cemetery's own outlines (Alliance for
    /// Public Gardens GIS, Green-Wood Cemetery): its number or name and its outline.
    /// </summary>
    [ShapeProperties(ShapeProperties.CemeterySections)]
    public class CemeterySectionShape : ShapeBase
    {
        /// <summary>The section as the cemetery writes it: 35, 197A, N or ARBOR</summary>
        [FeatureCollection]
        [FeatureName("section")]
        public string Section { get; set; } = string.Empty;

        /// <summary>Its title on a map: Section 35, Arbor Section</summary>
        [FeatureCollection]
        [FeatureName("name")]
        public string Name { get; set; } = string.Empty;

        [FeatureCollection]
        [FeatureName("cemetery")]
        public string Cemetery { get; set; } = string.Empty;
    }
}
