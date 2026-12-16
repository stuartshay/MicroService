using MicroService.Service.Mappings.Base;
using MicroService.Service.Models;
using NetTopologySuite.Features;
using System;
using System.Globalization;

namespace MicroService.Service.Mappings
{
    public class NationalRegisterHistoricPlacesShapeProfile : ShapeProfile<NationalRegisterHistoricPlacesShape>
    {
        protected NationalRegisterHistoricPlacesShapeProfile()
        {
        }

        public static NationalRegisterHistoricPlacesShape Map(Feature src)
        {
            ArgumentNullException.ThrowIfNull(src);

            return new NationalRegisterHistoricPlacesShape
            {
                ReferenceNumber = GetString(src, "nris"),
                ResourceName = GetString(src, "name"),
                Status = GetString(src, "status"),
                DateListed = DateTime.TryParseExact(GetString(src, "listed"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateListed)
                    ? dateListed
                    : default,
                NationalHistoricLandmarkDate = GetString(src, "nhl"),
                ResourceType = GetString(src, "restype"),
                Address = GetString(src, "address"),
                City = GetString(src, "city"),
                County = GetString(src, "county"),
                MultiplePropertyListing = GetString(src, "mps"),
                Link = GetString(src, "link"),
                Position = GetString(src, "position"),
                X = ParseDouble(src, "x"),
                Y = ParseDouble(src, "y"),
                BoundingBox = MapBoundingBox(src.BoundingBox),
                Geometry = src.Geometry,
            };
        }
    }
}
