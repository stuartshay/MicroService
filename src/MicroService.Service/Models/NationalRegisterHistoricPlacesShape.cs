using MicroService.Service.Models.Base;
using MicroService.Service.Models.Enum;
using MicroService.Service.Models.Enum.Attributes;
using System;

namespace MicroService.Service.Models
{
    /// <summary>
    /// A New York State property on the National Register of Historic Places, from the
    /// National Park Service's National Register geospatial dataset and its NRIS table.
    /// </summary>
    [ShapeProperties(ShapeProperties.NationalRegisterHistoricPlaces)]
    public class NationalRegisterHistoricPlacesShape : ShapeBase
    {
        /// <summary>The NPS reference number (NRIS), e.g. 83001697.</summary>
        [FeatureName("nris")]
        public string ReferenceNumber { get; set; } = string.Empty;

        [FeatureName("name")]
        public string ResourceName { get; set; } = string.Empty;

        /// <summary>Listed, or Removed.</summary>
        [FeatureName("status")]
        public string Status { get; set; } = string.Empty;

        [FeatureName("listed")]
        public DateTime DateListed { get; set; }

        /// <summary>The National Historic Landmark designation date (yyyy-MM-dd), blank when none.</summary>
        [FeatureName("nhl")]
        public string NationalHistoricLandmarkDate { get; set; } = string.Empty;

        /// <summary>Building, District, Object, Site or Structure.</summary>
        [FeatureName("restype")]
        public string ResourceType { get; set; } = string.Empty;

        [FeatureName("address")]
        public string Address { get; set; } = string.Empty;

        [FeatureName("city")]
        public string City { get; set; } = string.Empty;

        [FeatureName("county")]
        public string County { get; set; } = string.Empty;

        /// <summary>The Multiple Property Submission the listing belongs to, blank when none.</summary>
        [FeatureName("mps")]
        public string MultiplePropertyListing { get; set; } = string.Empty;

        /// <summary>The nomination in the National Archives catalog.</summary>
        [FeatureName("link")]
        public string Link { get; set; } = string.Empty;

        /// <summary>
        /// point: the NPS point; polygon: a point inside the property's NPS polygon; manual: from
        /// scripts/national-register-positions.csv, where the NPS positions are outside the property's county.
        /// </summary>
        [FeatureName("position")]
        public string Position { get; set; } = string.Empty;

        [FeatureName("x")]
        public double X { get; set; }

        [FeatureName("y")]
        public double Y { get; set; }
    }
}
