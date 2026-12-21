"""Exercise the entry point without installing packages or starting services."""
from contextlib import redirect_stderr, redirect_stdout
from io import StringIO
import json
from pathlib import Path
import subprocess
import sys
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "scripts"))
import fast_ci


class FastCiTests(unittest.TestCase):
    def setUp(self):
        self.errors = self.enterContext(redirect_stderr(StringIO()))
        self.enterContext(redirect_stdout(StringIO()))
        self.versions = json.loads((ROOT / "frontend/package.json").read_text())["engines"]
        self.enterContext(patch("fast_ci.subprocess.check_output",
                                side_effect=lambda args, **kw: self.versions[args[0]]))

    def test_wrong_node_or_npm_stops_before_restore(self):
        for tool in ("node", "npm"):
            with self.subTest(tool=tool), patch.dict(self.versions, {tool: "0.0.0"}):
                with patch("fast_ci.subprocess.run") as execute:
                    self.assertNotEqual(fast_ci.main(), 0)
                execute.assert_not_called()
                self.assertIn(tool, self.errors.getvalue())

    def test_failed_step_stops_pipeline_and_preserves_status(self):
        for command in ("test_pre_push.py", "test_contracts.py", "build AEIH.sln", "test AEIH.sln",
                        "ci --ignore-scripts", "run typecheck", "npm test", "run build"):
            with self.subTest(command=command):
                calls = []

                def execute(args, *, cwd, **kwargs):
                    calls.append(" ".join(args))
                    if command in calls[-1]:
                        raise subprocess.CalledProcessError(17, args)

                with patch("fast_ci.subprocess.run", side_effect=execute):
                    self.assertEqual(fast_ci.main(), 17)
                self.assertIn(command, calls[-1])

    def test_solution_uses_isolated_single_node_build(self):
        with patch("fast_ci.subprocess.run") as execute:
            fast_ci.main()
        build = next(call.args[0] for call in execute.call_args_list
                     if call.args[0][:2] == ["dotnet", "build"])
        tests = next(call.args[0] for call in execute.call_args_list
                     if call.args[0][:2] == ["dotnet", "test"])
        self.assertIn("-m:1", build)
        self.assertIn("--disable-build-servers", build)
        self.assertIn("--no-build", tests)
        self.assertIn("-m:1", tests)

    def test_frontend_runs_in_locked_workspace(self):
        with patch("fast_ci.subprocess.run") as execute:
            self.assertEqual(fast_ci.main(), 0)
        frontend = [(call.args[0], call.kwargs["cwd"]) for call in execute.call_args_list
                    if call.args[0][0] == "npm" and "--version" not in call.args[0]]
        self.assertEqual(frontend, [
            (["npm", "ci", "--ignore-scripts"], ROOT / "frontend"),
            (["npm", "run", "typecheck"], ROOT / "frontend"),
            (["npm", "test"], ROOT / "frontend"),
            (["npm", "run", "build"], ROOT / "frontend"),
        ])


if __name__ == "__main__":
    unittest.main()
