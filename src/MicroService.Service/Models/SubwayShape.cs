using MicroService.Service.Models.Base;
using MicroService.Service.Models.Enum;
using MicroService.Service.Models.Enum.Attributes;

namespace MicroService.Service.Models
{
    /// <summary>
    /// One subway entrance or exit from the MTA's Subway Entrances and Exits: 2024 (data.ny.gov
    /// i9wp-a4ja), written to the shapefile by scripts/refresh-shapes.py.
    /// </summary>
    [ShapeProperties(ShapeProperties.Subway)]
    public class SubwayShape : ShapeBase
    {
        /// <summary>MTA Station ID, as in Stations.csv.</summary>
        [FeatureName("station_id")]
        public int StationId { get; set; }

        /// <summary>MTA Complex ID: stations in one complex are connected.</summary>
        [FeatureName("complex_id")]
        public int ComplexId { get; set; }

        [FeatureName("gtfs_stop")]
        public string GtfsStopId { get; set; } = string.Empty;

        /// <summary>The station's name, e.g. "Cathedral Pkwy (110 St)".</summary>
        [FeatureName("stop_name")]
        public string StopName { get; set; } = string.Empty;

        /// <summary>The line the station is on, e.g. "Broadway - 7Av".</summary>
        [FeatureName("line")]
        public string Line { get; set; } = string.Empty;

        [FeatureName("division")]
        public string Division { get; set; } = string.Empty;

        /// <summary>MTA borough code: M, Bx, B, Q, SI.</summary>
        [FeatureName("borough")]
        public string Borough { get; set; } = string.Empty;

        /// <summary>The station's daytime routes separated by spaces, e.g. "2 3 4 5 B D N Q R".</summary>
        [FeatureName("routes")]
        public string Routes { get; set; } = string.Empty;

        /// <summary>The MTA entrance type: Stair, Elevator, Escalator, Station House, Easement - Street ...</summary>
        [FeatureName("type")]
        public string EntranceType { get; set; } = string.Empty;

        /// <summary>YES when the entrance can be used to enter.</summary>
        [FeatureName("entry")]
        public string EntryAllowed { get; set; } = string.Empty;

        /// <summary>YES when the entrance can be used to leave.</summary>
        [FeatureName("exit")]
        public string ExitAllowed { get; set; } = string.Empty;

        public double Distance { get; set; }
    }
}
