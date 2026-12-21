"""Real Git transport against disposable repositories with a tiny CI fixture."""
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]


class PrePushTests(unittest.TestCase):
    def setUp(self):
        tmp = self.enterContext(tempfile.TemporaryDirectory())
        self.repo = Path(tmp) / "source with spaces"
        self.repo.mkdir()
        self.log = Path(tmp) / "runs"
        self.env = {k: v for k, v in os.environ.items()
                    if not k.startswith(("GIT_", "AEIH_PRE_PUSH"))}
        self.env.update(GIT_CONFIG_NOSYSTEM="1", GIT_CONFIG_GLOBAL=os.devnull,
                        PROBE=str(self.log))
        self.git("init", "-q", "--template=", "-b", "candidate")
        self.git("config", "user.name", "CI Fixture")
        self.git("config", "user.email", "fixture@example.invalid")
        self.git("init", "-q", "--template=", "--bare", "../remote")
        self.git("remote", "add", "local", "../remote")
        for path in (".githooks/pre-push", "scripts/install_hooks.py"):
            dest = self.repo / path
            dest.parent.mkdir(exist_ok=True)
            shutil.copy2(ROOT / path, dest)
        (self.repo / "scripts/fast_ci.py").write_text("""
import os, subprocess
from pathlib import Path
with open(os.environ["PROBE"], "a") as probe:
    print(subprocess.check_output(["git", "rev-parse", "HEAD"], text=True).strip(), file=probe)
raise SystemExit(int(Path("status").read_text()))
""")
        self.status = self.repo / "status"
        self.good = self.commit("0")

    def command(self, *args, success=True):
        result = subprocess.run(args, cwd=self.repo, env=self.env, text=True,
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=30)
        self.assertEqual(result.returncode == 0, success, result.stdout)
        return result.stdout.strip()

    def git(self, *args, **kwargs):
        return self.command("git", *args, **kwargs)

    def install(self, **kwargs):
        return self.command(sys.executable, "-B", "scripts/install_hooks.py", **kwargs)

    def commit(self, status):
        self.status.write_text(status)
        self.git("add", ".")
        self.git("commit", "-qm", "synthetic")
        return self.git("rev-parse", "HEAD")

    def test_reinstall_and_push_dirty_checkout_then_reject_masked_failure(self):
        self.install()
        self.install()
        self.assertEqual(self.git("config", "--local", "--get-all", "core.hooksPath"), ".githooks")
        self.status.write_text("9")
        self.git("push", "local", "candidate")
        self.assertEqual(self.status.read_text(), "9")
        bad = self.commit("17")
        self.status.write_text("0")
        self.git("add", "status")
        before = self.git("status", "--porcelain")
        output = self.git("push", "local", "candidate", success=False)
        self.assertIn("exit 17", output)
        self.assertEqual(self.git("status", "--porcelain"), before)
        self.assertEqual(self.git("ls-remote", "local", "candidate").split()[0], self.good)
        fixed = self.commit("0")
        self.git("push", "local", "candidate")
        self.assertEqual(self.log.read_text().splitlines(), [self.good, bad, fixed])

    def test_multiple_tips_annotated_tag_and_deletion(self):
        self.install()
        self.git("tag", "-a", "also", "-m", "same")
        self.git("push", "local", "candidate", "also")
        self.assertEqual(self.log.read_text().splitlines(), [self.good])
        bad = self.commit("3")
        self.git("branch", "broken")
        fixed = self.commit("0")
        self.git("push", "local", "candidate", "broken", ":refs/tags/also", success=False)
        self.assertIn(bad, self.log.read_text())
        self.assertNotIn(fixed, self.git("ls-remote", "local"))
        self.assertEqual(self.git("ls-remote", "local", "candidate").split()[0], self.good)
        self.assertTrue(self.git("ls-remote", "local", "also"))
        previous = self.log.read_text()
        self.git("push", "local", ":refs/tags/also")
        self.assertEqual(self.log.read_text(), previous)
        self.assertFalse(self.git("ls-remote", "local", "also"))

    def test_refuse_config_conflict_and_existing_hooks(self):
        self.git("config", "core.hooksPath", "custom")
        self.assertIn("core.hooksPath", self.install(success=False))
        self.assertEqual(self.git("config", "core.hooksPath"), "custom")
        self.git("config", "--unset", "core.hooksPath")
        original = self.repo / ".git/hooks/pre-commit"
        original.parent.mkdir(exist_ok=True)
        original.write_text("#!/bin/sh\nexit 0\n")
        original.chmod(0o755)
        self.assertIn("pre-commit", self.install(success=False))
        self.assertTrue(original.exists())
        self.git("config", "--get", "core.hooksPath", success=False)

    def test_global_hooks_path_is_preserved(self):
        config = self.repo.parent / "global"
        self.env["GIT_CONFIG_GLOBAL"] = str(config)
        config.write_text("[core]\n    hooksPath = external\n")
        self.assertIn("core.hooksPath", self.install(success=False))
        self.assertEqual(self.git("config", "core.hooksPath"), "external")
        self.git("config", "--local", "--get", "core.hooksPath", success=False)

    def test_recursive_push_is_rejected(self):
        self.install()
        self.env["AEIH_PRE_PUSH"] = "1"
        self.assertIn("recursive", self.git("push", "local", "candidate", success=False))
        self.assertFalse(self.log.exists())


if __name__ == "__main__":
    unittest.main()
