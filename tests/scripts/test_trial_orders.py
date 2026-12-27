import pathlib
import sys
import unittest

sys.dont_write_bytecode = True
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import trial_orders


class TrialOrderTests(unittest.TestCase):
    def test_cheapest_comes_first(self):
        self.assertEqual([1, 2], [o["price"] for o in trial_orders.cheapest([{"price": 2}, {"price": 1}])])


if __name__ == "__main__":
    unittest.main()
