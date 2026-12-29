"""Exercise refusal, rollback and cancellation without needing cached releases."""
from pathlib import Path
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "scripts"))
import integration_ci as ci
import release_ci as release


class RolloutTests(unittest.TestCase):
    def run_case(self, outcomes, expected, order):
        events = []
        with patch.object(release, "activate", side_effect=outcomes) as activate:
            status = release.rollout("old", "new", "none", events)
        self.assertEqual(status, expected)
        self.assertEqual([c.args[0] for c in activate.call_args_list], order)

    def test_candidate_success(self):
        self.run_case([None, None], 0, ["old", "new"])

    def test_failed_candidate_cannot_become_green(self):
        self.run_case([None, ci.Failure("smoke"), None], 2, ["old", "new", "old"])

    def test_failed_rollback_is_distinct(self):
        self.run_case([None, ci.Failure("startup"), ci.Failure("restore")], 3,
                      ["old", "new", "old"])

    def test_no_activation_after_bad_baseline(self):
        with self.assertRaises(ci.Failure):
            self.run_case([ci.Failure("baseline")], 0, [])

    def test_interruption_stops_rollout(self):
        with patch.object(ci, "cancelled", 15), self.assertRaises(ci.Failure):
            self.run_case([None, ci.Failure("cancel")], 0, [])


if __name__ == "__main__":
    unittest.main()
