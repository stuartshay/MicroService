using MicroService.Service.Interfaces;
using MicroService.Service.Mappings;
using MicroService.Service.Models;
using MicroService.Service.Models.Enum;
using MicroService.Service.Models.Enum.Attributes;
using MicroService.Service.Services.Base;
using Microsoft.Extensions.Logging;
using NetTopologySuite.Features;
using NetTopologySuite.Geometries;
using System.Collections.Generic;
using System.Linq;

namespace MicroService.Service.Services
{
    public class SubwayService : AbstractShapeService<SubwayShape>,
        IShapeService<SubwayShape>, IPointService<SubwayShape>
    {
        public SubwayService(ShapefileDataReaderResolver shapefileDataReaderResolver,
            ILogger<SubwayService> logger)
            : base(shapefileDataReaderResolver, logger, SubwayShapeProfile.Map)
        {
        }

        public override SubwayShape? GetFeatureLookup(double x, double y, Datum datum)
        {
            // The entrances are WGS84, so a NAD83 request is converted and a WGS84 one is used as is
            var point = ToShapePoint(x, y, datum);

            // The nearest entrance; the distance is in the shape's units (degrees)
            var nearest = GetFeatures()
                .Select(f => (Feature: f, Distance: f.Geometry.Distance(point)))
                .OrderBy(x => x.Distance)
                .FirstOrDefault();

            if (nearest.Feature is null)
            {
                return null;
            }

            var model = MapFeature(nearest.Feature);
            model.Distance = nearest.Distance;
            return model;
        }

        public FeatureCollection GetFeatureCollection(List<KeyValuePair<string, object>> attributes)
        {
            var featureCollection = new FeatureCollection();
            var features = GetFeatureLookup(attributes);

            foreach (var feature in features)
            {
                var featureAttributes = SubwayShapeProfile.ToDictionary(feature);
                featureAttributes.Add("ShapeColor", nameof(Color.Blue).ToLower());
                featureCollection.Add(new Feature(feature.Geometry, new AttributesTable(featureAttributes)));
            }

            return featureCollection;
        }

        public List<Point> FindPointsByRadius(Point center, double radius)
        {
            var result = new List<Point>();
            var features = GetFeatures();

            foreach (var feature in features)
            {
                var point = feature.Geometry as Point;
                if (point != null)
                {
                    var distance = center.Distance(point);
                    if (distance <= radius)
                    {
                        result.Add(point);
                    }
                }
            }

            return result;
        }
    }
}
