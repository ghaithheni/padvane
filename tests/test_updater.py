import io
import tempfile
import unittest
import zipfile
from pathlib import Path

from cmouse import updater


def make_zip(files, top="owner-controller-mouse-abc123"):
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w") as z:
        for name, data in files.items():
            z.writestr(f"{top}/{name}", data)
    return buf.getvalue()


GOOD = {"controller_mouse.py": "print('hi')\n", "cmouse/__init__.py": "VERSION = '9'\n",
        "cmouse/ui/app.py": "x = 1\n", "README.md": "# readme\n"}


class Versions(unittest.TestCase):
    def test_parse(self):
        self.assertEqual(updater.parse_version("v0.10.2-beta"), (0, 10, 2, 0, "beta"))
        self.assertEqual(updater.parse_version("1.0"), (1, 0, 0, 1, ""))
        self.assertIsNone(updater.parse_version("latest"))

    def test_ordering(self):
        order = ["0.9.0-beta", "0.9.1-beta", "0.10.0-beta", "0.10.0", "1.0.0-rc1", "1.0.0"]
        for older, newer in zip(order, order[1:]):
            self.assertTrue(updater.is_newer(newer, older), f"{newer} > {older}")
            self.assertFalse(updater.is_newer(older, newer))
        self.assertFalse(updater.is_newer("0.10.0-beta", "0.10.0-beta"))

    def test_pick_latest_skips_drafts_and_junk(self):
        releases = [
            {"tag_name": "v0.11.0-beta", "draft": True},
            {"tag_name": "v0.10.1-beta", "html_url": "u1", "zipball_url": "z1", "body": "notes"},
            {"tag_name": "v0.9.0-beta"},
            {"tag_name": "nightly"},
            "junk",
        ]
        latest = updater.pick_latest(releases)
        self.assertEqual(latest["version"], "0.10.1-beta")
        self.assertEqual(latest["zip"], "z1")
        self.assertIsNone(updater.pick_latest([]))
        self.assertIsNone(updater.pick_latest({"message": "Not Found"}))


class Extract(unittest.TestCase):
    def test_extracts_only_app_files(self):
        files = dict(GOOD, **{"tests/test_x.py": "x", ".github/workflows/ci.yml": "x", "notes.txt": "x"})
        with tempfile.TemporaryDirectory() as d:
            written = updater.extract_update(make_zip(files), d)
            self.assertEqual(written, sorted(GOOD))
            self.assertTrue((Path(d) / "cmouse" / "ui" / "app.py").exists())
            self.assertFalse((Path(d) / "notes.txt").exists())

    def test_rejects_broken_python(self):
        with tempfile.TemporaryDirectory() as d:
            with self.assertRaises(updater.UpdateError):
                updater.extract_update(make_zip(dict(GOOD, **{"cmouse/engine.py": "def broken(:\n"})), d)
            self.assertFalse((Path(d) / "controller_mouse.py").exists())   # nothing written

    def test_rejects_unrelated_archives(self):
        with tempfile.TemporaryDirectory() as d:
            with self.assertRaises(updater.UpdateError):
                updater.extract_update(make_zip({"setup.py": "x = 1\n"}), d)
            with self.assertRaises(updater.UpdateError):
                updater.extract_update(b"not a zip", d)

    def test_path_traversal_is_ignored(self):
        files = dict(GOOD, **{"cmouse/../../evil.py": "x = 1\n"})
        with tempfile.TemporaryDirectory() as d:
            updater.extract_update(make_zip(files), Path(d) / "app")
            self.assertFalse((Path(d) / "evil.py").exists())

    def test_non_https_refused(self):
        with self.assertRaises(updater.UpdateError):
            updater._get("http://example.com/file.zip")


if __name__ == "__main__":
    unittest.main()
