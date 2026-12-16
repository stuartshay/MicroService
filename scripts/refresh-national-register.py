#!/usr/bin/env python3
"""Refresh the National Register of Historic Places points from the National Park Service.

The source is the NPS's National Register geospatial dataset on its IRMA DataStore
(https://irma.nps.gov/DataStore/Reference/Profile/2210280; each new edition is a new
reference, linked from the last by newVersion). Its file geodatabase,
NRIS_CR_Standards_Public.gdb.zip (about 280 MB), holds points and polygons for the listed
buildings, sites, districts, objects and structures, keyed by NR_PROPERTYID, and the NRIS
table NR_Main with each property's reference number, name, dates and address.

This writes one point per New York State property to
files/National_Register_Historic_Places/NRHP: the property's NPS point, or for a property
the NPS drew only as a polygon, a point inside that polygon. A property listed more than once
under one reference number (a boundary increase, additional documentation) is one row, with
its earliest listing date.

Some NPS positions are wrong (a church in Brooklyn at longitude -85.9, a district at latitude
13.9), so each point or polygon is checked against the county NR_Main names, from the Census
Bureau's county boundaries (cb_2024_us_county_500k, downloaded from www2.census.gov), with
5 km to spare for lighthouses and shores. The property takes the first of its points and
polygons that passes. scripts/national-register-positions.csv gives the position of a property
whose NPS positions all fail, or keeps one that is right although it fails (a vessel moved to
another county); it wins over the NPS. Properties with no NPS position, and those whose
positions all fail with no row in the CSV, are left out and listed. Its rows can also
correct NR_Main's county.

    pip install pyshp==3.1.14 pyogrio shapely
    python3 scripts/refresh-national-register.py                   # download the newest edition
    python3 scripts/refresh-national-register.py --gdb NRIS_CR_Standards_Public.gdb.zip
    python3 scripts/refresh-national-register.py --gdb ... --check # summary only, write nothing

Reading the geodatabase needs GDAL, which pyogrio's wheels include.
"""

from __future__ import annotations

import argparse
import csv
import http.client
import json
import re
import sys
import tempfile
import zipfile
from collections import Counter
from dataclasses import dataclass
from pathlib import Path

# Fetched over HTTPS from these hosts only: the DataStore's API and its file downloads
API_HOST = "irmaservices.nps.gov"
FILE_HOST = "irma.nps.gov"
PROFILE_PATH = "/datastore/v7/rest/Profile/{id}"
DOWNLOAD_PATH = "/DataStore/DownloadFile/{id}"
FIRST_REFERENCE = 2210280
COUNTY_HOST = "www2.census.gov"
COUNTY_PATH = "/geo/tiger/GENZ2024/shp/cb_2024_us_county_500k.zip"
STATE_FIPS = "36"
# Degrees a position may lie outside its county: about 5 km
COUNTY_TOLERANCE = 0.05
GDB_FILE = "NRIS_CR_Standards_Public.gdb.zip"
USER_AGENT = "MicroService-refresh-national-register (+https://github.com/stuartshay/MicroService)"

FILES = Path(__file__).resolve().parent.parent / "files"
TARGET = FILES / "National_Register_Historic_Places" / "NRHP"
POSITIONS = Path(__file__).resolve().parent / "national-register-positions.csv"
STATE = "NEW YORK"
WGS84_PRJ = ('GEOGCS["GCS_WGS_1984",DATUM["D_WGS_1984",SPHEROID["WGS_1984",6378137.0,298.257223563]],'
             'PRIMEM["Greenwich",0.0],UNIT["Degree",0.0174532925199433]]')

# The geodatabase's feature classes: cr<type>_pt are points, cr<type>_py polygons
RESOURCE_TYPES = {"bldg": "Building", "site": "Site", "dist": "District", "obj": "Object", "stru": "Structure"}
LAYERS = [f"cr{code}_{kind}" for code in RESOURCE_TYPES for kind in ("pt", "py")]
MAIN_TABLE = "NR_Main"
MAIN_FIELDS = ["Ref_", "Property_Name", "Status", "City", "County", "External_Link", "Listed_Date",
               "Name_of_Multiple_Property_Listing", "NHL_Designated_Date", "State", "Street___Number",
               "Restricted_Address"]
FEATURE_FIELDS = ["CR_ID", "CONTRIBRES", "NR_PROPERTYID"]

# The shapefile's fields: [name, type, size, decimals]
FIELDS = [
    ["nris", "C", 12, 0],
    ["name", "C", 254, 0],
    ["status", "C", 10, 0],
    ["listed", "C", 10, 0],
    ["nhl", "C", 10, 0],
    ["restype", "C", 10, 0],
    ["address", "C", 254, 0],
    ["city", "C", 60, 0],
    ["county", "C", 40, 0],
    ["mps", "C", 254, 0],
    ["link", "C", 80, 0],
    ["position", "C", 8, 0],
    ["x", "N", 18, 10],
    ["y", "N", 18, 10],
]

# A later listing under the same reference number repeats the name with one of these
LISTING_SUFFIX = re.compile(r"\s*\((?:Boundary (?:Increase|Decrease)[^)]*|Additional Documentation)\)\s*$")


def text(value) -> str:
    return str(value if value is not None else "").strip()


def iso_date(value) -> str:
    """YYYY-MM-DD from the geodatabase's date text (2002-03-12T00:00:00Z); blank when none."""
    match = re.match(r"(\d{4}-\d{2}-\d{2})", text(value))
    return match.group(1) if match else ""


@dataclass(frozen=True)
class Feature:
    """One point or polygon from the geodatabase, with a point to place it by."""

    property_id: str
    layer: str
    cr_id: str
    contributing: str
    x: float
    y: float
    # The state's counties the point or polygon is in or near; None when not checked
    counties: frozenset[str] | None = None

    @property
    def is_point(self) -> bool:
        return self.layer.endswith("_pt")

    @property
    def resource_type(self) -> str:
        return RESOURCE_TYPES[self.layer[2:].rsplit("_", 1)[0]]

    def in_county(self, county: str) -> bool:
        return self.counties is None or county in self.counties


@dataclass(frozen=True)
class Position:
    """A row of national-register-positions.csv."""

    nris: str
    x: float
    y: float
    # The county, when NR_Main's is wrong; blank keeps it
    county: str
    source: str


def read_positions(path: Path = POSITIONS) -> dict[str, Position]:
    with path.open(encoding="utf-8", newline="") as handle:
        rows = list(csv.DictReader(handle))
    positions = {}
    for row in rows:
        nris = text(row["nris"])
        if nris in positions:
            raise SystemExit(f"{path.name}: {nris} twice")
        positions[nris] = Position(nris, float(row["x"]), float(row["y"]), text(row.get("county")),
                                   text(row["source"]))
    return positions


def merge_listings(rows: list[dict], state: str = STATE) -> dict[str, dict]:
    """The state's NR_Main rows, one per reference number.

    A reference listed more than once keeps the row named without a later listing's suffix
    (else its earliest listing) and the earliest listing date.
    """
    groups: dict[str, list[dict]] = {}
    for row in rows:
        if text(row.get("State")).upper() != state.upper():
            continue
        ref = text(row.get("Ref_"))
        if ref:
            groups.setdefault(ref, []).append(row)

    merged = {}
    for ref, group in groups.items():
        by_date = sorted(group, key=lambda r: (iso_date(r.get("Listed_Date")) or "9999", text(r.get("Property_Name"))))
        original = [r for r in by_date if not LISTING_SUFFIX.search(text(r.get("Property_Name")))]
        base = original[0] if original else by_date[0]
        listed = [d for d in (iso_date(r.get("Listed_Date")) for r in group) if d]
        nhl = [d for d in (iso_date(r.get("NHL_Designated_Date")) for r in group) if d]
        merged[ref] = {
            "nris": ref,
            "name": text(base.get("Property_Name")),
            "status": text(base.get("Status")),
            "listed": min(listed) if listed else "",
            "nhl": min(nhl) if nhl else "",
            # The NPS withholds some addresses (Restricted_Address X), mostly archaeological sites
            "address": "" if text(base.get("Restricted_Address")) else text(base.get("Street___Number")),
            "city": text(base.get("City")),
            "county": text(base.get("County")),
            "mps": text(base.get("Name_of_Multiple_Property_Listing")),
            "link": text(base.get("External_Link")),
        }
    return merged


def choose_feature(features: list[Feature]) -> Feature:
    """A property's NPS point when it has one, the individually listed one first; else a polygon."""
    return min(features, key=lambda f: (not f.is_point, f.contributing != "Individually", f.layer, f.cr_id))


@dataclass
class Result:
    rows: list[dict]
    # No NPS point or polygon
    missing: list[dict]
    # Every NPS position outside the property's county, and no row in the positions file
    rejected: list[dict]
    # Placed from the positions file
    placed: list[dict]
    # Rows of the positions file for no listing
    unused: list[str]


def build_rows(listings: dict[str, dict], features: list[Feature],
               positions: dict[str, Position] | None = None) -> Result:
    """One row per listing with a position that passes, sorted by reference number."""
    positions = positions or {}
    by_property: dict[str, list[Feature]] = {}
    for feature in features:
        if feature.property_id in listings:
            by_property.setdefault(feature.property_id, []).append(feature)

    result = Result([], [], [], [], sorted(set(positions) - set(listings)))
    for ref in sorted(listings):
        listing = listings[ref]
        candidates = by_property.get(ref, [])
        valid = [f for f in candidates if f.in_county(listing["county"])]
        given = positions.get(ref)
        if given:
            chosen = choose_feature(candidates) if candidates else None
            row = {**listing, "county": given.county or listing["county"],
                   "restype": chosen.resource_type if chosen else "",
                   "position": "manual", "x": given.x, "y": given.y}
            result.placed.append({**row, "source": given.source})
        elif valid:
            chosen = choose_feature(valid)
            row = {**listing, "restype": chosen.resource_type,
                   "position": "point" if chosen.is_point else "polygon",
                   "x": round(chosen.x, 10), "y": round(chosen.y, 10)}
        elif candidates:
            result.rejected.append({**listing, "found": [
                (f.layer, round(f.x, 4), round(f.y, 4), sorted(f.counties or [])) for f in candidates]})
            continue
        else:
            result.missing.append(listing)
            continue
        result.rows.append(row)
    return result


def write_shapefile(path: Path, rows: list[dict]) -> None:
    import shapefile

    path.parent.mkdir(parents=True, exist_ok=True)
    with shapefile.Writer(str(path), shapeType=shapefile.POINT, encoding="utf-8") as writer:
        for spec in FIELDS:
            writer.field(*spec)
        for row in rows:
            writer.point(row["x"], row["y"])
            writer.record(*[row[name] for name, *_ in FIELDS])
    path.with_suffix(".cpg").write_text("UTF-8", encoding="ascii")
    path.with_suffix(".prj").write_text(WGS84_PRJ, encoding="ascii")


def read_current(path: Path) -> list[dict]:
    """The rows of the file written last time, for the summary; none when it doesn't exist."""
    if not path.with_suffix(".shp").exists():
        return []
    import shapefile

    with shapefile.Reader(str(path), encoding="utf-8") as reader:
        return [record.as_dict() for record in reader.records()]


def summary(current: list[dict], result: Result, source: str) -> list[str]:
    rows = result.rows
    before = {r["nris"]: r for r in current}
    after = {r["nris"]: r for r in rows}
    added = sorted(set(after) - set(before))
    dropped = sorted(set(before) - set(after))
    positions = Counter(r["position"] for r in rows)
    types = Counter(r["restype"] for r in rows if r["restype"])
    newest = max((r["listed"] for r in rows if r["listed"]), default="")
    lines = [
        f"source: {source}",
        f"rows: {len(current)} -> {len(rows)} (added {len(added)}, dropped {len(dropped)})",
        (f"positions: {positions['point']} NPS points, {positions['polygon']} inside an NPS polygon, "
         f"{positions['manual']} from {POSITIONS.name}"),
        "types: " + ", ".join(f"{name} {count}" for name, count in sorted(types.items())),
        f"newest listing: {newest}",
        f"from {POSITIONS.name}: {len(result.placed)}",
    ]
    lines += [f"  {p['nris']} {p['name']} ({p['county']}): {p['source']}" for p in result.placed]
    lines.append(f"left out, every NPS position outside its county: {len(result.rejected)}")
    lines += [f"  {r['nris']} {r['name']} ({r['county']}): {r['found']}" for r in result.rejected]
    lines.append(f"left out, no NPS point or polygon: {len(result.missing)}")
    lines += [f"  {m['nris']} {m['name']} ({m['county']}, {m['status']})" for m in result.missing]
    if result.unused:
        lines.append(f"rows of {POSITIONS.name} for no New York listing: " + ", ".join(result.unused))
    if dropped:
        lines.append("dropped: " + ", ".join(dropped[:50]) + (" ..." if len(dropped) > 50 else ""))
    return lines


# --- reading the geodatabase (needs pyogrio and shapely) ---

def read_table(gdb: str, layer: str, fields: list[str], geometry: bool):
    from pyogrio.raw import read

    meta, _, geoms, data = read(gdb, layer=layer, columns=fields, read_geometry=geometry,
                                datetime_as_string=True)
    names = list(meta["fields"])
    rows = [dict(zip(names, values)) for values in zip(*data)] if len(data) else []
    return rows, (list(geoms) if geometry else [])


def read_counties(archive: Path):
    """The state's counties from the Census file: (names, shapes, an index of their shapes)."""
    from shapely import wkb
    from shapely.strtree import STRtree

    records, geoms = read_table(f"/vsizip/{archive}", "cb_2024_us_county_500k", ["STATEFP", "NAME"], geometry=True)
    names, shapes = [], []
    for record, geom in zip(records, geoms):
        if text(record.get("STATEFP")) == STATE_FIPS:
            names.append(text(record.get("NAME")))
            shapes.append(wkb.loads(bytes(geom)))
    return names, shapes, STRtree(shapes)


def read_geodatabase(gdb: str, counties, property_ids: set[str]) -> list[Feature]:
    """The points and polygons of the given properties, each with the counties it is in or near."""
    from shapely import wkb

    names, _, index = counties
    features = []
    for layer in LAYERS:
        records, geoms = read_table(gdb, layer, FEATURE_FIELDS, geometry=True)
        for record, geom in zip(records, geoms):
            property_id = text(record.get("NR_PROPERTYID"))
            if geom is None or property_id not in property_ids:
                continue
            shape = wkb.loads(bytes(geom))
            if shape.is_empty:
                continue
            point = shape if layer.endswith("_pt") else shape.representative_point()
            x, y = point.coords[0][:2]
            near = frozenset(names[i] for i in index.query(shape, predicate="dwithin", distance=COUNTY_TOLERANCE))
            features.append(Feature(property_id, layer, text(record.get("CR_ID")),
                                    text(record.get("CONTRIBRES")), x, y, near))
    return features


def open_geodatabase(path: Path, workdir: Path) -> str:
    """The .gdb folder, extracting a .gdb.zip into workdir first."""
    if path.is_dir():
        return str(path)
    with zipfile.ZipFile(path) as archive:
        archive.extractall(workdir)
    found = sorted(workdir.glob("**/*.gdb"))
    if not found:
        raise SystemExit(f"no .gdb folder in {path}")
    return str(found[0])


# --- downloading the newest edition ---

def get(host: str, path: str) -> http.client.HTTPResponse:
    connection = http.client.HTTPSConnection(host, timeout=600)
    connection.request("GET", path, headers={"User-Agent": USER_AGENT})
    response = connection.getresponse()
    if response.status != 200:
        raise SystemExit(f"https://{host}{path}: HTTP {response.status}")
    return response


def newest_edition(reference: int = FIRST_REFERENCE, fetch=None) -> tuple[int, str, int]:
    """The newest reference in the chain, its issue date and its geodatabase file id."""
    fetch = fetch or (lambda ref: json.load(get(API_HOST, PROFILE_PATH.format(id=ref))))
    seen = set()
    profile = fetch(reference)
    while profile.get("newVersion") and profile["newVersion"] not in seen:
        seen.add(profile["referenceId"])
        profile = fetch(profile["newVersion"])
    issued = ((profile.get("bibliography") or {}).get("issued") or {}).get("yyyymmdd", "")
    for item in profile.get("filesAndLinks") or []:
        if item.get("fileName") == GDB_FILE and item.get("fileId"):
            return profile["referenceId"], issued, int(item["fileId"])
    raise SystemExit(f"reference {profile['referenceId']} has no {GDB_FILE}")


def download(host: str, path: str, target: Path) -> None:
    response = get(host, path)
    with target.open("wb") as out:
        while chunk := response.read(1 << 20):
            out.write(chunk)


def parse_args(argv: list[str] | None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=(__doc__ or "").split("\n\n")[0])
    parser.add_argument("--gdb", type=Path, help=f"a downloaded {GDB_FILE} or .gdb folder (default: download)")
    parser.add_argument("--counties", type=Path, help="a downloaded cb_2024_us_county_500k.zip (default: download)")
    parser.add_argument("--check", action="store_true", help="print the summary, write nothing")
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    args = parse_args(argv)
    with tempfile.TemporaryDirectory() as workdir:
        work = Path(workdir)
        if args.gdb:
            source, archive = str(args.gdb), args.gdb
        else:
            reference, issued, file_id = newest_edition()
            source = f"IRMA reference {reference} ({issued}), file {file_id}"
            archive = work / GDB_FILE
            print(f"downloading {source}", file=sys.stderr)
            download(FILE_HOST, DOWNLOAD_PATH.format(id=file_id), archive)
        county_file = args.counties
        if not county_file:
            county_file = work / Path(COUNTY_PATH).name
            download(COUNTY_HOST, COUNTY_PATH, county_file)
        gdb = open_geodatabase(archive, work / "gdb")
        main_rows, _ = read_table(gdb, MAIN_TABLE, MAIN_FIELDS, geometry=False)
        listings = merge_listings(main_rows)
        counties = read_counties(county_file)
        unknown = sorted({listing["county"] for listing in listings.values()} - set(counties[0]))
        if unknown:
            raise SystemExit("counties not in the Census file: " + ", ".join(unknown))
        features = read_geodatabase(gdb, counties, set(listings))

    result = build_rows(listings, features, read_positions())
    print("\n".join(summary(read_current(TARGET), result, source)))
    if not args.check:
        write_shapefile(TARGET, result.rows)
        print(f"wrote {TARGET.relative_to(FILES.parent)}.shp ({len(result.rows)} points)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
