import unittest

from cmouse import config
from cmouse.actions import DEFAULT_MAPPINGS, DEFAULT_RADIAL


class MergeConfig(unittest.TestCase):
    def test_defaults_when_empty(self):
        cfg = config.merge_config({})
        self.assertEqual(cfg["speed"], config.DEFAULTS["speed"])
        self.assertEqual(cfg["radial_items"], DEFAULT_RADIAL)

    def test_wrong_types_are_ignored(self):
        cfg = config.merge_config({"speed": "fast", "rumble": "yes", "theme": 3, "unknown_key": 1})
        self.assertEqual(cfg["speed"], config.DEFAULTS["speed"])
        self.assertEqual(cfg["rumble"], config.DEFAULTS["rumble"])
        self.assertEqual(cfg["theme"], config.DEFAULTS["theme"])
        self.assertNotIn("unknown_key", cfg)

    def test_int_accepted_for_float_setting(self):
        self.assertEqual(config.merge_config({"curve": 3})["curve"], 3)

    def test_broken_quick_menu_is_reset(self):
        self.assertEqual(config.merge_config({"radial_items": ["nope"] * 8})["radial_items"], DEFAULT_RADIAL)
        self.assertEqual(config.merge_config({"radial_items": ["copy"]})["radial_items"], DEFAULT_RADIAL)

    def test_old_on_screen_keyboard_slot_is_upgraded(self):
        items = ["osk"] + DEFAULT_RADIAL[1:]
        cfg = config.merge_config({"radial_items": items, "kb_v1": False})
        self.assertEqual(cfg["radial_items"][0], "keyboard")


class Cleaning(unittest.TestCase):
    def test_clean_buttons_keeps_known_actions_only(self):
        out = config.clean_buttons({"xinput": {"A": "copy", "B": "self_destruct"}, "ps5": {"X": "copy"}})
        self.assertEqual(out, {"generic": {}, "xinput": {"A": "copy"}})

    def test_clean_buttons_handles_garbage(self):
        self.assertEqual(config.clean_buttons(None), {"generic": {}, "xinput": {}})
        self.assertEqual(config.clean_buttons([1, 2]), {"generic": {}, "xinput": {}})

    def test_clean_app_profiles(self):
        out = config.clean_app_profiles([
            {"id": "a", "name": " Browser ", "apps": ["Chrome.EXE", "", 5], "buttons": {"xinput": {"Y": "new_tab"}}},
            {"id": "a", "name": "Second", "apps": []},     # duplicate id gets a new one
            {"name": ""},                                   # no name: dropped
            "junk",
        ])
        self.assertEqual(len(out), 2)
        self.assertEqual(out[0]["name"], "Browser")
        self.assertEqual(out[0]["apps"], ["chrome.exe"])
        self.assertEqual(out[0]["buttons"]["xinput"], {"Y": "new_tab"})
        self.assertNotEqual(out[0]["id"], out[1]["id"])


class Mapping(unittest.TestCase):
    def test_layers(self):
        cfg = config.default_config()
        cfg["profiles"]["xinput"]["B"] = "copy"
        cfg["app_profiles"] = [{"id": "p1", "name": "Video", "apps": ["vlc.exe"],
                                "buttons": {"xinput": {"Y": "play_pause"}, "generic": {}}}]
        base = config.get_mapping(cfg, "xinput")
        self.assertEqual(base["A"], DEFAULT_MAPPINGS["xinput"]["A"])
        self.assertEqual(base["B"], "copy")
        app = config.get_mapping(cfg, "xinput", "p1")
        self.assertEqual(app["Y"], "play_pause")
        self.assertEqual(app["B"], "copy")          # inherited from the Default layout
        self.assertEqual(config.get_mapping(cfg, "xinput", "missing")["Y"], base["Y"])


class ProfileFiles(unittest.TestCase):
    def setUp(self):
        self.cfg = config.default_config()
        self.profile = {"id": "x1", "name": "Browser", "apps": ["chrome.exe"],
                        "buttons": {"xinput": {"Y": "new_tab"}, "generic": {}}}

    def test_profile_round_trip(self):
        kind, p = config.parse_file(config.file_payload("profile", self.cfg, self.profile))
        self.assertEqual(kind, "profile")
        self.assertEqual(p["name"], "Browser")
        self.assertEqual(p["buttons"]["xinput"], {"Y": "new_tab"})
        self.assertNotEqual(p["id"], "x1")         # imported copies get their own id

    def test_default_round_trip(self):
        self.cfg["profiles"]["xinput"]["A"] = "copy"
        kind, body = config.parse_file(config.file_payload("default", self.cfg))
        self.assertEqual(kind, "default")
        self.assertEqual(body["profiles"]["xinput"], {"A": "copy"})
        self.assertEqual(body["radial_items"], DEFAULT_RADIAL)

    def test_backup_round_trip_skips_window_state(self):
        self.cfg["speed"] = 33
        self.cfg["geometry"] = "900x700+1+1"
        payload = config.file_payload("backup", self.cfg)
        self.assertNotIn("geometry", payload["data"])
        kind, body = config.parse_file(payload)
        self.assertEqual(kind, "backup")
        self.assertEqual(body["speed"], 33)

    def test_reads_files_from_before_the_rename(self):
        payload = config.file_payload("default", config.merge_config({}))
        payload["app"] = "Controller Mouse"
        self.assertEqual(config.parse_file(payload)[0], "default")

    def test_rejects_foreign_files(self):
        for bad in (None, [], {"app": "Other"}, {"app": "Padvane", "data": 1},
                    {"app": "Padvane", "type": "weird", "data": {}}):
            with self.assertRaises(ValueError):
                config.parse_file(bad)

    def test_unique_name(self):
        self.assertEqual(config.unique_name("Browser", {"Browser", "Browser 2"}), "Browser 3")
        self.assertEqual(config.unique_name("Games", {"Browser"}), "Games")


if __name__ == "__main__":
    unittest.main()
