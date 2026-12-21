using MicroService.Service.Interfaces;
using MicroService.Service.Mappings;
using MicroService.Service.Models;
using MicroService.Service.Models.Enum.Attributes;
using MicroService.Service.Services.Base;
using Microsoft.Extensions.Logging;
using NetTopologySuite.Features;
using System.Collections.Generic;

namespace MicroService.Service.Services
{
    public class ParkZonesService : AbstractShapeService<ParkZoneShape>, IShapeService<ParkZoneShape>
    {
        public ParkZonesService(ShapefileDataReaderResolver shapefileDataReaderResolver, ILogger<ParkZonesService> logger)
            : base(shapefileDataReaderResolver, logger, ParkZoneShapeProfile.Map)
        {
        }

        public FeatureCollection GetFeatureCollection(List<KeyValuePair<string, object>> attributes)
        {
            var featureCollection = new FeatureCollection();
            foreach (var feature in GetFeatureLookup(attributes))
            {
                var featureAttributes = ParkZoneShapeProfile.ToDictionary(feature);
                featureAttributes.Add("ShapeColor", nameof(Color.Yellow).ToLower());
                featureCollection.Add(new Feature(feature.Geometry, new AttributesTable(featureAttributes)));
            }

            return featureCollection;
        }
    }
}
