"""Unit tests for refresh-national-register.py (no network, no GDAL). Needs pyshp."""

import importlib.util
import sys
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parent / "refresh-national-register.py"


def load():
    spec = importlib.util.spec_from_file_location("refresh_national_register", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    sys.modules["refresh_national_register"] = module
    spec.loader.exec_module(module)
    return module


rn = load()


def listing(ref, name, listed: str | None = "2002-03-12T00:00:00Z", state="NEW YORK", **extra):
    row = {"Ref_": ref, "Property_Name": name, "Status": "Listed", "City": "Brooklyn", "County": "Kings",
           "External_Link": f"https://catalog.archives.gov/id/{ref}", "Listed_Date": listed,
           "Name_of_Multiple_Property_Listing": None, "NHL_Designated_Date": None, "State": state,
           "Street___Number": "1 Main St.", "Restricted_Address": None}
    row.update(extra)
    return row


def feature(ref, layer, x=-73.9, y=40.6, cr_id="A", contributing="Unknown", counties=None):
    return rn.Feature(ref, layer, cr_id, contributing, x, y, None if counties is None else frozenset(counties))


class MergeListingsTest(unittest.TestCase):
    def test_keeps_the_state_and_one_row_per_reference(self):
        merged = rn.merge_listings([
            listing("02001324", "Payne, Colonel Oliver Hazard, Estate (Boundary Increase)", "2024-01-19T00:00:00Z"),
            listing("02001324", "Payne, Col. Oliver Hazard, Estate", "2002-11-15T00:00:00Z"),
            listing("99000001", "Somewhere Else", state="NEW JERSEY"),
        ])
        self.assertEqual(list(merged), ["02001324"])
        self.assertEqual(merged["02001324"]["name"], "Payne, Col. Oliver Hazard, Estate")
        self.assertEqual(merged["02001324"]["listed"], "2002-11-15")

    def test_a_group_of_later_listings_keeps_the_earliest_name_and_date(self):
        merged = rn.merge_listings([
            listing("05000168", "Wheeler, George and Addison, House (Boundary Increase)", "2020-12-28T00:00:00Z"),
            listing("05000168", "Wheeler, George and Addison, House (Additional Documentation)", "2005-03-15T00:00:00Z"),
        ])
        self.assertEqual(merged["05000168"]["name"], "Wheeler, George and Addison, House (Additional Documentation)")
        self.assertEqual(merged["05000168"]["listed"], "2005-03-15")

    def test_a_restricted_address_is_withheld_and_dates_are_iso(self):
        merged = rn.merge_listings([
            listing("00000418", "Arrowhead Casino Prehistoric Site", Restricted_Address="X",
                    NHL_Designated_Date="1964-07-04T00:00:00Z"),
            listing("00000419", "No Date", listed=None),
        ])
        self.assertEqual(merged["00000418"]["address"], "")
        self.assertEqual(merged["00000418"]["nhl"], "1964-07-04")
        self.assertEqual(merged["00000419"]["listed"], "")

    def test_a_name_in_parentheses_that_is_not_a_later_listing_stays(self):
        self.assertIsNone(rn.LISTING_SUFFIX.search("Ocean Parkway Station (Dual System BRT)"))
        self.assertIsNotNone(rn.LISTING_SUFFIX.search("Elmira Civic Historic District (Boundary Increase and Decrease)"))


class BuildRowsTest(unittest.TestCase):
    def test_prefers_a_point_then_the_individually_listed_one(self):
        chosen = rn.choose_feature([
            feature("1", "crdist_py", x=1),
            feature("1", "crbldg_pt", x=2, cr_id="B"),
            feature("1", "crbldg_pt", x=3, cr_id="C", contributing="Individually"),
        ])
        self.assertEqual(chosen.x, 3)

    def test_rows_take_the_chosen_position_and_list_the_missing(self):
        listings = rn.merge_listings([listing("83001697", "Ocean Parkway"), listing("00000418", "Hidden Site")])
        result = rn.build_rows(listings, [
            feature("83001697", "crstru_py", x=-73.97076519761, y=40.60933441249),
            feature("12345678", "crbldg_pt"),
        ])
        rows = result.rows
        self.assertEqual([r["nris"] for r in rows], ["83001697"])
        self.assertEqual(rows[0]["restype"], "Structure")
        self.assertEqual(rows[0]["position"], "polygon")
        self.assertEqual((rows[0]["x"], rows[0]["y"]), (-73.9707651976, 40.6093344125))
        self.assertEqual([m["nris"] for m in result.missing], ["00000418"])

    def test_a_position_outside_the_county_gives_way_to_one_inside(self):
        listings = rn.merge_listings([listing("100000812", "Bushwick Avenue Central Methodist Episcopal Church")])
        result = rn.build_rows(listings, [
            feature("100000812", "crbldg_pt", x=-85.9178989660, counties=[]),
            feature("100000812", "crbldg_py", x=-73.9178723363, counties=["Kings"]),
        ])
        self.assertEqual(result.rows[0]["x"], -73.9178723363)
        self.assertEqual(result.rows[0]["position"], "polygon")

    def test_positions_outside_the_county_are_left_out_unless_the_file_places_them(self):
        listings = rn.merge_listings([listing("100000812", "Bushwick Avenue Church"),
                                      listing("82001199", "Kreischer House", County="New York")])
        features = [feature("100000812", "crbldg_pt", x=-85.9, counties=[]),
                    feature("82001199", "crbldg_pt", x=-74.2378, counties=["Richmond"])]
        result = rn.build_rows(listings, features)
        self.assertEqual(result.rows, [])
        self.assertEqual([r["nris"] for r in result.rejected], ["100000812", "82001199"])

        positions = {"82001199": rn.Position("82001199", -74.2377847, 40.5325839, "Richmond", "NYS SHPO"),
                     "99999999": rn.Position("99999999", 0, 0, "", "no listing")}
        result = rn.build_rows(listings, features, positions)
        self.assertEqual([r["nris"] for r in result.rows], ["82001199"])
        self.assertEqual(result.rows[0]["position"], "manual")
        self.assertEqual(result.rows[0]["county"], "Richmond")
        self.assertEqual(result.rows[0]["restype"], "Building")
        self.assertEqual(result.unused, ["99999999"])

    def test_the_positions_file_reads_and_has_no_duplicates(self):
        positions = rn.read_positions()
        self.assertTrue(positions)
        for position in positions.values():
            self.assertTrue(-80 < position.x < -71.8 and 40.4 < position.y < 45.1, position)
            self.assertTrue(position.source, position)

    def test_a_duplicate_row_in_the_positions_file_stops(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "positions.csv"
            path.write_text("nris,name,x,y,county,source\n1,A,-74,41,,s\n1,A,-74,41,,s\n", encoding="utf-8")
            with self.assertRaises(SystemExit):
                rn.read_positions(path)

    def test_writes_and_reads_back_a_shapefile(self):
        rows = rn.build_rows(rn.merge_listings([listing("83001697", "Ocean Parkway")]),
                             [feature("83001697", "crstru_pt")]).rows
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "out" / "NRHP"
            rn.write_shapefile(path, rows)
            self.assertEqual(path.with_suffix(".cpg").read_text(), "UTF-8")
            self.assertIn("WGS_1984", path.with_suffix(".prj").read_text())
            back = rn.read_current(path)
        self.assertEqual(back[0]["nris"], "83001697")
        self.assertEqual(back[0]["listed"], "2002-03-12")
        self.assertEqual(back[0]["position"], "point")
        self.assertAlmostEqual(back[0]["x"], -73.9)

    def test_summary_counts_added_and_dropped(self):
        result = rn.Result([{"nris": "2", "position": "point", "restype": "Building", "listed": "2026-03-06"},
                            {"nris": "3", "position": "polygon", "restype": "District", "listed": ""}],
                           [], [], [], [])
        lines = rn.summary([{"nris": "1"}, {"nris": "2"}], result, "test")
        self.assertIn("rows: 2 -> 2 (added 1, dropped 1)", lines)
        self.assertIn("positions: 1 NPS points, 1 inside an NPS polygon, 0 from national-register-positions.csv", lines)
        self.assertIn("newest listing: 2026-03-06", lines)


class NewestEditionTest(unittest.TestCase):
    def test_follows_new_versions_to_the_geodatabase(self):
        profiles = {
            2210280: {"referenceId": 2210280, "newVersion": 2305746},
            2305746: {"referenceId": 2305746, "newVersion": 2319397},
            2319397: {"referenceId": 2319397, "newVersion": None,
                      "bibliography": {"issued": {"yyyymmdd": "2026-09-18"}},
                      "filesAndLinks": [{"url": "https://mapservices.nps.gov/"},
                                        {"fileId": 762962, "fileName": rn.GDB_FILE}]},
        }
        self.assertEqual(rn.newest_edition(fetch=profiles.__getitem__), (2319397, "2026-09-18", 762962))

    def test_an_edition_without_the_geodatabase_stops(self):
        with self.assertRaises(SystemExit):
            rn.newest_edition(fetch=lambda ref: {"referenceId": ref, "filesAndLinks": []})


if __name__ == "__main__":
    unittest.main()
