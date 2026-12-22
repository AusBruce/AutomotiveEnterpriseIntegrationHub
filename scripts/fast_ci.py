"""Run the service-free AEIH gates from a developer or Actions checkout."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
FRONTEND = ROOT / "frontend"


def main():
    print(f"Python {sys.version.split()[0]}", flush=True)
    pins = json.loads((FRONTEND / "package.json").read_text())["engines"]
    for tool in ("node", "npm"):
        try:
            actual = subprocess.check_output([tool, "--version"], cwd=FRONTEND, text=True).strip()
        except (OSError, subprocess.CalledProcessError):
            print(f"Could not run {tool} --version", file=sys.stderr)
            return 1
        print(f"{tool} {actual}", flush=True)
        if actual.removeprefix("v") != pins[tool]:
            print(f"Expected {tool} {pins[tool]} from frontend/package.json", file=sys.stderr)
            return 1

    with tempfile.TemporaryDirectory() as reports:
        steps = [
            (ROOT, ["dotnet", "--version"]),
            (ROOT, ["python3", "-B", "tests/ci/test_fast_ci.py"]),
            (ROOT, ["python3", "-B", "tests/ci/test_pre_push.py"]),
            (ROOT, ["python3", "-B", "tests/backend/test_contracts.py"]),
            (ROOT, ["dotnet", "build", "AEIH.sln", "--disable-build-servers", "-m:1"]),
            (ROOT, ["dotnet", "test", "AEIH.sln", "--no-build", "-m:1",
                    "--collect", "Code Coverage;Format=Cobertura",
                    "--results-directory", reports]),
            (FRONTEND, ["npm", "ci", "--ignore-scripts"]),
            (FRONTEND, ["npm", "run", "typecheck"]),
            (FRONTEND, ["npm", "test"]),
            (FRONTEND, ["npm", "run", "build"]),
        ]
        for cwd, args in steps:
            name = " ".join(args[:3])
            print(f"> {name}", flush=True)
            start = time.monotonic()
            try:
                subprocess.run(args, cwd=cwd, check=True)
            except subprocess.CalledProcessError as error:
                print(f"FAIL {name} (exit {error.returncode})", file=sys.stderr)
                return error.returncode
            except FileNotFoundError:
                print(f"Missing tool or working directory for {name}", file=sys.stderr)
                return 1
            print(f"PASS {name} ({time.monotonic() - start:.1f}s)", flush=True)

        for report in Path(reports).rglob("*.cobertura.xml"):
            coverage = ET.parse(report).getroot()
            print(f"Solution collector line coverage {float(coverage.attrib['line-rate']):.1%}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
