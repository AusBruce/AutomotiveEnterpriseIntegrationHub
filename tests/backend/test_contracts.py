"""TC-09. Prove each independent mutation trips the same gate used on candidates."""
import copy
import hashlib
import json
import unittest

import contracts


class OpenApiTests(unittest.TestCase):
    def test_operations_candidate(self):
        # Independent review pin. Never regenerate from a test run.
        doc = contracts.candidate("operations")
        self.assertEqual(len(doc["paths"]), 9)
        self.assertEqual(doc["security"], [{"bearer": []}])
        self.assertTrue(all(path.startswith("/api/v1/operations/") for path in doc["paths"]))
        for schema in ("Receipt", "InventoryItem", "Error"):
            self.assertEqual(doc["components"]["schemas"][schema],
                             contracts.approved("mock-erp")["components"]["schemas"][schema])
        self.assertEqual(hashlib.sha256(json.dumps(doc, sort_keys=True).encode()).hexdigest(),
                         "269fa2409e5c54edb3248f7c77894774fcc75461022fb44fa8e94f10525fc476")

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
