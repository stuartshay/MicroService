using MicroService.Service.Mappings.Base;
using MicroService.Service.Models;
using NetTopologySuite.Features;
using System;

namespace MicroService.Service.Mappings
{
    public class SubwayShapeProfile : ShapeProfile<SubwayShape>
    {
        protected SubwayShapeProfile()
        {
        }

        public static SubwayShape Map(Feature src)
        {
            ArgumentNullException.ThrowIfNull(src);

            return new SubwayShape
            {
                StationId = ParseInt(src, "station_id"),
                ComplexId = ParseInt(src, "complex_id"),
                GtfsStopId = GetString(src, "gtfs_stop").Trim(),
                StopName = GetString(src, "stop_name").Trim(),
                Line = GetString(src, "line").Trim(),
                Division = GetString(src, "division").Trim(),
                Borough = GetString(src, "borough").Trim(),
                Routes = GetString(src, "routes").Trim(),
                EntranceType = GetString(src, "type").Trim(),
                EntryAllowed = GetString(src, "entry").Trim(),
                ExitAllowed = GetString(src, "exit").Trim(),
                BoundingBox = MapBoundingBox(src.BoundingBox),
                Geometry = src.Geometry,
            };
        }
    }
}
