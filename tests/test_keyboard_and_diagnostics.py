import unittest

from cmouse import config, diagnostics
from cmouse.ui.keyboard import KB_COMBOS, KB_LAYOUTS, accent_choices


class Accents(unittest.TestCase):
    def test_plain_character_comes_first(self):
        self.assertEqual(accent_choices("e", False)[0], "e")
        self.assertIn("é", accent_choices("e", False))

    def test_shift_gives_capitals(self):
        choices = accent_choices("e", True)
        self.assertEqual(choices[0], "E")
        self.assertIn("É", choices)

    def test_sharp_s_stays_lower_case(self):
        self.assertIn("ß", accent_choices("s", True))

    def test_keys_without_accents(self):
        self.assertIsNone(accent_choices("q", False))
        self.assertIsNone(accent_choices("7", True))


class Layouts(unittest.TestCase):
    def test_every_shortcut_key_has_a_combo(self):
        for layout in KB_LAYOUTS.values():
            for row in layout:
                for label, kind, units in row:
                    if kind == "combo":
                        self.assertIn(label, KB_COMBOS)

    def test_rows_fit_the_keyboard(self):
        # widths are in key units; the widest row allowed is 11.5 units plus gaps
        for name, layout in KB_LAYOUTS.items():
            for row in layout:
                units = sum(k[2] for k in row) + (len(row) - 1) * (6 / 54)
                self.assertLessEqual(units, 11.5 + 10.5 * 6 / 54 + 1e-6, f"{name}: {row}")


class Report(unittest.TestCase):
    def test_report_without_controller(self):
        text = diagnostics.report({"connected": False}, config.default_config(), {"Steam running": "no"})
        self.assertIn("Controller: not connected", text)
        self.assertIn("Steam running: no", text)
        self.assertIn(config.VERSION, text)

    def test_report_with_controller_and_no_app_names(self):
        cfg = config.default_config()
        cfg["app_profiles"] = [{"id": "1", "name": "Secret", "apps": ["private.exe"], "buttons": {}}]
        st = {"connected": True, "kind": "Pad", "profile": "xinput", "link": "usb", "battery": None,
              "rumble": True, "enabled": True, "auto_paused": False}
        text = diagnostics.report(st, cfg)
        self.assertIn("connection: usb", text)
        self.assertIn("Per-app profiles: 1", text)
        self.assertNotIn("private.exe", text)


if __name__ == "__main__":
    unittest.main()
