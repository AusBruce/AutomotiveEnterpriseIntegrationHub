"""TC-09. Prove each independent mutation trips the same gate used on candidates."""
import copy
import unittest

import contracts


class OpenApiTests(unittest.TestCase):
    def test_candidates(self):
        for name in contracts.NAMES:
            contracts.compare(name, contracts.candidate(name))

    def test_breaks(self):
        for name in contracts.NAMES:
            original = contracts.approved(name)
            post = next(path for path, ops in original["paths"].items() if "post" in ops)
            schema = "Summary" if name == "aeih" else "Receipt"
            for change in ("operation", "input", "schema", "security"):
                with self.subTest(host=name, change=change):
                    broken = copy.deepcopy(original)
                    if change == "operation":
                        del broken["paths"][post]["post"]
                    elif change == "input":
                        broken["paths"][post]["post"].setdefault("parameters", []).append(
                            {"in": "header", "name": "New", "required": True, "schema": {"type": "string"}})
                    elif change == "schema":
                        broken["components"]["schemas"][schema]["properties"]["syncId"] = {"type": "integer"}
                    else:
                        broken["security"] = []
                    with self.assertRaises(contracts.Drift) as diff:
                        contracts.compare(name, broken)
                    print("TC-09 detected", name, change, diff.exception)


if __name__ == "__main__":
    unittest.main()
