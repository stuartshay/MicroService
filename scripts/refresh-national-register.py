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
the NPS drew only as a polygon, a point inside that polygon. Properties with neither are left
out and listed. A property listed more than once under one reference number (a boundary
increase, additional documentation) is one row, with its earliest listing date.

    pip install pyshp==3.1.14 pyogrio shapely
    python3 scripts/refresh-national-register.py                   # download the newest edition
    python3 scripts/refresh-national-register.py --gdb NRIS_CR_Standards_Public.gdb.zip
    python3 scripts/refresh-national-register.py --gdb ... --check # summary only, write nothing

Reading the geodatabase needs GDAL, which pyogrio's wheels include.
"""

from __future__ import annotations

import argparse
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
GDB_FILE = "NRIS_CR_Standards_Public.gdb.zip"
USER_AGENT = "MicroService-refresh-national-register (+https://github.com/stuartshay/MicroService)"

FILES = Path(__file__).resolve().parent.parent / "files"
TARGET = FILES / "National_Register_Historic_Places" / "NRHP"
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

    @property
    def is_point(self) -> bool:
        return self.layer.endswith("_pt")

    @property
    def resource_type(self) -> str:
        return RESOURCE_TYPES[self.layer[2:].rsplit("_", 1)[0]]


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


def build_rows(listings: dict[str, dict], features: list[Feature]) -> tuple[list[dict], list[dict]]:
    """One row per listing that has a position, sorted by reference number, and those without."""
    by_property: dict[str, list[Feature]] = {}
    for feature in features:
        if feature.property_id in listings:
            by_property.setdefault(feature.property_id, []).append(feature)

    rows, missing = [], []
    for ref in sorted(listings):
        listing = listings[ref]
        candidates = by_property.get(ref)
        if not candidates:
            missing.append(listing)
            continue
        chosen = choose_feature(candidates)
        rows.append({
            **listing,
            "restype": chosen.resource_type,
            "position": "point" if chosen.is_point else "polygon",
            "x": round(chosen.x, 10),
            "y": round(chosen.y, 10),
        })
    return rows, missing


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


def summary(current: list[dict], rows: list[dict], missing: list[dict], source: str) -> list[str]:
    before = {r["nris"]: r for r in current}
    after = {r["nris"]: r for r in rows}
    added = sorted(set(after) - set(before))
    dropped = sorted(set(before) - set(after))
    positions = Counter(r["position"] for r in rows)
    types = Counter(r["restype"] for r in rows)
    newest = max((r["listed"] for r in rows if r["listed"]), default="")
    lines = [
        f"source: {source}",
        f"rows: {len(current)} -> {len(rows)} (added {len(added)}, dropped {len(dropped)})",
        f"positions: {positions['point']} NPS points, {positions['polygon']} inside an NPS polygon",
        "types: " + ", ".join(f"{name} {count}" for name, count in sorted(types.items())),
        f"newest listing: {newest}",
        f"left out, no NPS point or polygon: {len(missing)}",
    ]
    lines += [f"  {m['nris']} {m['name']} ({m['county']}, {m['status']})" for m in missing]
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


def read_geodatabase(gdb: str) -> tuple[list[dict], list[Feature]]:
    from shapely import wkb

    main, _ = read_table(gdb, MAIN_TABLE, MAIN_FIELDS, geometry=False)
    features = []
    for layer in LAYERS:
        records, geoms = read_table(gdb, layer, FEATURE_FIELDS, geometry=True)
        for record, geom in zip(records, geoms):
            if geom is None:
                continue
            shape = wkb.loads(bytes(geom))
            if shape.is_empty:
                continue
            point = shape if layer.endswith("_pt") else shape.representative_point()
            x, y = point.coords[0][:2]
            features.append(Feature(text(record.get("NR_PROPERTYID")), layer, text(record.get("CR_ID")),
                                    text(record.get("CONTRIBRES")), x, y))
    return main, features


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


def download(file_id: int, target: Path) -> None:
    response = get(FILE_HOST, DOWNLOAD_PATH.format(id=file_id))
    with target.open("wb") as out:
        while chunk := response.read(1 << 20):
            out.write(chunk)


def parse_args(argv: list[str] | None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=(__doc__ or "").split("\n\n")[0])
    parser.add_argument("--gdb", type=Path, help=f"a downloaded {GDB_FILE} or .gdb folder (default: download)")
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
            download(file_id, archive)
        main_rows, features = read_geodatabase(open_geodatabase(archive, work / "gdb"))

    rows, missing = build_rows(merge_listings(main_rows), features)
    print("\n".join(summary(read_current(TARGET), rows, missing, source)))
    if not args.check:
        write_shapefile(TARGET, rows)
        print(f"wrote {TARGET.relative_to(FILES.parent)}.shp ({len(rows)} points)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
