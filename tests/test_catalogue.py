import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from check import validate, inventory, archive_names, module, ROOT


class Catalogue(unittest.TestCase):
    def setUp(self):
        self.table = (ROOT / f"src/{module}.Core/Words.tsv").read_text("utf-8")

    def test_all_rows(self):
        self.assertGreater(len(validate(self.table)), 10)

    def test_missing_region(self):
        with self.assertRaises(ValueError):
            validate(self.table.replace("pt_BR", "pt_PT", 1))

    def test_duplicate_line(self):
        with self.assertRaises(ValueError):
            validate(self.table.rstrip() + "\n" + self.table.splitlines()[-1])

    def test_unknown_placeholder(self):
        with self.assertRaises(ValueError):
            validate(self.table.replace("{0}", "{99}", 1))

    def test_missing_value(self):
        with self.assertRaises(ValueError):
            validate(self.table.replace("title\t", "title\t\t", 1))

    def test_missing_row(self):
        with self.assertRaises(ValueError):
            validate("\n".join(r for r in self.table.splitlines() if not r.startswith("close\t")))

    def test_extra_source(self):
        with TemporaryDirectory() as temp:
            root = Path(temp)
            (root / "Unexpected.dll").write_bytes(b"sample")
            with self.assertRaises(ValueError):
                inventory(root, set())

    def test_zip_outside_root(self):
        with TemporaryDirectory() as temp:
            path = Path(temp) / "test.zip"
            with ZipFile(path, "w") as z:
                z.writestr("../escape.txt", b"sample")
            with ZipFile(path) as z:
                with self.assertRaises(ValueError):
                    archive_names(z, {"escape.txt"})


if __name__ == "__main__":
    unittest.main()
