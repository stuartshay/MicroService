#!/usr/bin/env python3
"""Refresh shapes in files/ from their NYC Open Data datasets, and add new ones.

Each shape is exported from its dataset as a WGS 84 shapefile
(https://data.cityofnewyork.us/api/geospatial/<id>?method=export&format=Shapefile, or the
same export on data.ny.gov for the MTA's datasets) and
written to the shape's folder under its configured base name, with a UTF-8 .cpg. Some
exports are in NY State Plane feet (EPSG:2263) although their .prj says WGS 84; a shape
that names its source projection is reprojected to WGS 84 (lon/lat). A shape
can rename and convert the export's fields to the ones its mapping profile reads, and can
keep the features the city's file no longer has (matched by a key field, marked kept=Yes),
so lookups by that key still find them (owner decision, docs/map-layers-plan.md). A shape
can sort its rows, for an export that comes in no fixed order.

    pip install pyshp==3.1.14 pyproj==3.8.0
    python3 scripts/refresh-shapes.py --check                    # compare every shape, write nothing
    python3 scripts/refresh-shapes.py HistoricDistricts Libraries
    python3 scripts/refresh-shapes.py IndividualLandmarkSite     # LPC's individual landmark sites
    python3 scripts/refresh-shapes.py Subway                     # MTA subway entrances and exits
    python3 scripts/refresh-shapes.py NeighborhoodTabulationAreas  # 2020 NTAs in WGS 84

For each shape it prints the rows before and after and the keys added, dropped and kept.
"""

from __future__ import annotations

import argparse
import csv
import http.client
import io
import sys
import tempfile
import zipfile
from dataclasses import dataclass, field
from datetime import date
from pathlib import Path
from typing import Callable

import shapefile
from pyproj import Transformer

# Fetched over HTTPS from these hosts only: NYC Open Data, and New York State's for the MTA
DATASET_HOST = "data.cityofnewyork.us"
STATE_DATASET_HOST = "data.ny.gov"
DATASET_HOSTS = (DATASET_HOST, STATE_DATASET_HOST)
EXPORT_PATH = "/api/geospatial/{id}?method=export&format=Shapefile"
USER_AGENT = "MicroService-refresh-shapes (+https://github.com/stuartshay/MicroService)"
FILES = Path(__file__).resolve().parent.parent / "files"
# The MTA station list the entrances' station and complex ids are checked against
STATIONS_CSV = FILES / "Subway_Station_Locations" / "Stations.csv"
KEPT_FIELD = ["kept", "C", 3, 0]


def us_date(value) -> str:
    """A dbf date as the M/D/YYYY text the landmark shapes have always stored."""
    if isinstance(value, date):
        return f"{value.month}/{value.day}/{value.year}"
    return ""


def yes_no(value) -> str:
    """The export's true/false as the Yes/No the landmark shapes store; other text as it is."""
    text = str(value or "").strip()
    return {"true": "Yes", "false": "No"}.get(text.lower(), text)


def number(value) -> float | None:
    """The export writes some numbers as text."""
    try:
        return float(value)
    except (TypeError, ValueError):
        return None


def whole(value) -> int | None:
    result = number(value)
    return None if result is None else int(round(result))


def text(value) -> str:
    """Text with the export's padding trimmed."""
    return str(value if value is not None else "").strip()


@dataclass(frozen=True)
class Field:
    """A field written to the target file, read from an export field and converted."""

    name: str
    kind: str
    size: int
    decimals: int
    source: str
    convert: Callable | None = None

    @property
    def spec(self) -> list:
        return [self.name, self.kind, self.size, self.decimals]


@dataclass(frozen=True)
class Shape:
    """Where a shape comes from and how it is written."""

    dataset: str
    target: str
    # None: the export's own fields, as they are
    fields: tuple[Field, ...] | None = None
    # The field that identifies a feature, for the summary and for keeping dropped features
    key: str | None = None
    keep_dropped: bool = False
    # The export's real projection when it isn't WGS 84 (its .prj can't be trusted)
    source_crs: str | None = None
    # The open data portal the dataset is on
    host: str = DATASET_HOST
    # Fields (written names) to sort the rows by, for an export in no fixed order
    order: tuple[str, ...] = ()
    # Corrects the converted rows; returns the layer and a line per correction
    reconcile: Callable[[Layer], tuple[Layer, list[str]]] | None = None

    @property
    def path(self) -> Path:
        return FILES / self.target


def _text(name: str, source: str | None = None) -> Field:
    return Field(name, "C", 254, 0, source or name)


def read_stations(path: Path = STATIONS_CSV) -> list[tuple[int, int, str, str]]:
    """The MTA station list: (station id, complex id, GTFS stop id, stop name) per station."""
    with path.open(encoding="utf-8", newline="") as file:
        return [
            (int(row["Station ID"]), int(row["Complex ID"]), row["GTFS Stop ID"].strip(), row["Stop Name"].strip())
            for row in csv.DictReader(file)
        ]


def subway_station_ids(layer: Layer, stations: list[tuple[int, int, str, str]] | None = None) -> tuple[Layer, list[str]]:
    """Each entrance's station and complex id checked against the MTA station list.

    The entrances export has some ids that disagree with its own stop name and GTFS stop id and
    with the station list (2024 export: five 61 St-Woodside entrances in complexes 457-461, a
    Greenpoint Av entrance with Union St's station id), so a complexes= lookup would miss them or
    find them under another station. An entrance keeps its station id when the station list gives
    that station its stop name; otherwise the first of its GTFS stop ids ("A12; D13") the list has
    decides. The complex id is then the station's. An entrance neither finds keeps its own ids.
    """
    stations = read_stations() if stations is None else stations
    by_id = {s[0]: s for s in stations}
    by_stop = {s[2]: s for s in stations}
    station_index = layer.names.index("station_id")
    complex_index = layer.names.index("complex_id")
    stop_index = layer.names.index("gtfs_stop")
    name_index = layer.names.index("stop_name")
    def station_for(record: list) -> tuple[int, int, str, str] | None:
        own = by_id.get(record[station_index])
        if own and own[3] == str(record[name_index]).strip():
            return own
        stops = [stop.strip() for stop in str(record[stop_index]).split(";")]
        return next((by_stop[stop] for stop in stops if stop in by_stop), own)

    records, fixes = [], []
    for record in layer.records:
        record = list(record)
        match = station_for(record)
        if match and (record[station_index], record[complex_index]) != match[:2]:
            fixes.append(f"{record[name_index]} ({record[stop_index]}): station {record[station_index]} "
                         f"complex {record[complex_index]} -> station {match[0]} complex {match[1]}")
            record[station_index], record[complex_index] = match[0], match[1]
        records.append(record)
    return Layer(layer.fields, layer.shapes, records, layer.shape_type, layer.prj), fixes


def year(value) -> int | None:
    """The year of a date field, or None when it is empty."""
    return value.year if value else None


# A bike route's DOT facility class, as the map's details write it (NYC DOT bike map legend)
BIKE_CLASSES = {"I": "Path or protected lane", "II": "Bike lane", "III": "Shared route", "L": "Link"}
# bikedir: 2 is both ways, L and R one way (against or with the segment); anything else is blank
BIKE_DIRECTIONS = {"2": "Two-way", "L": "One-way", "R": "One-way"}
# The facility on each side of a segment, and the second facility where a side has two
BIKE_LANE_FIELDS = ("ft_facilit", "tf_facilit", "ft2facilit", "tf2facilit")
BIKE_ROUTE_FIELDS = (
    Field("street", "C", 254, 0, "street", text),
    Field("fromstreet", "C", 254, 0, "fromstreet", text),
    Field("tostreet", "C", 254, 0, "tostreet", text),
    Field("class", "C", 254, 0, "facilitycl", text),
    Field("kind", "C", 254, 0, "facilitycl", text),
    Field("lanes", "C", 254, 0, "ft_facilit", text),
    Field("direction", "C", 254, 0, "bikedir", text),
    Field("installed", "N", 4, 0, "date_instd", year),
    Field("greenway", "C", 254, 0, "gwsystem", text),
    Field("boro", "N", 1, 0, "boro", whole),
    Field("segments", "N", 5, 0, "segmentid", None),
)


def bike_route_details(record: list, sources: list[int], sides: list[int]) -> tuple:
    """A segment's route details, the BIKE_ROUTE_FIELDS but segments, in their order."""
    row = {f.name: (f.convert(record[i]) if f.convert else record[i]) for f, i in zip(BIKE_ROUTE_FIELDS, sources)}
    lanes = []
    for i in sides:
        lane = text(record[i])
        if lane and lane not in lanes:
            lanes.append(lane)
    row["kind"] = BIKE_CLASSES.get(row["class"], row["class"])
    row["lanes"] = " / ".join(lanes)
    row["direction"] = BIKE_DIRECTIONS.get(row["direction"], "")
    return tuple(row[f.name] for f in BIKE_ROUTE_FIELDS if f.name != "segments")


def joined_line(segments: list, shape_type: int):
    """The segments as one line of several parts."""
    points, parts = [], []
    for segment in segments:
        starts = list(segment.parts) + [len(segment.points)]
        for begin, end in zip(starts, starts[1:]):
            parts.append(len(points))
            points.extend(segment.points[begin:end])
    # pyshp 3 takes the points when the shape is made (it refuses an empty line)
    return shapefile.Shape(shapeType=shape_type, points=points, parts=parts)


def bike_routes(export: Layer) -> tuple[Layer, list[str]]:
    """NYC DOT bike routes (mzxg-pwib) as a map layer: the current routes, with readable fields.

    The export also has the routes DOT has retired (status Retired), which a map of today's
    routes leaves out, and a few segments without a line, which can't be drawn. A segment's
    lane types are the facilities on its two sides (and a second one on a side that has two),
    each named once ("Protected", "Conventional / Shared"); its class is also written out
    (kind: "Bike lane" for class II), and its direction is One-way or Two-way.

    The export has a row per block-long street segment, and a route's segments repeat the same
    details (Amsterdam Avenue's bike lane from W 111th to W 155th Street is 40 rows), so the
    segments with the same details become one feature, a line of several parts, with the number
    of segments: about 4,500 features instead of 24,000, which keeps a map's layer small.
    """
    missing = [name for name in ("status", "bikedir", *BIKE_LANE_FIELDS) if name not in export.names]
    if missing:
        raise RuntimeError(f"mzxg-pwib: the export has no field {', '.join(missing)}")
    status = export.names.index("status")
    sides = [export.names.index(name) for name in BIKE_LANE_FIELDS]
    sources = [export.names.index(f.source) for f in BIKE_ROUTE_FIELDS]
    routes: dict[tuple, list] = {}
    retired = no_line = 0
    for shp, record in zip(export.shapes, export.records):
        if text(record[status]) != "Current":
            retired += 1
            continue
        if not shp.points:
            no_line += 1
            continue
        details = bike_route_details(record, sources, sides)
        routes.setdefault(details, []).append(shp)
    shapes, records = [], []
    for details, segments in routes.items():
        shapes.append(joined_line(segments, export.shape_type))
        records.append([*details, len(segments)])
    fields = [f.spec for f in BIKE_ROUTE_FIELDS]
    notes = [f"left out {retired} retired routes and {no_line} segments without a line",
             f"{sum(r[-1] for r in records)} segments in {len(records)} routes"]
    return Layer(fields, shapes, records, export.shape_type, export.prj), notes


LANDMARK_DATES = (
    Field("caldate", "C", 254, 0, "date_calda", us_date),
    Field("desdate", "C", 254, 0, "date_desda", us_date),
    Field("current_", "C", 254, 0, "current_", yes_no),
    Field("shape_area", "N", 33, 31, "shape_area", number),
    Field("shape_leng", "N", 33, 31, "shape_leng", number),
)

def park_zones(layer: Layer) -> tuple[Layer, list[str]]:
    """NYC Parks' zones (4j29-i5ry) that are in use: the retired ones are left out (the export
    has none today, and a map of the park shows today's zones), and the retired flag with them.
    """
    retired = layer.names.index("retired")
    kept = [(shp, r[:retired] + r[retired + 1:]) for shp, r in zip(layer.shapes, layer.records) if not r[retired]]
    left_out = len(layer.records) - len(kept)
    fields = [f for i, f in enumerate(layer.fields) if i != retired]
    notes = [f"left out {left_out} retired zones"] if left_out else []
    return Layer(fields, [s for s, _ in kept], [r for _, r in kept], layer.shape_type, layer.prj), notes


def landmark_sites(layer: Layer) -> tuple[Layer, list[str]]:
    """LPC's individual landmark sites (buis-pvji) as the file has always had them.

    The export has no objectid, so the rows are numbered in the export's order, as the old file's
    were. Its newest sites (2026) say landmark type "Individual" where every other site says
    "Individual Landmark"; they are written the same way as the rest.
    """
    names = [f[0] for f in layer.fields]
    objectid, kind, lp_number = names.index("objectid"), names.index("landmark_t"), names.index("lpc_lpnumb")
    fixes = []
    records = []
    for row, record in enumerate(layer.records, start=1):
        record = list(record)
        record[objectid] = float(row)
        if record[kind] == "Individual":
            record[kind] = "Individual Landmark"
            fixes.append(f"{record[lp_number]}: landmark type Individual -> Individual Landmark")
        records.append(record)
    return Layer(layer.fields, layer.shapes, records, layer.shape_type, layer.prj), fixes


SHAPES: dict[str, Shape] = {
    # The borough shape moves from the NAD83 release to the WGS 84 export, with the field
    # names (and types) of the NAD83 file the mapping profile reads
    "BoroughBoundaries": Shape(
        dataset="gthc-hcne",
        target="Borough_Boundaries/WGS84/nybb",
        fields=(
            Field("BoroCode", "N", 10, 0, "borocode", whole),
            Field("BoroName", "C", 32, 0, "boroname"),
            Field("Shape_Leng", "F", 19, 11, "shape_leng", number),
            Field("Shape_Area", "F", 19, 11, "shape_area", number),
        ),
        key="BoroCode",
    ),
    "HistoricDistricts": Shape(
        dataset="skyk-mpzq",
        target="Historic_Districts/WGS84/Historic_Districts",
        fields=(
            _text("area_name"), _text("borough"), _text("boundary_n"), _text("extension"),
            _text("last_actio"), _text("lp_number"), _text("other_hear"), _text("public_hea"),
            _text("status_of_"),
            *LANDMARK_DATES,
        ),
        key="lp_number",
        keep_dropped=True,
        source_crs="EPSG:2263",
    ),
    # Individual landmark sites, with the field names (and types) of the 2023 file the mapping
    # profile reads; the export renamed four of them and dropped objectid (numbered by
    # landmark_sites). Its geometry is lon/lat, as its .prj says.
    "IndividualLandmarkSite": Shape(
        dataset="buis-pvji",
        target="Individual_Landmark_Sites/Individual_Landmark_Sites",
        fields=(
            Field("address", "C", 254, 0, "address", text),
            Field("bbl", "N", 33, 31, "bbl", number),
            Field("block", "N", 33, 31, "block", number),
            Field("borough", "C", 254, 0, "borough", text),
            Field("date_des_d", "D", 8, 0, "date_desda"),
            Field("time_des_d", "C", 254, 0, "time_desda", text),
            Field("landmark_t", "C", 254, 0, "landmarkty", text),
            Field("lot", "N", 33, 31, "lot", number),
            Field("lpc_altern", "C", 254, 0, "lpc_altern", text),
            Field("lpc_lpnumb", "C", 254, 0, "lpc_lpnumb", text),
            Field("lpc_name", "C", 254, 0, "lpc_name", text),
            Field("lpc_site_d", "C", 254, 0, "lpc_sitede", text),
            Field("lpc_site_s", "C", 254, 0, "lpc_sitest", text),
            Field("objectid", "N", 33, 31, "bbl", lambda _: None),
            Field("shape_area", "N", 33, 31, "shape_area", number),
            Field("shape_leng", "N", 33, 31, "shape_leng", number),
            Field("url_report", "C", 254, 0, "url_report", text),
        ),
        key="lpc_lpnumb",
        keep_dropped=True,
        reconcile=landmark_sites,
    ),
    "ScenicLandmarks": Shape(
        dataset="qexa-qpj6",
        target="Scenic_Landmarks/WGS84/Scenic_Landmarks",
        fields=(
            _text("borough"), _text("last_actio"), _text("lp_number"), _text("public_hea"),
            _text("scen_lm_na"), _text("status"),
            *LANDMARK_DATES,
        ),
        key="lp_number",
        keep_dropped=True,
        source_crs="EPSG:2263",
    ),
    # The 2020 NTAs move from DCP's 2021 State Plane release (nynta2020) to the WGS 84 export,
    # for neighborhood map outlines (NavigatorMapsAPI docs/map-outlines-plan.md), with the field
    # names (and types) of the release the mapping profile reads. The export is lon/lat.
    "NeighborhoodTabulationAreas": Shape(
        dataset="9nt8-h7nd",
        target="Neighborhood_Tabulation_Areas/WGS84/nynta2020",
        fields=(
            Field("BoroCode", "N", 5, 0, "borocode", whole),
            Field("BoroName", "C", 13, 0, "boroname", text),
            Field("CountyFIPS", "C", 3, 0, "countyfips", text),
            Field("NTA2020", "C", 6, 0, "nta2020", text),
            Field("NTAName", "C", 75, 0, "ntaname", text),
            Field("NTAAbbrev", "C", 10, 0, "ntaabbrev", text),
            Field("NTAType", "C", 1, 0, "ntatype", text),
            Field("CDTA2020", "C", 4, 0, "cdta2020", text),
            Field("CDTAName", "C", 75, 0, "cdtaname", text),
            Field("Shape_Leng", "F", 19, 11, "shape_leng", number),
            Field("Shape_Area", "F", 19, 11, "shape_area", number),
        ),
        key="NTA2020",
    ),
    "PrivatelyOwnedPublicSpaces": Shape(
        dataset="rvih-nhyn", target="Privately_Owned_Public_Spaces/WGS84/POPS", key="pops_numbe"),
    "Greenstreets": Shape(dataset="mk9u-qu7i", target="Greenstreets/WGS84/Greenstreets", key="gispropnum"),
    "Libraries": Shape(dataset="feuq-due4", target="Libraries/WGS84/Libraries", key="name"),
    "PostOffices": Shape(dataset="bdha-6eqy", target="Post_Offices/WGS84/Post_Offices", key="name"),
    # NYC DOT bike routes, current only (bike_routes): a line per route, its segments with the
    # same lane types, class, direction and installation year. The export is lon/lat. The rows
    # are sorted, as the export's order changes from one download to the next.
    "BikeRoutes": Shape(
        dataset="mzxg-pwib",
        target="Bike_Routes/WGS84/Bike_Routes",
        key="street",
        order=("boro", "street", "fromstreet", "tostreet", "lanes", "direction", "installed", "class", "greenway"),
        reconcile=bike_routes,
    ),
    # NYC Parks' zones (4j29-i5ry): the sections each larger park (generally over 20 acres) is
    # inspected in, and a few sitting areas; the retired ones are left out (park_zones). A
    # zone's name is its description, the park first ("Central Park-Reservoir (Northwest)").
    # The export is lon/lat; the rows are sorted by park and zone.
    "ParkZones": Shape(
        dataset="4j29-i5ry",
        target="Park_Zones/WGS84/Park_Zones",
        fields=(
            Field("zone", "C", 254, 0, "omppropid", text),
            Field("name", "C", 254, 0, "descriptio", text),
            Field("park", "C", 254, 0, "propname", text),
            Field("gispropnum", "C", 254, 0, "gispropnum", text),
            Field("location", "C", 254, 0, "location", text),
            Field("acres", "N", 10, 2, "acres", lambda v: round(v, 2) if v is not None else None),
            Field("borough", "C", 254, 0, "borough", text),
            Field("district", "C", 254, 0, "department", text),
            Field("retired", "L", 1, 0, "retired"),
        ),
        key="zone",
        order=("gispropnum", "zone"),
        reconcile=park_zones,
    ),
    # MTA Subway Entrances and Exits: 2024 (data.ny.gov i9wp-a4ja), one point per entrance or
    # exit, served by FeatureService (Subway) and /api/v1/Subway/entrances. The export's field
    # names are cut to 10 characters, so they are renamed; the rows are sorted by station and
    # position, as the export's order changes from one download to the next.
    "Subway": Shape(
        dataset="i9wp-a4ja",
        target="Subway_Entrances/Subway_Entrances",
        host=STATE_DATASET_HOST,
        fields=(
            Field("station_id", "N", 9, 0, "station_id", whole),
            Field("complex_id", "N", 9, 0, "complex_id", whole),
            Field("gtfs_stop", "C", 254, 0, "gtfs_stop_", text),
            Field("stop_name", "C", 254, 0, "stop_name", text),
            Field("line", "C", 254, 0, "line", text),
            Field("division", "C", 254, 0, "division", text),
            Field("borough", "C", 254, 0, "borough", text),
            Field("routes", "C", 254, 0, "daytime_ro", text),
            Field("type", "C", 254, 0, "entrance_t", text),
            Field("entry", "C", 254, 0, "entry_allo", text),
            Field("exit", "C", 254, 0, "exit_allow", text),
            Field("latitude", "N", 12, 7, "entrance_l", number),
            Field("longitude", "N", 12, 7, "entrance_2", number),
        ),
        key="station_id",
        order=("station_id", "latitude", "longitude", "type"),
        reconcile=subway_station_ids,
    ),
}


@dataclass
class Layer:
    """A shapefile's fields, shapes and records, in file order."""

    fields: list
    shapes: list
    records: list
    shape_type: int
    prj: str = ""
    names: list[str] = field(init=False)

    def __post_init__(self) -> None:
        self.names = [f[0] for f in self.fields]

    def keys(self, key: str | None) -> list[str]:
        if not key or key not in self.names:
            return []
        index = self.names.index(key)
        return [str(r[index]).strip() for r in self.records]


def read_layer(path: Path) -> Layer:
    reader = shapefile.Reader(str(path), encoding="utf-8", encodingErrors="replace")
    prj = path.with_suffix(".prj")
    layer = Layer(
        fields=[list(f) for f in reader.fields[1:]],
        shapes=reader.shapes(),
        records=[list(r) for r in reader.records()],
        shape_type=reader.shapeType,
        prj=prj.read_text(encoding="utf-8") if prj.exists() else "",
    )
    reader.close()
    return layer


def download(dataset: str, host: str = DATASET_HOST) -> bytes:
    if host not in DATASET_HOSTS:
        raise ValueError(f"{dataset}: {host} is not an open data host this script uses")
    connection = http.client.HTTPSConnection(host, timeout=120)
    try:
        connection.request("GET", EXPORT_PATH.format(id=dataset), headers={"User-Agent": USER_AGENT})
        response = connection.getresponse()
        body = response.read()
        if response.status != 200:
            raise RuntimeError(f"{dataset}: export returned {response.status}")
        return body
    finally:
        connection.close()


def read_export(archive: bytes) -> Layer:
    """The one shapefile in an export zip."""
    with tempfile.TemporaryDirectory() as folder, zipfile.ZipFile(io.BytesIO(archive)) as zipped:
        zipped.extractall(folder)
        shp = next(Path(folder).glob("*.shp"))
        return read_layer(shp.with_suffix(""))


def reproject(layer: Layer, source_crs: str | None) -> Layer:
    """The layer's shapes in WGS 84 lon/lat, from `source_crs` when it is given."""
    if not source_crs:
        return layer
    transform = Transformer.from_crs(source_crs, "EPSG:4326", always_xy=True).transform
    shapes = []
    for shp in layer.shapes:
        moved = [transform(x, y) for x, y in shp.points]
        shapes.append(shapefile.Shape(shapeType=shp.shapeType, points=moved, parts=list(shp.parts)))
    return Layer(layer.fields, shapes, layer.records, layer.shape_type, layer.prj)


def convert(shape: Shape, export: Layer) -> Layer:
    """The export with the shape's fields, or as it is when the shape takes the export's own."""
    export = reproject(export, shape.source_crs)
    if shape.fields is None:
        return export
    missing = [f.source for f in shape.fields if f.source not in export.names]
    if missing:
        raise RuntimeError(f"{shape.dataset}: the export has no field {', '.join(missing)}")
    indexes = [export.names.index(f.source) for f in shape.fields]
    records = [
        [(f.convert(r[i]) if f.convert else r[i]) for f, i in zip(shape.fields, indexes)]
        for r in export.records
    ]
    return Layer([f.spec for f in shape.fields], export.shapes, records, export.shape_type, export.prj)


def sort_rows(shape: Shape, layer: Layer) -> Layer:
    """The layer's rows (shapes with their records) sorted by the shape's order fields."""
    if not shape.order:
        return layer
    indexes = [layer.names.index(name) for name in shape.order]

    def sort_key(row):
        # None sorts first, then by value: a field holds one type (number or text)
        return [(row[1][i] is not None, row[1][i] if row[1][i] is not None else 0) for i in indexes]

    rows = sorted(zip(layer.shapes, layer.records), key=sort_key)
    return Layer(layer.fields, [s for s, _ in rows], [r for _, r in rows], layer.shape_type, layer.prj)


def merge_kept(shape: Shape, fresh: Layer, current: Layer | None) -> tuple[Layer, list[str]]:
    """The fresh file plus the current file's features whose key it no longer has, marked kept."""
    if not shape.keep_dropped or current is None or not shape.key:
        return fresh, []
    fresh_keys = set(fresh.keys(shape.key))
    current_index = {name: i for i, name in enumerate(current.names)}
    kept_rows = [
        (s, r) for s, r, k in zip(current.shapes, current.records, current.keys(shape.key))
        if k not in fresh_keys
    ]
    fields = fresh.fields + [KEPT_FIELD]
    records = [r + [""] for r in fresh.records]
    for _, record in kept_rows:
        records.append([record[current_index[f[0]]] if f[0] in current_index else "" for f in fresh.fields] + ["Yes"])
    shapes = list(fresh.shapes) + [s for s, _ in kept_rows]
    kept = [str(r[current_index[shape.key]]).strip() for _, r in kept_rows]
    return Layer(fields, shapes, records, fresh.shape_type, fresh.prj), kept


def compact(fields: list, records: list) -> list:
    """Text fields as wide as their longest value (UTF-8 bytes), not the export's 254 each."""
    specs = []
    for i, (name, kind, size, decimals) in enumerate(fields):
        if kind == "C":
            size = max([1, *(len(str(r[i] if r[i] is not None else "").encode("utf-8")) for r in records)])
        specs.append([name, kind, min(size, 254), decimals])
    return specs


def write_layer(path: Path, layer: Layer, prj: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with shapefile.Writer(str(path), shapeType=layer.shape_type, encoding="utf-8") as writer:
        for spec in compact(layer.fields, layer.records):
            writer.field(*spec)
        for shp, record in zip(layer.shapes, layer.records):
            writer.shape(shp)
            writer.record(*record)
    path.with_suffix(".cpg").write_text("UTF-8", encoding="ascii")
    if prj:
        path.with_suffix(".prj").write_text(prj, encoding="utf-8")


def summary(name: str, shape: Shape, current: Layer | None, result: Layer, kept: list[str],
            fixes: list[str] | None = None) -> str:
    before = set(current.keys(shape.key)) if current and shape.key in current.names else set()
    after = set(result.keys(shape.key))
    lines = [f"{name}: {len(current.records) if current else 0} -> {len(result.records)} rows ({shape.dataset})"]
    if current and shape.key and shape.key in current.names:
        added = sorted(after - before)
        dropped = sorted(before - after)
        lines.append(f"  added {len(added)}: {', '.join(added[:20])}{' ...' if len(added) > 20 else ''}")
        lines.append(f"  dropped {len(dropped)}: {', '.join(dropped[:20])}")
    if kept:
        lines.append(f"  kept {len(kept)}: {', '.join(kept)}")
    if fixes:
        lines.append(f"  corrected {len(fixes)}:")
        lines.extend(f"    {fix}" for fix in fixes)
    return "\n".join(lines)


def refresh(name: str, check: bool, fetch: Callable[[str, str], bytes] = download) -> str:
    shape = SHAPES[name]
    export = read_export(fetch(shape.dataset, shape.host))
    current = read_layer(shape.path) if shape.path.with_suffix(".shp").exists() else None
    converted = convert(shape, export)
    fixes: list[str] = []
    if shape.reconcile:
        converted, fixes = shape.reconcile(converted)
    result, kept = merge_kept(shape, sort_rows(shape, converted), current)
    if not check:
        # A refreshed file keeps its own .prj; a new one takes the export's
        write_layer(shape.path, result, "" if current and current.prj else export.prj)
    return summary(name, shape, current, result, kept, fixes)


def parse_args(argv: list[str] | None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Refresh shapes in files/ from NYC Open Data and data.ny.gov.")
    parser.add_argument("shapes", nargs="*", metavar="SHAPE",
                        help=f"shapes to refresh (default: all): {', '.join(SHAPES)}")
    parser.add_argument("--check", action="store_true", help="compare only; write nothing")
    args = parser.parse_args(argv)
    unknown = [name for name in args.shapes if name not in SHAPES]
    if unknown:
        parser.error(f"unknown shape {', '.join(unknown)}; choose from {', '.join(SHAPES)}")
    return args


def main(argv: list[str] | None = None) -> int:
    args = parse_args(argv)
    for name in args.shapes or list(SHAPES):
        print(refresh(name, args.check))
    return 0


if __name__ == "__main__":
    sys.exit(main())
