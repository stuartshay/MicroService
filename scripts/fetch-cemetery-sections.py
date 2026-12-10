#!/usr/bin/env python3
"""Write files/Cemetery_Sections from Green-Wood Cemetery's published section outlines.

Green-Wood publishes its burial sections on its own ArcGIS server ("Grave Lot Sections",
credited to Alliance for Public Gardens GIS, Green-Wood Cemetery). This script takes a
snapshot: it queries every section as GeoJSON in WGS 84 and writes a shapefile with a
UTF-8 .cpg, one polygon per section, sorted by section (1, 2, ... 197, 197A, 198, ... 207,
then the lettered and named sections). The fields are

    section   the section as the cemetery writes it: 35, 197A, N, ARBOR
    name      "Section 35", the title a map shows for it
    cemetery  "Green-Wood Cemetery"

    pip install pyshp==3.1.14
    python3 scripts/fetch-cemetery-sections.py --check   # compare with the current file
    python3 scripts/fetch-cemetery-sections.py           # write it

The owner chose a credited snapshot over a live link (2026-12-03,
docs/cemetery-sections-plan.md): refresh it by hand when Green-Wood changes its sections.
"""

from __future__ import annotations

import argparse
import http.client
import json
import re
import sys
import urllib.parse
from pathlib import Path
from typing import Callable

import shapefile

HOST = "gardens.green-wood.com"
QUERY_PATH = "/server/rest/services/Hosted/Grave_Lot_Sections/FeatureServer/0/query"
CEMETERY = "Green-Wood Cemetery"
USER_AGENT = "MicroService-fetch-cemetery-sections (+https://github.com/stuartshay/MicroService)"
TARGET = Path(__file__).resolve().parent.parent / "files" / "Cemetery_Sections" / "WGS84" / "Cemetery_Sections"
WGS84_PRJ = (
    'GEOGCS["GCS_WGS_1984",DATUM["D_WGS_1984",SPHEROID["WGS_1984",6378137.0,298.257223563]],'
    'PRIMEM["Greenwich",0.0],UNIT["Degree",0.0174532925199433]]'
)


def download() -> dict:
    """Every section, as a GeoJSON FeatureCollection in WGS 84."""
    query = urllib.parse.urlencode({"where": "1=1", "outFields": "section", "outSR": "4326", "f": "geojson"})
    connection = http.client.HTTPSConnection(HOST, timeout=120)
    try:
        connection.request("GET", f"{QUERY_PATH}?{query}", headers={"User-Agent": USER_AGENT})
        response = connection.getresponse()
        body = response.read()
        if response.status != 200:
            raise RuntimeError(f"{HOST} returned {response.status}")
    finally:
        connection.close()
    collection = json.loads(body)
    if "error" in collection:
        raise RuntimeError(f"{HOST}: {collection['error']}")
    return collection


def section_order(section: str) -> tuple:
    """Numbered sections in number order (197A after 197), then the others alphabetically."""
    match = re.fullmatch(r"(\d+)([A-Z]*)", section)
    return (0, int(match.group(1)), match.group(2)) if match else (1, 0, section)


def sections(collection: dict) -> list[tuple[str, dict]]:
    """(section, geometry) per feature, sorted; fails on no sections, or a blank, repeated or non-polygon one."""
    features = collection.get("features") or []
    if not features:
        raise ValueError("the server returned no sections")
    rows = []
    for feature in features:
        section = str((feature.get("properties") or {}).get("section") or "").strip().upper()
        geometry = feature.get("geometry") or {}
        if not section:
            raise ValueError("a section has no number")
        if geometry.get("type") not in ("Polygon", "MultiPolygon"):
            raise ValueError(f"section {section} is a {geometry.get('type')}, not a polygon")
        rows.append((section, geometry))
    names = [s for s, _ in rows]
    repeated = sorted({s for s in names if names.count(s) > 1})
    if repeated:
        raise ValueError(f"sections repeated: {', '.join(repeated)}")
    return sorted(rows, key=lambda row: section_order(row[0]))


def title(section: str) -> str:
    """The map's title: Section 35, Section 197A, Arbor Section for a named one."""
    return f"Section {section}" if re.fullmatch(r"\d+[A-Z]*|[A-Z]", section) else f"{section.title()} Section"


def current() -> list[str]:
    if not TARGET.with_suffix(".shp").exists():
        return []
    reader = shapefile.Reader(str(TARGET), encoding="utf-8")
    try:
        return [r["section"] for r in reader.records()]
    finally:
        reader.close()


def write(rows: list[tuple[str, dict]]) -> None:
    TARGET.parent.mkdir(parents=True, exist_ok=True)
    width = max(len(s.encode("utf-8")) for s, _ in rows)
    with shapefile.Writer(str(TARGET), shapeType=shapefile.POLYGON, encoding="utf-8") as writer:
        writer.field("section", "C", width, 0)
        writer.field("name", "C", max(len(title(s)) for s, _ in rows), 0)
        writer.field("cemetery", "C", len(CEMETERY), 0)
        for section, geometry in rows:
            # pyshp winds the rings the shapefile way (outer clockwise)
            writer.shape(geometry)
            writer.record(section, title(section), CEMETERY)
    TARGET.with_suffix(".cpg").write_text("UTF-8", encoding="ascii")
    TARGET.with_suffix(".prj").write_text(WGS84_PRJ, encoding="ascii")


def run(check: bool, fetch: Callable[[], dict] = download) -> str:
    rows = sections(fetch())
    before = current()
    after = [s for s, _ in rows]
    added = sorted(set(after) - set(before), key=section_order)
    dropped = sorted(set(before) - set(after), key=section_order)
    lines = [f"Cemetery sections: {len(before)} -> {len(after)}"]
    if added:
        lines.append(f"  added: {', '.join(added)}")
    if dropped:
        lines.append(f"  dropped: {', '.join(dropped)}")
    if not check:
        write(rows)
        lines.append(f"  wrote {TARGET.relative_to(TARGET.parents[3])}.shp")
    return "\n".join(lines)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Write files/Cemetery_Sections from Green-Wood Cemetery's section outlines.")
    parser.add_argument("--check", action="store_true", help="compare with the current file, write nothing")
    args = parser.parse_args(argv)
    print(run(args.check))
    return 0


if __name__ == "__main__":
    sys.exit(main())
