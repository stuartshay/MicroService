"""Unit tests for refresh-outlines.py (no network, standard library only)."""

import importlib.util
import json
import sys
import contextlib
import io
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parent / "refresh-outlines.py"


def load():
    spec = importlib.util.spec_from_file_location("refresh_outlines", SCRIPT)
    if spec is None or spec.loader is None:
        raise ImportError(f"cannot load {SCRIPT}")
    module = importlib.util.module_from_spec(spec)
    sys.modules["refresh_outlines"] = module
    spec.loader.exec_module(module)
    return module


ro = load()

# Two MTA stations of one complex, and one far away
STATIONS = [
    ro.Station(20, 20, "R24", "City Hall", 40.713282, -74.006978),
    ro.Station(411, 622, "640", "Brooklyn Bridge-City Hall", 40.713065, -74.004131),
    ro.Station(308, 308, "118", "Cathedral Pkwy (110 St)", 40.803967, -73.966847),
]


def square(lat, lon, size=0.0002):
    """A closed square way's geometry around a point."""
    corners = [(lat, lon), (lat, lon + size), (lat + size, lon + size), (lat + size, lon), (lat, lon)]
    return [{"lat": a, "lon": b} for a, b in corners]


def way(id_, tags, geometry, closed=True):
    nodes = list(range(1, len(geometry) + 1))
    if closed:
        nodes[-1] = nodes[0]
    return {"type": "way", "id": id_, "tags": tags, "geometry": geometry, "nodes": nodes}


def node(id_, tags, lat, lon):
    return {"type": "node", "id": id_, "tags": tags, "lat": lat, "lon": lon}


def stop_area(id_, members):
    return {"type": "relation", "id": id_, "tags": {"public_transport": "stop_area"},
            "members": [{"type": t, "ref": r, "role": ""} for t, r in members]}


SUBWAY = {"railway": "platform", "level": "-1", "network": "NYC Subway"}


def sample():
    """City Hall's platforms and closed station, a PATH platform and a far one."""
    return {"elements": [
        # BMT City Hall: its stop area's station gives the MTA station id (railway:ref) 20
        way(907577713, {**SUBWAY, "name": "City Hall", "level": "-1;-2"}, square(40.71325, -74.00700)),
        node(1, {"railway": "station", "railway:ref": "20", "name": "City Hall"}, 40.7133, -74.0070),
        stop_area(10, [("way", 907577713), ("node", 1)]),
        # Brooklyn Bridge: its own GTFS stop id with a direction
        way(905647492, {**SUBWAY, "gtfs:stop_id": "640N;640S", "name": "Brooklyn Bridge"}, square(40.71300, -74.00420)),
        # Nearest station, no ids: 110 St
        way(449067973, {"railway": "platform", "location": "underground"}, square(40.80395, -73.96690)),
        # Elevated subway platform: subway=yes is kept
        way(5, {"public_transport": "platform", "subway": "yes", "layer": "2"}, square(40.80400, -73.96680)),
        # Not underground, not subway=yes: left out
        way(6, {"railway": "platform"}, square(40.80400, -73.96680)),
        # PATH: skipped
        way(7, {**SUBWAY, "network": "PATH", "subway": "yes"}, square(40.71320, -74.00690)),
        # A line, not an area: left out
        way(8, SUBWAY, square(40.71320, -74.00690)[:3], closed=False),
        # No MTA station within 150 m: dropped
        way(9, SUBWAY, square(40.75000, -73.90000)),
        # A station building
        way(11, {"building": "train_station", "name": "Control House"}, square(40.80380, -73.96700)),
        way(12, {"building": "train_station", "name": "Grand Central Terminal"}, square(40.71310, -74.00710)),
        # The closed IRT City Hall station and its loop; a main line 40 m away stays out
        node(1967476778, {"abandoned:railway": "station", "historic": "railway_station", "disused": "yes",
                          "name": "City Hall", "network": "NYC Subway", "wikidata": "Q2254337"}, 40.71265, -74.00670),
        way(821671638, {"railway": "subway", "name": "IRT City Hall Loop", "level": "-2", "tunnel": "yes"},
            [{"lat": 40.71260, "lon": -74.00690}, {"lat": 40.71265, "lon": -74.00665}, {"lat": 40.71250, "lon": -74.00640}],
            closed=False),
        way(13, {"railway": "subway", "name": "IRT Lexington Avenue Line"},
            [{"lat": 40.71301, "lon": -74.00700}, {"lat": 40.71301, "lon": -74.00600}], closed=False),
        # A demolished elevated station: no network, skipped
        node(3039734880, {"abandoned:railway": "station", "old_railway_operator": "BMT", "name": "Fulton Street"},
             40.71270, -74.00680),
    ]}


class FetchTest(unittest.TestCase):
    def test_retries_each_server_with_doubling_waits(self):
        calls, waits = [], []

        def post(server, _query):
            calls.append(server)
            if len(calls) < 5:
                raise RuntimeError("HTTP 504")
            return {"elements": [{"type": "node", "id": 1}]}

        with contextlib.redirect_stdout(io.StringIO()) as log:
            data = ro.fetch("query", post=post, sleep=waits.append, retry=ro.Retry(("a", "b"), 6, 10))

        self.assertIn("a: HTTP 504", log.getvalue())

        self.assertEqual(calls, ["a", "b", "a", "b", "a"])
        self.assertEqual(waits, [10, 20])
        self.assertEqual(data["elements"][0]["id"], 1)

    def test_gives_up_after_the_last_round(self):
        def post(server, _query):
            raise TimeoutError("timed out")

        waits = []
        retry = ro.Retry(("a",), 3, 1)
        with contextlib.redirect_stdout(io.StringIO()), self.assertRaises(RuntimeError):
            ro.fetch("query", post=post, sleep=waits.append, retry=retry)
        self.assertEqual(waits, [1, 2])

    def test_posts_only_to_the_overpass_servers(self):
        with self.assertRaises(ValueError):
            ro.post_query("example.com", "query")

    def test_a_runtime_error_remark_is_a_failure(self):
        with self.assertRaises(RuntimeError):
            ro.check_response({"elements": [{"id": 1}], "remark": "runtime error: Query timed out"})
        with self.assertRaises(RuntimeError):
            ro.check_response({"elements": []})

    def test_three_servers_and_a_generic_user_agent(self):
        self.assertEqual(ro.OVERPASS_SERVERS, ("overpass-api.de", "overpass.kumi.systems", "overpass.private.coffee"))
        self.assertNotIn("@", ro.USER_AGENT)

    def test_the_query_is_one_request_for_the_five_boroughs(self):
        query = ro.QUERY.read_text(encoding="utf-8")
        self.assertIn("area(id:3600175905)", query)
        self.assertIn("[out:json]", query)


class TagsTest(unittest.TestCase):
    def test_level_is_the_first_number(self):
        self.assertEqual(ro.level({"level": "-2;-1"}), -2)
        self.assertEqual(ro.level({"level": "1.5"}), 1.5)
        self.assertIsNone(ro.level({"level": "mezzanine"}))
        self.assertIsNone(ro.level({}))

    def test_underground(self):
        self.assertTrue(ro.underground({"level": "0;-1"}))
        self.assertTrue(ro.underground({"layer": "-1"}))
        self.assertTrue(ro.underground({"location": "underground"}))
        self.assertTrue(ro.underground({"subway": "yes"}))
        self.assertFalse(ro.underground({"level": "1", "layer": "1"}))

    def test_other_systems(self):
        self.assertTrue(ro.other_system({"network": "PATH"}))
        self.assertTrue(ro.other_system({"network": "Amtrak;NJ Transit;LIRR"}))
        self.assertTrue(ro.other_system({"network": "Metro-North Railroad", "train": "yes"}))
        self.assertTrue(ro.other_system({"train": "yes"}))
        self.assertTrue(ro.other_system({"bus": "yes"}))
        self.assertTrue(ro.other_system({"name": "Pennsylvania Station"}))
        self.assertTrue(ro.other_system({"wikipedia": "en:World Trade Center station (PATH)"}))
        self.assertFalse(ro.other_system({"network": "NYC Subway"}))
        self.assertFalse(ro.other_system({"name": "34th Street–Penn Station"}))
        self.assertFalse(ro.other_system({"name": "Times Square–42nd Street/Port Authority Bus Terminal"}))
        self.assertFalse(ro.other_system({"network": "Staten Island Railway", "train": "yes"}))

    def test_railway_ref_is_the_mta_station_id(self):
        self.assertEqual(ro.station_refs({"railway:ref": "118"}), ["118"])
        self.assertEqual(ro.gtfs_stops({"railway:ref": "118", "gtfs_stop_code": "L06"}), ["L06"])
        self.assertEqual(ro.gtfs_stops({"gtfs:stop_id": "R24N;R24S"}), ["R24N", "R24S"])


class GeometryTest(unittest.TestCase):
    def test_a_closed_way_is_a_counterclockwise_polygon(self):
        clockwise = square(40.0, -74.0)[::-1]
        geometry = ro.area_geometry(way(1, {}, clockwise))
        self.assertEqual(geometry["type"], "Polygon")
        self.assertGreater(ro.signed_area(geometry["coordinates"][0]), 0)

    def test_an_open_way_is_not_an_area(self):
        self.assertIsNone(ro.area_geometry(way(1, {}, square(40.0, -74.0)[:3], closed=False)))

    def test_rings_join_segments_either_way_round_and_drop_open_ones(self):
        a, b, c, d = (0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0)
        rings = ro.join_rings([[a, b], [c, b], [d, c], [a, d], [(5.0, 5.0), (6.0, 6.0)]])
        self.assertEqual(rings, [[a, b, c, d, a]])
        # Segments that meet the ring's start, either way round
        self.assertEqual(ro.join_rings([[b, c], [a, b], [a, d], [d, c]]), [[d, a, b, c, d]])

    def test_a_multipolygon_joins_its_ways_and_keeps_its_hole(self):
        outer = square(40.0, -74.0, 0.001)
        hole = square(40.0004, -73.9996, 0.0002)
        relation = {"type": "relation", "id": 1, "members": [
            {"type": "way", "ref": 1, "role": "outer", "geometry": outer[:3]},
            {"type": "way", "ref": 2, "role": "outer", "geometry": outer[2:][::-1]},
            {"type": "way", "ref": 3, "role": "inner", "geometry": hole},
        ]}
        geometry = ro.area_geometry(relation)
        self.assertEqual(geometry["type"], "Polygon")
        self.assertEqual(len(geometry["coordinates"]), 2)
        self.assertEqual(len(geometry["coordinates"][0]), 5)
        self.assertLess(ro.signed_area(geometry["coordinates"][1]), 0)

    def test_distance_is_zero_inside_and_metres_outside(self):
        polygon = ro.area_geometry(way(1, {}, square(40.0, -74.0, 0.001)))
        self.assertEqual(ro.distance((-73.9995, 40.0005), polygon), 0)
        # 0.001 degrees of latitude is about 111 m
        self.assertAlmostEqual(ro.distance((-73.9995, 40.002), polygon), 111.2, delta=0.5)

    def test_coordinates_are_rounded_to_seven_decimals(self):
        self.assertEqual(ro.rounded((-74.123456789, 40.987654321)), (-74.1234568, 40.9876543))


class BuildTest(unittest.TestCase):
    def setUp(self):
        self.extract = ro.build(sample(), STATIONS)
        self.by_id = {f["properties"]["osmId"]: f["properties"] for f in self.extract.features}

    def test_keeps_subway_platforms_and_buildings_with_their_complex(self):
        self.assertEqual(self.by_id["way/907577713"]["complexId"], 20)
        self.assertEqual(self.by_id["way/907577713"]["level"], -1)
        self.assertEqual(self.by_id["way/905647492"]["complexId"], 622)
        self.assertEqual(self.by_id["way/449067973"]["complexId"], 308)
        self.assertEqual(self.by_id["way/5"]["complexId"], 308)
        self.assertEqual(self.by_id["way/11"]["kind"], "building")
        self.assertEqual(self.extract.ties, {"stopArea": 1, "gtfs": 1, "nearest": 3})

    def test_leaves_out_other_systems_lines_and_platforms_above_ground(self):
        for left_out in ("way/6", "way/7", "way/8", "way/9", "way/12", "way/13", "node/3039734880"):
            self.assertNotIn(left_out, self.by_id)
        self.assertEqual(self.extract.dropped, ["platform way/9"])
        self.assertEqual(self.extract.skipped, 2)
        self.assertEqual(self.extract.skipped_closed, 1)

    def test_a_closed_station_and_its_track(self):
        station = self.by_id["node/1967476778"]
        track = self.by_id["way/821671638"]
        for properties in (station, track):
            self.assertEqual(properties["name"], "City Hall")
            self.assertEqual(properties["wikidata"], "Q2254337")
            self.assertIsNone(properties["complexId"])
        self.assertEqual(station["kind"], "closedStation")
        self.assertEqual(track["kind"], "track")
        self.assertEqual(track["level"], -2)
        geometries = {f["properties"]["osmId"]: f["geometry"]["type"] for f in self.extract.features}
        self.assertEqual(geometries["node/1967476778"], "Point")
        self.assertEqual(geometries["way/821671638"], "LineString")

    def test_properties_in_order(self):
        self.assertEqual(
            list(self.by_id["way/907577713"]),
            ["kind", "name", "level", "complexId", "osmId", "source", "attribution"])
        self.assertEqual(
            list(self.by_id["way/821671638"]),
            ["kind", "name", "level", "complexId", "osmId", "wikidata", "source", "attribution"])
        self.assertEqual(self.by_id["way/11"]["attribution"], "© OpenStreetMap contributors")
        self.assertEqual(self.by_id["way/11"]["source"], "OpenStreetMap")

    def test_sorted_and_stable(self):
        kinds = [f["properties"]["kind"] for f in self.extract.features]
        self.assertEqual(kinds, sorted(kinds, key=ro.KINDS.index))
        shuffled = sample()
        shuffled["elements"].reverse()
        self.assertEqual(ro.to_geojson(ro.build(shuffled, STATIONS).features), ro.to_geojson(self.extract.features))

    def test_geojson_is_one_feature_per_line_with_the_license(self):
        text = ro.to_geojson(self.extract.features)
        document = json.loads(text)
        self.assertEqual(document["type"], "FeatureCollection")
        self.assertEqual(document["attribution"], "© OpenStreetMap contributors")
        self.assertEqual(document["license"], "ODbL-1.0")
        self.assertEqual(len(text.splitlines()), len(self.extract.features) + 2)


class CommittedExtractTest(unittest.TestCase):
    """The committed outlines.geojson against the MTA station list."""

    @classmethod
    def setUpClass(cls):
        cls.features = json.loads(ro.OUTPUT.read_text(encoding="utf-8"))["features"]
        cls.complexes = {s.complex_id for s in ro.read_stations()}

    def test_every_area_has_a_known_complex_and_closed_ones_none(self):
        for f in self.features:
            p = f["properties"]
            if p["kind"] in ("platform", "building"):
                self.assertIn(p["complexId"], self.complexes, p["osmId"])
                self.assertIn(f["geometry"]["type"], ("Polygon", "MultiPolygon"))
            else:
                self.assertIsNone(p["complexId"])
                self.assertIn(p["kind"], ("track", "closedStation"))

    def test_city_hall(self):
        by_id = {f["properties"]["osmId"]: f["properties"] for f in self.features}
        self.assertEqual(by_id["way/907577713"]["complexId"], 20)
        self.assertEqual(by_id["way/821671638"]["kind"], "track")
        self.assertEqual(by_id["node/1967476778"]["kind"], "closedStation")

    def test_written_by_the_script(self):
        self.assertEqual(ro.to_geojson(self.features), ro.OUTPUT.read_text(encoding="utf-8"))


if __name__ == "__main__":
    unittest.main()
