"""Local artifact gates, including attacks on the archive rather than only its hash."""
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZipFile, ZipInfo

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "scripts"))
import release_bundle as bundle
import integration_ci as ci


class BundleTests(unittest.TestCase):
    def setUp(self):
        self.root = Path(self.enterContext(tempfile.TemporaryDirectory()))

    def test_reject_unapproved_files_and_secrets(self):
        for path in ("local.settings.json", "erp.db", "tests/foo.dll", "payload.json",
                     "Unexpected.dll", "appsettings.Development.example.json"):
            with self.subTest(path=path), self.assertRaises(bundle.Invalid):
                bundle.validate("erp", path, b"{}")
        for value in ('{"Token":"not-empty"}', '-----BEGIN PRIVATE KEY-----',
                      'AccountKey=' + 'A' * 64, 'Bearer eyJab.c.d', 'BRK-001'):
            with self.subTest(value=value), self.assertRaises(bundle.Invalid):
                bundle.validate("erp", "appsettings.json", value.encode())

    def test_library_constants_are_distinct_from_payloads(self):
        name = "runtimes/osx-arm64/native/libe_sqlite3.dylib"
        bundle.validate("erp", name, b"library constant SQLite format 3\x00")
        with self.assertRaises(bundle.Invalid):
            bundle.validate("erp", name, b"SQLite format 3\x00data")
        schema = (bundle.ROOT / "docs/openapi/mock-erp-v1.json").read_bytes()
        bundle.validate("erp", "AEIH.MockErp.Api.dll", b"assembly" + schema)
        with self.assertRaises(bundle.Invalid):
            bundle.validate("erp", "AEIH.MockErp.Api.dll", schema + b"BRK-001")

    def test_reject_unsafe_paths_links_and_duplicate_entries(self):
        for name in ("../escape", "/tmp/escape", "assets/../bad.js", "a\\b", "index.html"):
            with self.subTest(name=name), self.assertRaises(bundle.Invalid):
                info = ZipInfo(name)
                if name == "index.html":
                    info.external_attr = 0o120777 << 16
                bundle.member(info, set())
        with self.assertRaises(bundle.Invalid):
            bundle.member(ZipInfo("index.html"), {"index.html"})

    def test_corrupt_archive_rejected_before_install(self):
        archive = self.root / "frontend.zip"
        with ZipFile(archive, "w") as z:
            z.writestr("index.html", b"original")
        digest = bundle.sha(archive.read_bytes())
        with ZipFile(archive, "w") as z:
            z.writestr("index.html", b"modified")
        with self.assertRaises(bundle.Invalid):
            bundle.inspect_zip(archive, "frontend", digest, self.root / "install")
        self.assertFalse((self.root / "install").exists())

    def test_mismatched_manifest_revision_rejected(self):
        raw = json.dumps({"commit": "b" * 40}).encode()
        (self.root / "manifest.json").write_bytes(raw)
        with self.assertRaisesRegex(bundle.Invalid, "revision"):
            bundle.verify(self.root, "a" * 40, bundle.sha(raw))
        with self.assertRaisesRegex(bundle.Invalid, "checksum"):
            bundle.verify(self.root, "b" * 40, "0" * 64)

    def test_binary_secret_and_nested_settings_are_refused(self):
        with self.assertRaises(bundle.Invalid):
            bundle.validate("functions", "AEIH_Functions.dll", "Bearer eyJexample".encode("utf-16-le"))
        with self.assertRaises(bundle.Invalid):
            bundle.validate("erp", "appsettings.json", b'{"ConnectionStrings":{"Default":"private"}}')

    @patch.object(bundle, "step")
    def test_missing_fast_gate_evidence_fails_closed(self, step):
        log = self.root / "fast_ci.log"
        log.write_text("PASS npm test (4.2s)\n")
        with self.assertRaisesRegex(bundle.Invalid, "incomplete"):
            bundle.gate(self.root, self.root, "fast_ci", 1)
        log.write_text("PASS npm run build (3.2s)\n")
        bundle.gate(self.root, self.root, "fast_ci", 1)

    @patch.object(bundle, "step")
    def test_full_stack_gate_preserves_previous_baseline(self, step):
        log = self.root / "integration_ci.log"
        log.write_text("PASS provider, backend x2, browser x3 and cleanup\n")
        bundle.gate(self.root, self.root, "integration_ci", 1)
        journey = self.root / "frontend/tests/acceptance_live.py"
        journey.parent.mkdir(parents=True)
        journey.touch()
        with self.assertRaisesRegex(bundle.Invalid, "incomplete"):
            bundle.gate(self.root, self.root, "integration_ci", 1)
        log.write_text("PASS provider, backend x2, browser x4 and cleanup\n")
        bundle.gate(self.root, self.root, "integration_ci", 1)

    @patch.object(bundle, "step", side_effect=ci.Failure("failed"))
    def test_failed_stage_report_omits_raw_output(self, step):
        (self.root / "integration_ci.log").write_text("Running inventory\nFAIL secret marker\n")
        with self.assertRaisesRegex(bundle.Invalid, "integration_ci.*inventory$"):
            bundle.gate(self.root, self.root, "integration_ci", 1)


if __name__ == "__main__":
    unittest.main()
