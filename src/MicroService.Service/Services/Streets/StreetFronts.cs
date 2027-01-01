using System.Collections.Generic;

namespace MicroService.Service.Services.Streets
{
    /// <summary>
    /// A position in WGS84 decimal degrees.
    /// </summary>
    public sealed record StreetPosition(double Lat, double Lon);

    /// <summary>
    /// A side of a shape that faces a street.
    /// </summary>
    /// <param name="Street">The street's name as people write it, e.g. Fifth Avenue or West 23rd Street.</param>
    /// <param name="Line">2 to 8 positions from one end of the side to the other; more than 2 when it bends.</param>
    /// <param name="Metres">How long the side is.</param>
    /// <param name="Point">Where a visitor sees it from: the far sidewalk, straight out from its middle.</param>
    public sealed record StreetFront(string Street, IReadOnlyList<StreetPosition> Line, double Metres, StreetPosition Point);

    /// <summary>
    /// Two fronts on different streets that meet, and the corner diagonally across, where both show.
    /// </summary>
    public sealed record StreetCorner(IReadOnlyList<string> Streets, StreetPosition Point);

    /// <summary>
    /// A shape's street sides, longest first, and the corners where two of them meet.
    /// </summary>
    public sealed record StreetFronts(IReadOnlyList<StreetFront> Fronts, IReadOnlyList<StreetCorner> Corners);
}
