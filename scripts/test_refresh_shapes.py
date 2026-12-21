"""Unit tests for refresh-shapes.py (no network). Needs pyshp and pyproj."""

import importlib.util
import sys
import unittest
from datetime import date
from pathlib import Path

SCRIPT = Path(__file__).resolve().parent / "refresh-shapes.py"


def load():
    spec = importlib.util.spec_from_file_location("refresh_shapes", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    sys.modules["refresh_shapes"] = module
    spec.loader.exec_module(module)
    return module


rs = load()


def layer(fields, rows, shape_type=1):
    """A layer of points at (i, i) with the given fields and records."""
    import shapefile

    shapes = []
    for i, _ in enumerate(rows):
        shapes.append(shapefile.Shape(shapeType=shape_type, points=[(float(i), float(i))], parts=[0]))
    return rs.Layer([list(f) for f in fields], shapes, [list(r) for r in rows], shape_type)


class ConversionTest(unittest.TestCase):
    def test_dates_and_yes_no(self):
        self.assertEqual(rs.us_date(date(2025, 11, 25)), "11/25/2025")
        self.assertEqual(rs.us_date(None), "")
        self.assertEqual(rs.yes_no("true"), "Yes")
        self.assertEqual(rs.yes_no("FALSE"), "No")
        self.assertEqual(rs.yes_no("Yes"), "Yes")
        self.assertEqual(rs.whole("1.0000"), 1)
        self.assertIsNone(rs.number("n/a"))

    def test_convert_renames_and_converts_fields(self):
        shape = rs.Shape(dataset="x", target="t", fields=(
            rs.Field("lp_number", "C", 254, 0, "lp_number"),
            rs.Field("desdate", "C", 254, 0, "date_desda", rs.us_date),
        ))
        export = layer([["lp_number", "C", 254, 0], ["date_desda", "D", 8, 0]], [["LP-00099", date(1965, 11, 23)]])
        result = rs.convert(shape, export)
        self.assertEqual([f[0] for f in result.fields], ["lp_number", "desdate"])
        self.assertEqual(result.records, [["LP-00099", "11/23/1965"]])

    def test_convert_refuses_an_export_without_a_field(self):
        shape = rs.Shape(dataset="x", target="t", fields=(rs.Field("a", "C", 1, 0, "missing"),))
        export = layer([["other", "C", 1, 0]], [["v"]])
        with self.assertRaises(RuntimeError):
            rs.convert(shape, export)

    def test_reproject_state_plane_feet_to_lon_lat(self):
        # The pair AbstractShapeServiceTest converts: NY State Plane Long Island feet to WGS 84
        feet = layer([["k", "C", 1, 0]], [["a"]])
        feet.shapes[0].points = [(1021192.94, 212550.02)]
        x, y = rs.reproject(feet, "EPSG:2263").shapes[0].points[0]
        self.assertAlmostEqual(x, -73.866667, places=5)
        self.assertAlmostEqual(y, 40.750000, places=5)
        # Without a source projection the layer is left as it is
        self.assertIs(rs.reproject(feet, None), feet)


class KeepTest(unittest.TestCase):
    shape = rs.Shape(dataset="x", target="t", key="lp_number", keep_dropped=True)
    fields = [["lp_number", "C", 254, 0], ["name", "C", 254, 0]]

    def test_keeps_the_dropped_features_marked(self):
        fresh = layer(self.fields, [["LP-1", "One (city)"]])
        current = layer(self.fields, [["LP-1", "One"], ["LP-2", "Two"]])
        merged, kept = rs.merge_kept(self.shape, fresh, current)
        self.assertEqual(kept, ["LP-2"])
        self.assertEqual([f[0] for f in merged.fields], ["lp_number", "name", "kept"])
        self.assertEqual(merged.records, [["LP-1", "One (city)", ""], ["LP-2", "Two", "Yes"]])
        self.assertEqual(len(merged.shapes), 2)

    def test_takes_the_fresh_file_alone_without_keep_or_a_current_file(self):
        fresh = layer(self.fields, [["LP-1", "One"]])
        self.assertEqual(rs.merge_kept(self.shape, fresh, None), (fresh, []))
        plain = rs.Shape(dataset="x", target="t", key="lp_number")
        self.assertEqual(rs.merge_kept(plain, fresh, layer(self.fields, [["LP-2", "Two"]]))[1], [])


class SortTest(unittest.TestCase):
    def test_rows_are_sorted_with_their_shapes(self):
        shape = rs.Shape(dataset="x", target="t", order=("station_id", "type"))
        rows = layer([["station_id", "N", 9, 0], ["type", "C", 9, 0]],
                     [[2, "Stair"], [1, "Stair"], [1, "Elevator"], [None, "Ramp"]])
        result = rs.sort_rows(shape, rows)
        self.assertEqual(result.records, [[None, "Ramp"], [1, "Elevator"], [1, "Stair"], [2, "Stair"]])
        # Each record keeps its point: the input had row i at (i, i)
        self.assertEqual([s.points[0][0] for s in result.shapes], [3.0, 2.0, 1.0, 0.0])

    def test_without_an_order_the_layer_is_left_as_it_is(self):
        rows = layer([["k", "C", 1, 0]], [["b"], ["a"]])
        self.assertIs(rs.sort_rows(rs.Shape(dataset="x", target="t"), rows), rows)


class SubwayEntrancesTest(unittest.TestCase):
    """The MTA entrances (data.ny.gov i9wp-a4ja): the export's cut field names are renamed."""

    export_fields = [["division", "C", 254, 0], ["line", "C", 254, 0], ["borough", "C", 254, 0],
                     ["stop_name", "C", 254, 0], ["complex_id", "C", 254, 0], ["constituen", "C", 254, 0],
                     ["station_id", "C", 254, 0], ["gtfs_stop_", "C", 254, 0], ["daytime_ro", "C", 254, 0],
                     ["entrance_t", "C", 254, 0], ["entry_allo", "C", 254, 0], ["exit_allow", "C", 254, 0],
                     ["entrance_l", "N", 33, 31], ["entrance_2", "N", 33, 31]]

    def test_is_fetched_from_data_ny_gov(self):
        self.assertEqual(rs.SHAPES["Subway"].host, "data.ny.gov")
        self.assertEqual(rs.SHAPES["Subway"].dataset, "i9wp-a4ja")

    def test_fields_are_renamed_and_ids_are_numbers(self):
        shape = rs.SHAPES["Subway"]
        export = layer(self.export_fields, [[
            "IRT", "Broadway - 7Av", "M", "Cathedral Pkwy (110 St)", "308", "Cathedral Pkwy (110 St)",
            "308", "118", "1", "Elevator", "YES", "NO", 40.8042714, -73.966413]])
        result = rs.sort_rows(shape, rs.convert(shape, export))
        self.assertEqual([f[0] for f in result.fields], [
            "station_id", "complex_id", "gtfs_stop", "stop_name", "line", "division", "borough",
            "routes", "type", "entry", "exit", "latitude", "longitude"])
        self.assertEqual(result.records, [[
            308, 308, "118", "Cathedral Pkwy (110 St)", "Broadway - 7Av", "IRT", "M", "1",
            "Elevator", "YES", "NO", 40.8042714, -73.966413]])

    def test_refresh_asks_for_the_dataset_on_its_host(self):
        asked = []

        def fetch(dataset, host):
            asked.append((dataset, host))
            raise RuntimeError("stop")

        with self.assertRaises(RuntimeError):
            rs.refresh("Subway", check=True, fetch=fetch)
        self.assertEqual(asked, [("i9wp-a4ja", "data.ny.gov")])

    def test_station_and_complex_ids_follow_the_station_list(self):
        fields = [["station_id", "N", 9, 0], ["complex_id", "N", 9, 0], ["gtfs_stop", "C", 254, 0],
                  ["stop_name", "C", 254, 0]]
        stations = [(456, 456, "712", "61 St-Woodside"), (28, 28, "R32", "Union St"),
                    (283, 283, "G26", "Greenpoint Av"), (151, 151, "D13", "145 St"),
                    (117, 602, "L03", "14 St-Union Sq"), (15, 602, "R20", "14 St-Union Sq")]
        rows = layer(fields, [
            [456, 457, "712", "61 St-Woodside"],   # wrong complex: the station's
            [28, 283, "G26", "Greenpoint Av"],      # another station's id: the GTFS stop's
            [151, 151, "A12; D13", "145 St"],       # right already, the second stop id is listed
            [117, 602, "R20", "14 St-Union Sq"],    # its own name: keeps its station
            [999, 5, "X99", "Nowhere"],             # in neither: as it is
        ])
        result, fixes = rs.subway_station_ids(rows, stations)
        self.assertEqual([r[:2] for r in result.records], [[456, 456], [283, 283], [151, 151], [117, 602], [999, 5]])
        self.assertEqual(len(fixes), 2)
        self.assertIn("61 St-Woodside (712): station 456 complex 457 -> station 456 complex 456", fixes)

    def test_reads_the_repository_station_list(self):
        stations = rs.read_stations()
        self.assertIn((1, 1, "R01", "Astoria-Ditmars Blvd"), stations)

    def test_download_refuses_another_host(self):
        with self.assertRaises(ValueError):
            rs.download("i9wp-a4ja", "example.com")


class NeighborhoodTabulationAreasTest(unittest.TestCase):
    """The 2020 NTAs (9nt8-h7nd): the WGS 84 export with the field names of DCP's release."""

    export_fields = [["borocode", "N", 33, 31], ["boroname", "C", 254, 0], ["countyfips", "C", 254, 0],
                     ["nta2020", "C", 254, 0], ["ntaname", "C", 254, 0], ["ntaabbrev", "C", 254, 0],
                     ["ntatype", "C", 254, 0], ["cdta2020", "C", 254, 0], ["cdtaname", "C", 254, 0],
                     ["shape_leng", "N", 33, 31], ["shape_area", "N", 33, 31]]

    def test_is_the_wgs84_export(self):
        shape = rs.SHAPES["NeighborhoodTabulationAreas"]
        self.assertEqual(shape.dataset, "9nt8-h7nd")
        self.assertEqual(shape.target, "Neighborhood_Tabulation_Areas/WGS84/nynta2020")
        # The export is already lon/lat
        self.assertIsNone(shape.source_crs)
        self.assertFalse(shape.keep_dropped)

    def test_fields_take_the_release_names_and_types(self):
        shape = rs.SHAPES["NeighborhoodTabulationAreas"]
        export = layer(self.export_fields, [[
            1.0, "Manhattan", "061", "MN0301", "Chinatown-Two Bridges", "Chntwn", "0", "MN03",
            "MN03 Lower East Side-Chinatown (CD 3 Equivalent)", 16493.5639501, 11541430.7896]], shape_type=5)
        result = rs.convert(shape, export)
        self.assertEqual([f[0] for f in result.fields], [
            "BoroCode", "BoroName", "CountyFIPS", "NTA2020", "NTAName", "NTAAbbrev", "NTAType",
            "CDTA2020", "CDTAName", "Shape_Leng", "Shape_Area"])
        self.assertEqual(result.records, [[
            1, "Manhattan", "061", "MN0301", "Chinatown-Two Bridges", "Chntwn", "0", "MN03",
            "MN03 Lower East Side-Chinatown (CD 3 Equivalent)", 16493.5639501, 11541430.7896]])


class LandmarkSitesTest(unittest.TestCase):
    """LPC's individual landmark sites (buis-pvji): the export with the old file's field names."""

    export_fields = [["borough", "C", 254, 0], ["block", "N", 33, 31], ["lot", "N", 33, 31],
                     ["address", "C", 254, 0], ["bbl", "N", 33, 31], ["lpc_name", "C", 254, 0],
                     ["lpc_lpnumb", "C", 254, 0], ["lpc_sitede", "C", 254, 0], ["lpc_sitest", "C", 254, 0],
                     ["lpc_altern", "C", 254, 0], ["date_desda", "D", 8, 0], ["time_desda", "C", 254, 0],
                     ["landmarkty", "C", 254, 0], ["url_report", "C", 254, 0], ["cd", "C", 254, 0],
                     ["shape_leng", "N", 33, 31], ["shape_area", "N", 33, 31]]

    def row(self, lp_number, kind="Individual Landmark"):
        return ["BK", 174.0, 1201.0, "362 SCHERMERHORN STREET ", 3001741201.0, "Public School 15 Annex",
                lp_number, "Borough of Brooklyn, Tax Map Block 174, Lot 1201", "Designated", "",
                date(2026, 4, 7), "00:00:00.000", kind, "", "302", 257.19, 4003.79]

    def test_is_the_lpc_dataset_keeping_the_sites_it_drops(self):
        shape = rs.SHAPES["IndividualLandmarkSite"]
        self.assertEqual(shape.dataset, "buis-pvji")
        self.assertEqual(shape.target, "Individual_Landmark_Sites/Individual_Landmark_Sites")
        self.assertEqual(shape.key, "lpc_lpnumb")
        self.assertTrue(shape.keep_dropped)
        self.assertIsNone(shape.source_crs)

    def test_fields_take_the_old_names_rows_are_numbered_and_the_type_is_written_out(self):
        shape = rs.SHAPES["IndividualLandmarkSite"]
        export = layer(self.export_fields, [self.row("LP-02694", "Individual"), self.row("LP-02695")], shape_type=5)

        result, fixes = shape.reconcile(rs.convert(shape, export))

        self.assertEqual(result.names, [
            "address", "bbl", "block", "borough", "date_des_d", "time_des_d", "landmark_t", "lot", "lpc_altern",
            "lpc_lpnumb", "lpc_name", "lpc_site_d", "lpc_site_s", "objectid", "shape_area", "shape_leng",
            "url_report"])
        first = dict(zip(result.names, result.records[0]))
        self.assertEqual(first["address"], "362 SCHERMERHORN STREET")
        self.assertEqual(first["date_des_d"], date(2026, 4, 7))
        self.assertEqual(first["lpc_site_d"], "Borough of Brooklyn, Tax Map Block 174, Lot 1201")
        self.assertEqual(first["lpc_site_s"], "Designated")
        self.assertEqual(first["landmark_t"], "Individual Landmark")
        self.assertEqual([r[result.names.index("objectid")] for r in result.records], [1.0, 2.0])
        self.assertEqual(fixes, ["LP-02694: landmark type Individual -> Individual Landmark"])

    def test_refuses_an_export_without_the_renamed_fields(self):
        shape = rs.SHAPES["IndividualLandmarkSite"]
        fields = [f if f[0] != "lpc_sitest" else ["lpc_site_s", "C", 254, 0] for f in self.export_fields]
        with self.assertRaisesRegex(RuntimeError, "lpc_sitest"):
            rs.convert(shape, layer(fields, [self.row("LP-02696")], shape_type=5))


class BikeRoutesTest(unittest.TestCase):
    """NYC DOT bike routes (mzxg-pwib): current routes, with readable fields, a line per route."""

    export_fields = [["segmentid", "C", 254, 0], ["status", "C", 254, 0], ["street", "C", 254, 0],
                     ["fromstreet", "C", 254, 0], ["tostreet", "C", 254, 0], ["facilitycl", "C", 254, 0],
                     ["bikedir", "C", 254, 0], ["ft_facilit", "C", 254, 0], ["tf_facilit", "C", 254, 0],
                     ["ft2facilit", "C", 254, 0], ["tf2facilit", "C", 254, 0], ["date_instd", "D", 8, 0],
                     ["gwsystem", "C", 254, 0], ["boro", "N", 33, 31]]
    greenway = ["Current", "HUDSON RIVER GREENWAY", "W 135 ST", "W 145 ST", "I", "2",
                "Protected", "Protected", "", "", date(1990, 1, 1), "Manhattan Waterfront", 1.0]

    def export(self):
        export = layer(self.export_fields, [
            ["0166352", *self.greenway],
            ["0185429", "Retired", "RIVERSIDE DR", "BROADWAY", "SEAMAN AVE", "III", "L",
             "", "Signed Route", "", "", date(2003, 6, 1), "", 1.0],
            ["0138622", "Current", "RIVERSIDE DR", "BROADWAY", "STAFF ST", "II", "R",
             "Conventional", "", "Shared", "", None, "", 1.0],
            ["0166353", *self.greenway],
            ["0236630", "Current", "PELHAM PKWY GREENWAY", "STILLWELL AV", "BURR AV", "I", "2",
             "Protected", "", "", "", date(2010, 1, 1), "Mosholu-Pelham", 2.0],
        ], shape_type=3)
        # The last segment has no line, as ten in the export have none
        export.shapes[4].points, export.shapes[4].parts = [], []
        return export

    def test_is_the_dot_dataset(self):
        shape = rs.SHAPES["BikeRoutes"]
        self.assertEqual(shape.dataset, "mzxg-pwib")
        self.assertEqual(shape.target, "Bike_Routes/WGS84/Bike_Routes")
        self.assertIsNone(shape.source_crs)

    def test_keeps_current_routes_with_readable_fields_a_line_per_route(self):
        result, notes = rs.bike_routes(rs.convert(rs.SHAPES["BikeRoutes"], self.export()))
        self.assertEqual([f[0] for f in result.fields], [
            "street", "fromstreet", "tostreet", "class", "kind", "lanes", "direction",
            "installed", "greenway", "boro", "segments"])
        self.assertEqual(result.records, [
            ["HUDSON RIVER GREENWAY", "W 135 ST", "W 145 ST", "I", "Path or protected lane",
             "Protected", "Two-way", 1990, "Manhattan Waterfront", 1, 2],
            ["RIVERSIDE DR", "BROADWAY", "STAFF ST", "II", "Bike lane",
             "Conventional / Shared", "One-way", None, "", 1, 1],
        ])
        # The greenway's two segments are the two parts of its line; the retired route and the
        # segment without a line are left out
        self.assertEqual(result.shapes[0].points, [(0.0, 0.0), (3.0, 3.0)])
        self.assertEqual(list(result.shapes[0].parts), [0, 1])
        self.assertEqual(result.shapes[1].points, [(2.0, 2.0)])
        self.assertEqual(notes, ["left out 1 retired routes and 1 segments without a line",
                                 "3 segments in 2 routes"])

    def test_direction_is_two_way_one_way_or_blank(self):
        export = rs.convert(rs.SHAPES["BikeRoutes"], self.export())
        direction = rs.BIKE_ROUTE_FIELDS.index(next(f for f in rs.BIKE_ROUTE_FIELDS if f.name == "direction"))
        for bikedir, expected in (("2", "Two-way"), ("L", "One-way"), ("R", "One-way"), ("", ""), ("X", "")):
            export.records[0][export.names.index("bikedir")] = bikedir
            result, _ = rs.bike_routes(export)
            self.assertEqual(result.records[0][direction], expected, bikedir)

    def test_refuses_an_export_without_the_lane_fields(self):
        export = layer([f for f in self.export_fields if f[0] != "tf2facilit"], [])
        with self.assertRaises(RuntimeError):
            rs.bike_routes(export)

    def test_refresh_sorts_the_routes_by_borough_and_street(self):
        shape = rs.SHAPES["BikeRoutes"]
        result, _ = shape.reconcile(rs.convert(shape, self.export()))
        self.assertEqual(rs.sort_rows(shape, result).keys("street"), ["HUDSON RIVER GREENWAY", "RIVERSIDE DR"])


class ParkZonesTest(unittest.TestCase):
    """NYC Parks' zones (4j29-i5ry): today's zones, with readable fields, sorted by park and zone."""

    export_fields = [["acres", "N", 33, 31], ["borough", "C", 254, 0], ["department", "C", 254, 0],
                     ["descriptio", "C", 254, 0], ["gispropnum", "C", 254, 0], ["location", "C", 254, 0],
                     ["omppropid", "C", 254, 0], ["propname", "C", 254, 0], ["retired", "L", 1, 0]]

    def export(self):
        return layer(self.export_fields, [
            [28.25502865, "M", "M-13", "Central Park-Reservoir (Northwest)", "M010",
             "West Drive To 92 St, Reservoir, East Drive, 97 St Transverse", "M010-ZN34", "Central Park", False],
            [12.5, "B", "B-07", "Prospect Park-Long Meadow", "B073", "Long Meadow", "B073-ZN05", "Prospect Park", False],
            [3.0, "M", "M-13", "Central Park-Old Zone", "M010", "", "M010-ZN99", "Central Park", True],
            [0.81784579, "M", "M-13", "Central Park-Columbus Circle", "M010",
             "Broadway, 8th Ave, Central Park South", "M010-01", "Central Park", False],
        ], shape_type=5)

    def test_is_the_parks_dataset(self):
        shape = rs.SHAPES["ParkZones"]
        self.assertEqual(shape.dataset, "4j29-i5ry")
        self.assertEqual(shape.target, "Park_Zones/WGS84/Park_Zones")
        self.assertIsNone(shape.source_crs)

    def test_leaves_out_retired_zones_with_readable_fields_sorted_by_park_and_zone(self):
        shape = rs.SHAPES["ParkZones"]
        result, notes = shape.reconcile(rs.convert(shape, self.export()))
        result = rs.sort_rows(shape, result)
        self.assertEqual([f[0] for f in result.fields], [
            "zone", "name", "park", "gispropnum", "location", "acres", "borough", "district"])
        self.assertEqual(result.records, [
            ["B073-ZN05", "Prospect Park-Long Meadow", "Prospect Park", "B073", "Long Meadow", 12.5, "B", "B-07"],
            ["M010-01", "Central Park-Columbus Circle", "Central Park", "M010",
             "Broadway, 8th Ave, Central Park South", 0.82, "M", "M-13"],
            ["M010-ZN34", "Central Park-Reservoir (Northwest)", "Central Park", "M010",
             "West Drive To 92 St, Reservoir, East Drive, 97 St Transverse", 28.26, "M", "M-13"],
        ])
        self.assertEqual(notes, ["left out 1 retired zones"])

    def test_refuses_an_export_without_the_zone_id(self):
        shape = rs.SHAPES["ParkZones"]
        export = layer([f for f in self.export_fields if f[0] != "omppropid"], [])
        with self.assertRaises(RuntimeError):
            rs.convert(shape, export)


class WriteTest(unittest.TestCase):
    def test_text_fields_are_as_wide_as_their_longest_value(self):
        specs = rs.compact([["name", "C", 254, 0], ["n", "N", 10, 0]], [["Café", 1], ["ab", 2]])
        self.assertEqual(specs, [["name", "C", 5, 0], ["n", "N", 10, 0]])

    def test_every_shape_is_configured_with_a_dataset_and_target(self):
        for name, shape in rs.SHAPES.items():
            self.assertRegex(shape.dataset, r"^[a-z0-9]{4}-[a-z0-9]{4}$", name)
            self.assertTrue(shape.target.endswith(Path(shape.target).name), name)
            self.assertIn(shape.host, rs.DATASET_HOSTS, name)

    def test_unknown_shape_is_refused(self):
        with self.assertRaises(SystemExit):
            rs.parse_args(["NoSuchShape"])


if __name__ == "__main__":
    unittest.main()
