"""Runner failure paths with synthetic commands and a dedicated Azurite process."""
import os
from pathlib import Path
import signal
import socket
import subprocess
import sys
import tempfile
import time
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "scripts"))
import integration_ci as ci


class IntegrationTests(unittest.TestCase):
    def setUp(self):
        self.root = Path(self.enterContext(tempfile.TemporaryDirectory()))

    def test_occupied_port_leaves_listener_alive(self):
        with socket.socket() as listener:
            listener.bind((ci.IP, 0))
            listener.listen()
            with self.assertRaisesRegex(ci.Failure, "occupied"):
                ci.available(listener.getsockname()[1])
            with socket.create_connection(listener.getsockname(), timeout=1):
                listener.accept()[0].close()

    def test_failure_is_sanitised_and_zero_exit_requires_completion(self):
        for code, reason in [('raise AssertionError("PRIVATE")', "exit 1"),
                             ('print("PRIVATE")', "incomplete")]:
            with self.subTest(code=code), self.assertRaisesRegex(ci.Failure, reason) as caught:
                ci.step(self.root, "probe", [sys.executable, "-c", code], 5, marker="done")
            self.assertNotIn("PRIVATE", str(caught.exception))

    def test_native_failure_reports_only_known_source_locations(self):
        code = """print('    at stage (file:///PRIVATE/acceptance.live.mjs:39:12)')
print('  File "/PRIVATE/hosts.py", line 82, in PRIVATE')
print('  File "/PRIVATE/private.py", line 99, in PRIVATE')
raise AssertionError('PRIVATE')"""
        with self.assertRaises(ci.Failure) as caught:
            ci.step(self.root, "acceptance", [sys.executable, "-c", code], 5)
        self.assertEqual(str(caught.exception), "acceptance exit 1 (acceptance.live.mjs:39, hosts.py:82)")

    def test_timeout_reaps_child_and_allows_retry(self):
        path = self.root / "pid"
        code = f"import os,time; open({str(path)!r},'w').write(str(os.getpid())); time.sleep(30)"
        with self.assertRaisesRegex(ci.Failure, "timeout"):
            ci.step(self.root, "probe", [sys.executable, "-c", code], 2)
        with self.assertRaises(ProcessLookupError):
            os.kill(int(path.read_text()), 0)
        ci.step(self.root, "retry", [sys.executable, "-c", "print('done')"], 5, marker="done")

    def test_real_storage_failure_and_interrupt_release_resources(self):
        # Use real Azurite but replace only the test command in this child PATH.
        scratch = self.root / "scratch"
        scratch.mkdir()
        env = dict(os.environ, PATH=f"{self.root}:{os.environ['PATH']}", TMPDIR=str(scratch))
        command = [sys.executable, "-B", ci.__file__]
        probe = self.root / "dotnet"
        ready = self.root / "ready"
        for interrupt in (False, True):
            with self.subTest(interrupt=interrupt):
                ready.unlink(missing_ok=True)
                probe.write_text("#!/bin/sh\necho PRIVATE >&2\ntouch \"$(dirname \"$0\")/ready\"\n"
                                 + ("exec sleep 60\n" if interrupt else "exit 17\n"))
                probe.chmod(0o755)
                with subprocess.Popen(command, env=env, stdout=subprocess.PIPE,
                                      stderr=subprocess.STDOUT, text=True) as child:
                    try:
                        if interrupt:
                            deadline = time.monotonic() + 40
                            while not ready.exists() and child.poll() is None and time.monotonic() < deadline:
                                time.sleep(0.1)
                            self.assertTrue(ready.exists())
                            child.send_signal(signal.SIGINT)
                        output, _ = child.communicate(timeout=50)
                    finally:
                        if child.poll() is None:
                            child.terminate()
                            child.wait(timeout=45)
                self.assertEqual(child.returncode, 130 if interrupt else 1, output)
                self.assertIn("interrupted" if interrupt else "storage exit 17", output)
                self.assertNotIn("PRIVATE", output)
                self.assertNotIn("PASS", output)
                self.assertFalse(list(scratch.glob("aeih7b-*")))
                ci.available(10000)

    def test_missing_empty_and_skipped_reports_fail(self):
        for report in (None, '{"stats":{"expected":0}}',
                       '{"stats":{"expected":4,"skipped":1,"flaky":0,"unexpected":0}}'):
            if report:
                (self.root / "browser.json").write_text(report)
            with self.assertRaises(ci.Failure):
                ci.browser_count(self.root)
        with self.assertRaises(ci.Failure):
            ci.storage_count(self.root)


if __name__ == "__main__":
    unittest.main()
