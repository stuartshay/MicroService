"""Unit tests for fetch-cemetery-sections.py (no network). Needs pyshp."""

import importlib.util
import sys
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parent / "fetch-cemetery-sections.py"


def load():
    spec = importlib.util.spec_from_file_location("fetch_cemetery_sections", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    sys.modules["fetch_cemetery_sections"] = module
    spec.loader.exec_module(module)
    return module


fcs = load()


def square(west, south, size=0.001):
    """A counterclockwise square, as GeoJSON writes outer rings."""
    ring = [[west, south], [west + size, south], [west + size, south + size], [west, south + size], [west, south]]
    return {"type": "Polygon", "coordinates": [ring]}


def collection(*sections):
    return {
        "type": "FeatureCollection",
        "features": [
            {"type": "Feature", "properties": {"section": s}, "geometry": square(-74.0 + i * 0.002, 40.65)}
            for i, s in enumerate(sections)
        ],
    }


class OrderTest(unittest.TestCase):
    def test_numbers_then_letters_and_names(self):
        names = ["N", "10", "197A", "2", "ROSEWOOD", "197", "A", "198"]
        self.assertEqual(sorted(names, key=fcs.section_order), ["2", "10", "197", "197A", "198", "A", "N", "ROSEWOOD"])

    def test_titles(self):
        self.assertEqual(fcs.title("35"), "Section 35")
        self.assertEqual(fcs.title("197A"), "Section 197A")
        self.assertEqual(fcs.title("N"), "Section N")
        self.assertEqual(fcs.title("ARBOR"), "Arbor Section")


class SectionsTest(unittest.TestCase):
    def test_sorted_and_trimmed(self):
        rows = fcs.sections(collection(" 10", "n", "2"))
        self.assertEqual([s for s, _ in rows], ["2", "10", "N"])

    def test_rejects_blank_repeated_and_points(self):
        with self.assertRaisesRegex(ValueError, "no sections"):
            fcs.sections({"type": "FeatureCollection", "features": []})
        blank = collection("")
        with self.assertRaisesRegex(ValueError, "no number"):
            fcs.sections(blank)
        repeated = collection("5", "5")
        with self.assertRaisesRegex(ValueError, "repeated: 5"):
            fcs.sections(repeated)
        point = collection("7")
        point["features"][0]["geometry"] = {"type": "Point", "coordinates": [-74.0, 40.65]}
        with self.assertRaisesRegex(ValueError, "not a polygon"):
            fcs.sections(point)


class WriteTest(unittest.TestCase):
    def test_writes_the_shapefile_and_reports_changes(self):
        import shapefile

        with tempfile.TemporaryDirectory() as folder:
            original = fcs.TARGET
            fcs.TARGET = Path(folder) / "a" / "b" / "WGS84" / "Cemetery_Sections"
            try:
                first = fcs.run(check=False, fetch=lambda: collection("35", "N"))
                self.assertIn("0 -> 2", first)
                reader = shapefile.Reader(str(fcs.TARGET), encoding="utf-8")
                records = [tuple(r) for r in reader.records()]
                shape = reader.shape(0)
                reader.close()
                self.assertEqual(records, [("35", "Section 35", "Green-Wood Cemetery"), ("N", "Section N", "Green-Wood Cemetery")])
                self.assertEqual(shape.shapeType, shapefile.POLYGON)
                self.assertEqual(fcs.TARGET.with_suffix(".cpg").read_text(), "UTF-8")
                self.assertIn("WGS_1984", fcs.TARGET.with_suffix(".prj").read_text())

                check = fcs.run(check=True, fetch=lambda: collection("35", "36"))
                self.assertIn("2 -> 2", check)
                self.assertIn("added: 36", check)
                self.assertIn("dropped: N", check)
                self.assertNotIn("wrote", check)
            finally:
                fcs.TARGET = original


if __name__ == "__main__":
    unittest.main()
