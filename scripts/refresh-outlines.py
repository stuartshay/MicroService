#!/usr/bin/env python3
"""Refresh the subway station outlines (files/Subway_Station_Outlines) from OpenStreetMap.

Runs the one Overpass query in outlines.overpassql for the five boroughs and writes
outlines.geojson, served by /api/v1/Subway/outlines. The data is OpenStreetMap's, under the
ODbL (LICENSE-ODbL next to it), and is kept apart from the MTA's files.

What it keeps (docs: NavigatorMaps.UI subway entrances plan, phase 2 and D7):

- platform: railway=platform or public_transport=platform areas that are underground (a
  negative level or layer, location=underground) or tagged subway=yes;
- building: building=train_station areas;
- closedStation: a node with abandoned:railway=station, or historic=railway_station that is
  disused or abandoned, and track: the railway=subway (or disused: or abandoned:) ways within
  30 m of it. Both carry the station's name and wikidata and no complex.

All of them NYC Subway only: an area or station of PATH, the LIRR, Metro-North, Amtrak, NJ
Transit, AirTrain or a bus (by its tags, its routes or its stop area's stations) is skipped.
A platform or building is tied to an MTA complex (Stations.csv) by its stop area's station
GTFS stop id, else by the nearest MTA station within 150 m, else dropped.

    python3 scripts/refresh-outlines.py --check          # fetch and compare, write nothing
    python3 scripts/refresh-outlines.py                  # fetch and write outlines.geojson
    python3 scripts/refresh-outlines.py --input osm.json # from a saved Overpass response

Public Overpass servers are often at capacity, so the query is retried with exponential
backoff across the servers in OVERPASS_SERVERS. Standard library only.
"""

from __future__ import annotations

import argparse
import csv
import json
import math
import re
import sys
import http.client
import time
import urllib.parse
from dataclasses import dataclass, field
from pathlib import Path
from typing import Callable

FILES = Path(__file__).resolve().parent.parent / "files"
FOLDER = FILES / "Subway_Station_Outlines"
QUERY = FOLDER / "outlines.overpassql"
OUTPUT = FOLDER / "outlines.geojson"
STATIONS_CSV = FILES / "Subway_Station_Locations" / "Stations.csv"

# Fetched over HTTPS from these Overpass hosts only, at this path
OVERPASS_SERVERS = ("overpass-api.de", "overpass.kumi.systems", "overpass.private.coffee")
OVERPASS_PATH = "/api/interpreter"
USER_AGENT = "MicroService-refresh-outlines (+https://github.com/stuartshay/MicroService)"
ATTEMPTS = 6
FIRST_WAIT_SECONDS = 15
HTTP_TIMEOUT_SECONDS = 960

SOURCE = "OpenStreetMap"
ATTRIBUTION = "© OpenStreetMap contributors"
LICENSE = "ODbL-1.0"

TIE_METRES = 150
# How far an OSM station id's MTA station may be from the area it is tied to
MATCH_METRES = 400
TRACK_METRES = 30
DECIMALS = 7
EARTH_RADIUS_METRES = 6_371_008.8

KINDS = ("platform", "building", "track", "closedStation")
TRACK_KEYS = ("railway", "disused:railway", "abandoned:railway")
# Tags that name a system other than the NYC Subway (or the MTA's Staten Island Railway)
OTHER_SYSTEM = re.compile(
    r"\bPATH\b|Port Authority Trans|Long Island Rail|\bLIRR\b|Metro-?North|Amtrak|NJ ?Transit|"
    r"New Jersey Transit|AirTrain|\bbus\b|Roosevelt Island Tram",
    re.IGNORECASE,
)
SYSTEM_KEYS = ("network", "operator", "network:short", "operator:short", "brand")
# Names of other systems, and the railroad terminals that are station buildings over subway stations
OTHER_NAME = re.compile(
    r"\bPATH\b|Long Island Rail|\bLIRR\b|Metro-?North|Amtrak|NJ ?Transit|"
    r"^(Pennsylvania Station|Grand Central Terminal|Atlantic Terminal)$",
)
NAME_KEYS = ("name", "alt_name", "official_name", "wikipedia", "description")
# Route relations that are subway service
SUBWAY_NETWORK = re.compile(r"NYC Subway|New York City Subway|Staten Island Railway|\bSIR\b", re.IGNORECASE)

Coordinate = tuple[float, float]  # lon, lat
Ring = list[Coordinate]


@dataclass(frozen=True)
class Station:
    """An MTA station from Stations.csv."""

    station_id: int
    complex_id: int
    gtfs_stop: str
    name: str
    lat: float
    lon: float


def read_stations(path: Path = STATIONS_CSV) -> list[Station]:
    with path.open(encoding="utf-8", newline="") as file:
        return [
            Station(int(row["Station ID"]), int(row["Complex ID"]), row["GTFS Stop ID"].strip(),
                    row["Stop Name"].strip(), float(row["GTFS Latitude"]), float(row["GTFS Longitude"]))
            for row in csv.DictReader(file)
        ]


# --- Overpass -------------------------------------------------------------------------------


def post_query(server: str, query: str) -> dict:
    """POST the query to an Overpass host (one of OVERPASS_SERVERS) over HTTPS."""
    if server not in OVERPASS_SERVERS:
        raise ValueError(f"{server} is not an Overpass server this script uses")
    connection = http.client.HTTPSConnection(server, timeout=HTTP_TIMEOUT_SECONDS)
    try:
        body = urllib.parse.urlencode({"data": query})
        connection.request("POST", OVERPASS_PATH, body=body, headers={
            "User-Agent": USER_AGENT, "Content-Type": "application/x-www-form-urlencoded"})
        response = connection.getresponse()
        payload = response.read()
        if response.status != 200:
            raise RuntimeError(f"HTTP {response.status}")
        return json.loads(payload.decode("utf-8"))
    finally:
        connection.close()


def check_response(data: dict) -> dict:
    """The response, or an error when Overpass ran out of time or memory (it says so in remark)."""
    remark = str(data.get("remark") or "")
    if "error" in remark.lower():
        raise RuntimeError(f"Overpass: {remark.strip()}")
    if not data.get("elements"):
        raise RuntimeError("Overpass returned no elements")
    return data


@dataclass(frozen=True)
class Retry:
    """Which servers to try, how many rounds, and the first wait between rounds (it doubles)."""

    servers: tuple[str, ...] = OVERPASS_SERVERS
    attempts: int = ATTEMPTS
    first_wait: float = FIRST_WAIT_SECONDS


def fetch(query: str, post: Callable[[str, str], dict] = post_query,
          sleep: Callable[[float], None] = time.sleep, retry: Retry = Retry()) -> dict:
    """The query's response from the first server that answers, trying each server in turn and
    doubling the wait after every round."""
    wait = retry.first_wait
    for attempt in range(1, retry.attempts + 1):
        for server in retry.servers:
            try:
                return check_response(post(server, query))
            except (OSError, ValueError, RuntimeError, http.client.HTTPException) as error:
                print(f"  {server}: {error}")
        if attempt < retry.attempts:
            print(f"  round {attempt} of {retry.attempts} failed; waiting {wait:.0f} s")
            sleep(wait)
            wait *= 2
    raise RuntimeError(f"no Overpass server answered after {retry.attempts} rounds")


# --- Geometry -------------------------------------------------------------------------------


def to_metres(origin: Coordinate) -> Callable[[Coordinate], tuple[float, float]]:
    """An equirectangular projection around origin, in metres: exact enough within a few km."""
    lon0, lat0 = origin
    scale = math.cos(math.radians(lat0))

    def project(point: Coordinate) -> tuple[float, float]:
        return (math.radians(point[0] - lon0) * scale * EARTH_RADIUS_METRES,
                math.radians(point[1] - lat0) * EARTH_RADIUS_METRES)

    return project


def segment_distance(p: tuple[float, float], a: tuple[float, float], b: tuple[float, float]) -> float:
    dx, dy = b[0] - a[0], b[1] - a[1]
    length = dx * dx + dy * dy
    t = 0.0 if length == 0 else max(0.0, min(1.0, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / length))
    return math.hypot(p[0] - a[0] - t * dx, p[1] - a[1] - t * dy)


def inside(p: tuple[float, float], ring: list[tuple[float, float]]) -> bool:
    result = False
    for (x1, y1), (x2, y2) in zip(ring, ring[1:] + ring[:1]):
        if (y1 > p[1]) != (y2 > p[1]) and p[0] < x1 + (p[1] - y1) * (x2 - x1) / (y2 - y1):
            result = not result
    return result


def polygons(geometry: dict) -> list[list[Ring]]:
    if geometry["type"] == "Polygon":
        return [geometry["coordinates"]]
    if geometry["type"] == "MultiPolygon":
        return geometry["coordinates"]
    return []


def lines(geometry: dict) -> list[Ring]:
    kind = geometry["type"]
    if kind == "Point":
        return [[geometry["coordinates"]]]
    if kind == "LineString":
        return [geometry["coordinates"]]
    return [ring for polygon in polygons(geometry) for ring in polygon]


def distance(point: Coordinate, geometry: dict) -> float:
    """Metres from a lon/lat point to a geometry: 0 inside a polygon."""
    project = to_metres(point)
    origin = (0.0, 0.0)
    for polygon in polygons(geometry):
        outer, *holes = [[project(c) for c in ring] for ring in polygon]
        if inside(origin, outer) and not any(inside(origin, hole) for hole in holes):
            return 0.0
    best = math.inf
    for line in lines(geometry):
        projected = [project(c) for c in line]
        if len(projected) == 1:
            best = min(best, math.hypot(*projected[0]))
        for a, b in zip(projected, projected[1:]):
            best = min(best, segment_distance(origin, a, b))
    return best


def signed_area(ring: Ring) -> float:
    return sum(x1 * y2 - x2 * y1 for (x1, y1), (x2, y2) in zip(ring, ring[1:])) / 2


def oriented(ring: Ring, counterclockwise: bool) -> Ring:
    """RFC 7946: outer rings counterclockwise, holes clockwise."""
    return ring if (signed_area(ring) > 0) == counterclockwise else ring[::-1]


def rounded(coordinate: Coordinate) -> Coordinate:
    return (round(coordinate[0], DECIMALS), round(coordinate[1], DECIMALS))


def way_coordinates(geometry: list[dict]) -> Ring:
    return [rounded((node["lon"], node["lat"])) for node in geometry if node]


def attach(ring: Ring, segment: Ring) -> bool:
    """Adds the segment to the ring's end or start when they meet (either way round)."""
    if segment[0] == ring[-1] or segment[-1] == ring[-1]:
        ring += segment[1:] if segment[0] == ring[-1] else segment[-2::-1]
        return True
    if segment[-1] == ring[0] or segment[0] == ring[0]:
        ring[:0] = segment[:-1] if segment[-1] == ring[0] else segment[:0:-1]
        return True
    return False


def join_rings(segments: list[Ring]) -> list[Ring]:
    """Closed rings from way segments that meet end to end (a multipolygon's members); a ring
    that can't be closed is dropped."""
    rings, open_segments = [], [list(s) for s in segments if len(s) > 1]
    while open_segments:
        ring = open_segments.pop(0)
        while ring[0] != ring[-1]:
            index = next((i for i, segment in enumerate(open_segments) if attach(ring, segment)), None)
            if index is None:
                break
            open_segments.pop(index)
        if ring[0] == ring[-1] and len(ring) >= 4:
            rings.append(ring)
    return rings


def add_holes(shapes: list[list], inners: list) -> None:
    """Each inner ring becomes a hole of the first shape whose outer ring holds it."""
    for inner in inners:
        for shape in shapes:
            project = to_metres(inner[0])
            if inside((0.0, 0.0), [project(c) for c in shape[0]]):
                shape.append(oriented(inner, False))
                break


def area_geometry(element: dict) -> dict | None:
    """A closed way or a multipolygon relation as a GeoJSON Polygon or MultiPolygon."""
    if element["type"] == "way":
        ring = way_coordinates(element.get("geometry") or [])
        nodes = element.get("nodes") or []
        if len(ring) < 4 or not nodes or nodes[0] != nodes[-1]:
            return None
        return {"type": "Polygon", "coordinates": [oriented(ring, True)]}
    members = [m for m in element.get("members") or [] if m.get("type") == "way" and m.get("geometry")]
    outers = join_rings([way_coordinates(m["geometry"]) for m in members if m.get("role") != "inner"])
    inners = join_rings([way_coordinates(m["geometry"]) for m in members if m.get("role") == "inner"])
    if not outers:
        return None
    shapes = [[oriented(outer, True)] for outer in outers]
    add_holes(shapes, inners)
    if len(shapes) == 1:
        return {"type": "Polygon", "coordinates": shapes[0]}
    return {"type": "MultiPolygon", "coordinates": sorted(shapes)}


def line_geometry(element: dict) -> dict | None:
    line = way_coordinates(element.get("geometry") or [])
    return {"type": "LineString", "coordinates": line} if len(line) >= 2 else None


# --- Tags -----------------------------------------------------------------------------------


def osm_id(element: dict) -> str:
    return f"{element['type']}/{element['id']}"


def level(tags: dict) -> float | int | None:
    """The first number of the level tag ("-2;-1" is -2), or None."""
    for part in re.split(r"[;,]", tags.get("level", "")):
        try:
            value = float(part.strip())
        except ValueError:
            continue
        return int(value) if value.is_integer() else value
    return None


def negative(value: str | None) -> bool:
    for part in re.split(r"[;,]", value or ""):
        try:
            if float(part.strip()) < 0:
                return True
        except ValueError:
            continue
    return False


def is_platform(tags: dict) -> bool:
    return tags.get("railway") == "platform" or tags.get("public_transport") == "platform"


def underground(tags: dict) -> bool:
    return (negative(tags.get("level")) or negative(tags.get("layer"))
            or tags.get("location") == "underground" or tags.get("subway") == "yes")


def other_system(tags: dict) -> bool:
    """Tags that belong to PATH, the LIRR, Metro-North, Amtrak, NJ Transit, AirTrain or a bus."""
    if tags.get("bus") == "yes" or tags.get("highway") == "bus_stop" or tags.get("amenity") == "bus_station":
        return True
    if tags.get("train") == "yes" and tags.get("subway") != "yes" and not SUBWAY_NETWORK.search(
            " ".join(tags.get(k, "") for k in SYSTEM_KEYS)):
        return True
    if any(OTHER_SYSTEM.search(tags.get(key, "")) for key in SYSTEM_KEYS):
        return True
    return any(OTHER_NAME.search(tags.get(key, "")) for key in NAME_KEYS)


def subway_route(tags: dict) -> bool:
    network = " ".join(tags.get(k, "") for k in SYSTEM_KEYS)
    return tags.get("route") == "subway" and not OTHER_SYSTEM.search(network) or bool(SUBWAY_NETWORK.search(network))


def split(value: str) -> list[str]:
    return [v.strip() for v in re.split(r"[;,]", value) if v.strip()]


def gtfs_stops(tags: dict) -> list[str]:
    """The GTFS stop ids the tags give: gtfs_stop_code on NYC station nodes, gtfs:stop_id on
    platforms ("R24N;R24S"), and any other gtfs key."""
    return [v for key, value in sorted(tags.items()) if key.startswith(("gtfs", "ref:gtfs")) for v in split(value)]


def station_refs(tags: dict) -> list[str]:
    """The MTA station ids the tags give: NYC station nodes' railway:ref is the MTA Station ID
    (3rd Avenue on the L has railway:ref=118 and gtfs_stop_code=L06), not a GTFS stop id."""
    return split(tags.get("railway:ref", ""))


def closed_station(tags: dict) -> bool:
    if tags.get("abandoned:railway") == "station":
        return True
    return tags.get("historic") == "railway_station" and (
        tags.get("disused") == "yes" or tags.get("abandoned") == "yes"
        or any(k.startswith(("disused:", "abandoned:")) for k in tags))


# --- Building the extract -------------------------------------------------------------------


@dataclass
class Extract:
    features: list[dict] = field(default_factory=list)
    # Areas with no MTA complex, as "kind osmId name"
    dropped: list[str] = field(default_factory=list)
    # Areas that aren't NYC Subway
    skipped: int = 0
    # Closed station nodes that aren't NYC Subway
    skipped_closed: int = 0
    # How many areas each tie found (stopArea, gtfs, nearest)
    ties: dict[str, int] = field(default_factory=dict)


class Index:
    """The Overpass response's elements by id, with each area's stop areas and routes."""

    def __init__(self, data: dict) -> None:
        self.elements: dict[str, dict] = {}
        for element in data["elements"]:
            self.elements.setdefault(osm_id(element), element)
        self.relations_of: dict[str, list[dict]] = {}
        for element in self.elements.values():
            if element["type"] != "relation":
                continue
            tags = element.get("tags", {})
            if tags.get("public_transport") == "stop_area" or tags.get("type") == "route":
                for member in element.get("members") or []:
                    self.relations_of.setdefault(f"{member['type']}/{member['ref']}", []).append(element)

    def stop_areas(self, key: str) -> list[dict]:
        return [r for r in self.relations_of.get(key, []) if r.get("tags", {}).get("public_transport") == "stop_area"]

    def routes(self, key: str) -> list[dict]:
        return [r for r in self.relations_of.get(key, []) if r.get("tags", {}).get("type") == "route"]

    def stations(self, stop_area: dict) -> list[dict]:
        result = []
        for member in stop_area.get("members") or []:
            node = self.elements.get(f"{member['type']}/{member['ref']}")
            tags = (node or {}).get("tags", {})
            if node and member["type"] == "node" and "station" in (tags.get("railway"), tags.get("public_transport")):
                result.append(node)
        return result

    def by_tags(self, test: Callable[[dict], bool], types: tuple[str, ...]) -> list[dict]:
        return [e for e in self.elements.values() if e["type"] in types and test(e.get("tags", {}))]


def not_subway(index: Index, element: dict) -> bool:
    """Tagged for another system, or only on other systems' routes or in their stop areas."""
    key = osm_id(element)
    if other_system(element.get("tags", {})):
        return True
    routes = [r.get("tags", {}) for r in index.routes(key)]
    if routes and not any(subway_route(r) for r in routes):
        return True
    stations = [s.get("tags", {}) for a in index.stop_areas(key) for s in index.stations(a)]
    return bool(stations) and all(other_system(s) for s in stations)


def matching_stations(tags_list: list[dict], stations: list[Station], geometry: dict) -> list[Station]:
    """The MTA stations the tags name, by GTFS stop id (a directional R24N counts as R24) or
    MTA station id, that are within MATCH_METRES of the geometry (an OSM id can be wrong)."""
    by_stop = {s.gtfs_stop: s for s in stations}
    by_id = {str(s.station_id): s for s in stations}
    matched = []
    for tags in tags_list:
        found = [by_stop.get(stop) or (by_stop.get(stop[:-1]) if stop[-1:] in ("N", "S") else None)
                 for stop in gtfs_stops(tags)]
        found += [by_id.get(ref) for ref in station_refs(tags)]
        for station in found:
            if station and station not in matched and distance((station.lon, station.lat), geometry) <= MATCH_METRES:
                matched.append(station)
    return matched


def tie(index: Index, element: dict, geometry: dict, stations: list[Station]) -> tuple[int, str] | None:
    """The MTA complex and how it was found: the stop area's station ids ("stopArea"), else the
    element's own GTFS stop id ("gtfs"), else the nearest station within TIE_METRES ("nearest");
    None when there is none."""
    station_tags = [n.get("tags", {}) for a in index.stop_areas(osm_id(element)) for n in index.stations(a)]
    for how, matched in (("stopArea", matching_stations(station_tags, stations, geometry)),
                         ("gtfs", matching_stations([element.get("tags", {})], stations, geometry))):
        if matched:
            return min(matched, key=lambda s: (distance((s.lon, s.lat), geometry), s.station_id)).complex_id, how
    metres, station = min(((distance((s.lon, s.lat), geometry), s) for s in stations),
                          key=lambda pair: (pair[0], pair[1].station_id), default=(math.inf, None))
    return (station.complex_id, "nearest") if station and metres <= TIE_METRES else None


def feature(kind: str, element: dict, geometry: dict, complex_id: int | None, closed: dict | None = None) -> dict:
    """The GeoJSON feature; a track or closed station takes the closed station's (tags) name
    and wikidata."""
    tags = element.get("tags", {})
    properties = {
        "kind": kind,
        "name": (closed or tags).get("name"),
        "level": level(tags),
        "complexId": complex_id,
        "osmId": osm_id(element),
    }
    if closed is not None:
        properties["wikidata"] = closed.get("wikidata")
    properties["source"] = SOURCE
    properties["attribution"] = ATTRIBUTION
    return {"type": "Feature", "geometry": geometry, "properties": properties}


def build_areas(index: Index, stations: list[Station], extract: Extract) -> None:
    taken: set[str] = set()
    for kind, test in (("platform", lambda t: is_platform(t) and underground(t)),
                       ("building", lambda t: t.get("building") == "train_station")):
        for element in index.by_tags(test, ("way", "relation")):
            key = osm_id(element)
            geometry = area_geometry(element)
            if key in taken or geometry is None:
                continue
            if not_subway(index, element):
                extract.skipped += 1
                continue
            tied = tie(index, element, geometry, stations)
            if tied is None:
                extract.dropped.append(f"{kind} {key} {element.get('tags', {}).get('name', '')}".strip())
                continue
            taken.add(key)
            extract.ties[tied[1]] = extract.ties.get(tied[1], 0) + 1
            extract.features.append(feature(kind, element, geometry, tied[0]))


def subway_station(tags: dict) -> bool:
    """A closed station node that says it is the NYC Subway's (network, operator or station=subway).

    Nodes of the demolished elevated lines (old_railway_operator=BMT, no network) don't, and the
    subway track within 30 m of them is the line in the tunnel below, not theirs."""
    system = " ".join(tags.get(k, "") for k in SYSTEM_KEYS)
    return not other_system(tags) and (
        bool(SUBWAY_NETWORK.search(system)) or "New York City Transit" in system
        or "subway" in (tags.get("station"), tags.get("abandoned:station"), tags.get("disused:station"))
        or tags.get("subway") == "yes")


def build_closed(index: Index, extract: Extract) -> None:
    candidates = index.by_tags(closed_station, ("node",))
    closed = [n for n in candidates if subway_station(n.get("tags", {}))]
    extract.skipped_closed = len(candidates) - len(closed)
    tracks = []
    for way_ in index.by_tags(lambda t: any(t.get(k) == "subway" for k in TRACK_KEYS) and not other_system(t), ("way",)):
        geometry = line_geometry(way_)
        if geometry is not None:
            tracks.append((way_, geometry))
    # Each track within TRACK_METRES of a closed station, with the nearest one
    nearest: dict[str, tuple[float, dict, dict, dict]] = {}
    for node in closed:
        point = {"type": "Point", "coordinates": [round(node["lon"], DECIMALS), round(node["lat"], DECIMALS)]}
        extract.features.append(feature("closedStation", node, point, None, node.get("tags", {})))
        for track, geometry in tracks:
            metres = distance((point["coordinates"][0], point["coordinates"][1]), geometry)
            if metres <= TRACK_METRES and metres < nearest.get(osm_id(track), (math.inf,))[0]:
                nearest[osm_id(track)] = (metres, node, track, geometry)
    for _, node, track, geometry in nearest.values():
        extract.features.append(feature("track", track, geometry, None, node.get("tags", {})))


def sort_key(feature_: dict) -> tuple:
    p = feature_["properties"]
    kind, number = p["osmId"].split("/")
    return (KINDS.index(p["kind"]), p["complexId"] is None, p["complexId"] or 0, kind, int(number))


def build(data: dict, stations: list[Station]) -> Extract:
    index = Index(data)
    extract = Extract()
    build_areas(index, stations, extract)
    build_closed(index, extract)
    extract.features.sort(key=sort_key)
    return extract


def to_geojson(features: list[dict]) -> str:
    """The extract as GeoJSON, one feature per line, so a refresh diffs by feature."""
    head = json.dumps({"type": "FeatureCollection", "source": SOURCE, "attribution": ATTRIBUTION,
                       "license": LICENSE}, ensure_ascii=False)[:-1]
    body = ",\n".join(json.dumps(f, ensure_ascii=False, separators=(",", ":")) for f in features)
    return f'{head}, "features": [\n{body}\n]}}\n'


def summary(extract: Extract, current: list[dict] | None) -> str:
    counts = {kind: sum(1 for f in extract.features if f["properties"]["kind"] == kind) for kind in KINDS}
    out = [
        "outlines: " + ", ".join(f"{counts[k]} {k}" for k in KINDS)
        + f"; {len(extract.dropped)} dropped (no MTA complex)",
        f"  skipped (not NYC Subway): {extract.skipped} areas, {extract.skipped_closed} closed station nodes",
        "  tied by " + ", ".join(f"{how} {count}" for how, count in sorted(extract.ties.items())),
        f"  complexes with an outline: {len({f['properties']['complexId'] for f in extract.features} - {None})}",
    ]
    if current is not None:
        before = {f["properties"]["osmId"] for f in current}
        after = {f["properties"]["osmId"] for f in extract.features}
        out.append(f"  added {len(after - before)}: {', '.join(sorted(after - before)[:20])}")
        out.append(f"  removed {len(before - after)}: {', '.join(sorted(before - after)[:20])}")
    out += [f"  dropped {d}" for d in extract.dropped]
    return "\n".join(out)


def parse_args(argv: list[str] | None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Refresh the subway station outlines from OpenStreetMap.")
    parser.add_argument("--check", action="store_true", help="compare only; write nothing")
    parser.add_argument("--input", type=Path, help="a saved Overpass JSON response instead of fetching")
    parser.add_argument("--save", type=Path, help="also save the Overpass response here")
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    args = parse_args(argv)
    if args.input:
        data = check_response(json.loads(args.input.read_text(encoding="utf-8")))
    else:
        data = fetch(QUERY.read_text(encoding="utf-8"))
        if args.save:
            args.save.write_text(json.dumps(data), encoding="utf-8")
    print(f"OSM data as of {data.get('osm3s', {}).get('timestamp_osm_base', 'unknown')}")
    extract = build(data, read_stations())
    current = json.loads(OUTPUT.read_text(encoding="utf-8"))["features"] if OUTPUT.exists() else None
    print(summary(extract, current))
    if not args.check:
        OUTPUT.write_text(to_geojson(extract.features), encoding="utf-8")
    return 0


if __name__ == "__main__":
    sys.exit(main())
