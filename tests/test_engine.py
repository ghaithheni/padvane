import queue
import unittest

from cmouse import config
from cmouse.engine import Engine, stick
from cmouse.pads import RUMBLE_PATTERNS


class FakePad:
    profile = "xinput"
    kind = "Test pad"
    can_rumble = True
    trig = (0.0, 0.0)

    def __init__(self):
        self.motors = []

    def set_motors(self, low, high):
        self.motors.append((round(low, 3), round(high, 3)))


def make_engine():
    e = Engine(config.default_config(), queue.Queue())
    e.pad = FakePad()
    return e


class Debounce(unittest.TestCase):
    def feed(self, e, frames):
        return ["".join(sorted(e._debounce(frozenset(f)))) or "-" for f in frames]

    def test_single_read_glitch_is_ignored(self):
        e = make_engine()
        self.assertEqual(self.feed(e, [set(), {"A"}, set(), set()]), ["-", "-", "-", "-"])

    def test_real_press_and_release_pass_after_two_reads(self):
        e = make_engine()
        out = self.feed(e, [{"A"}, {"A"}, {"A"}, set(), set()])
        self.assertEqual(out, ["-", "A", "A", "A", "-"])

    def test_release_bounce_does_not_double_click(self):
        e = make_engine()
        out = self.feed(e, [{"A"}, {"A"}, set(), {"A"}, set(), set()])
        self.assertEqual(out.count("-"), 2)       # stays pressed through the bounce
        self.assertEqual(out[-1], "-")


class StickGuard(unittest.TestCase):
    def test_press_while_pushed_to_edge_is_ignored_until_released(self):
        e = make_engine()
        e.prev = frozenset()
        self.assertEqual(e._stick_guard(frozenset({"LS"}), 1.0, 0.0, 0, 0), frozenset())
        e.prev = frozenset({"LS"})
        self.assertEqual(e._stick_guard(frozenset({"LS"}), 0.1, 0.0, 0, 0), frozenset())   # still held
        e._stick_guard(frozenset(), 0, 0, 0, 0)                                             # released
        e.prev = frozenset()
        self.assertEqual(e._stick_guard(frozenset({"LS"}), 0.1, 0.0, 0, 0), frozenset({"LS"}))

    def test_other_buttons_untouched(self):
        e = make_engine()
        e.prev = frozenset()
        self.assertEqual(e._stick_guard(frozenset({"A", "RS"}), 1.0, 0, 0.2, 0), frozenset({"A", "RS"}))


class Vibration(unittest.TestCase):
    def test_strength_scales_the_pattern(self):
        e = make_engine()
        e.cfg["rumble_strength"] = 50
        e.buzz("click", "clicks")
        low, high, _ = RUMBLE_PATTERNS["click"][0]
        self.assertEqual(e.pad.motors[-1], (round(low * 0.5, 3), round(high * 0.5, 3)))

    def test_categories_and_master_switch(self):
        e = make_engine()
        e.cfg["rumble_clicks"] = False
        e.buzz("click", "clicks")
        self.assertEqual(e.pad.motors, [])
        e.cfg["rumble_clicks"] = True
        e.cfg["rumble"] = False
        e.buzz("click", "clicks")
        self.assertEqual(e.pad.motors, [])
        e.buzz("test", force=True)       # the test button ignores the switches
        self.assertTrue(e.pad.motors)

    def test_tick_does_not_cut_a_status_pattern(self):
        e = make_engine()
        e.buzz("connect", "modes")
        steps = len(e.rq)
        e.buzz("tick", "nav")
        self.assertEqual(len(e.rq), steps)

    def test_pattern_ends_with_motors_off(self):
        e = make_engine()
        e.buzz("tick", "nav")
        e._rumble_frame(e.rq[-1][0] + 1)
        self.assertEqual(e.pad.motors[-1], (0.0, 0.0))


class Stick(unittest.TestCase):
    def test_deadzone(self):
        self.assertEqual(stick(0.1, 0.05, 0.18, 2.0), (0.0, 0.0))

    def test_full_tilt_is_one(self):
        x, y = stick(1.0, 0.0, 0.18, 2.0)
        self.assertAlmostEqual(x, 1.0)
        self.assertEqual(y, 0.0)

    def test_curve_makes_small_tilts_gentler(self):
        soft, _ = stick(0.5, 0.0, 0.1, 2.0)
        linear, _ = stick(0.5, 0.0, 0.1, 1.0)
        self.assertLess(soft, linear)


if __name__ == "__main__":
    unittest.main()
