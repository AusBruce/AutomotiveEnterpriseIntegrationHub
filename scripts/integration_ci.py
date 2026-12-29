"""Run the real provider and browser gates serially on a local POSIX host."""
from contextlib import contextmanager, suppress
import fcntl
import json
import os
import re
from pathlib import Path
import signal
import socket
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
FRONTEND = ROOT / "frontend"
IP = "127.0.0.1"
PORTS = (10000, 5173, 4173)
cancelled = 0


class Failure(Exception):
    pass


def cancel(signum, frame):
    # Let startup finish registering the child before unwinding its context.
    global cancelled
    cancelled = signum


def check_cancelled():
    if cancelled:
        raise Failure("interrupted")


def available(port):
    with socket.socket() as probe:
        probe.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        try:
            probe.bind((IP, port))
        except OSError as error:
            raise Failure(f"port {port} occupied or unavailable") from error


@contextmanager
def process(root, name, args, cwd, **extra):
    env = {k: os.environ[k] for k in ("PATH", "HOME", "DOTNET_ROOT", "NUGET_PACKAGES")
           if k in os.environ}
    env.update(CI="true", TMPDIR=str(root), DOTNET_CLI_TELEMETRY_OPTOUT="1",
               MSBUILDDISABLENODEREUSE="1", **extra)
    check_cancelled()
    with (root / f"{name}.log").open("wb") as log:
        child = subprocess.Popen(args, cwd=cwd, env=env, stdin=subprocess.DEVNULL,
                                 stdout=log, stderr=subprocess.STDOUT, start_new_session=True)
        try:
            yield child
        finally:
            # npm can exit before its Python child closes detached provider groups.
            with suppress(ProcessLookupError):
                os.killpg(child.pid, signal.SIGTERM)
                deadline = time.monotonic() + 35
                with suppress(subprocess.TimeoutExpired):
                    child.wait(timeout=30)
                # Reap the leader before probing its group (macOS zombies).
                while time.monotonic() < deadline:
                    os.kill(-child.pid, 0)
                    time.sleep(0.1)
                os.killpg(child.pid, signal.SIGKILL)
            child.wait(timeout=5)


def failure_location(log):
    # Preserve actionable frames after cleanup without printing paths, values or raw logs.
    frames = re.findall(
        r'/(acceptance\.live\.mjs|acceptance_live\.py|acceptance\.py|hosts\.py|operations\.py)'
        r'(?::|", line )(\d{1,5})\b', log.read_text(errors="replace"))
    locations = list(dict.fromkeys(f"{file}:{line}" for file, line in frames))
    return " (" + ", ".join(locations[-6:]) + ")" if locations else ""


def step(root, name, args, timeout, cwd=ROOT, marker=None, **extra):
    print(f"Running {name}", flush=True)
    start = time.monotonic()
    with process(root, name, args, cwd, **extra) as child:
        while child.poll() is None:
            check_cancelled()
            if time.monotonic() - start >= timeout:
                raise Failure(f"{name} timeout after {timeout}s")
            time.sleep(0.2)
        if child.returncode:
            location = failure_location(root / f"{name}.log") if name in ("backend-1", "backend-2", "acceptance") else ""
            raise Failure(f"{name} exit {child.returncode}{location}")
    if marker and marker not in (root / f"{name}.log").read_text().splitlines():
        raise Failure(f"{name} incomplete")
    print(f"Completed {name} in {time.monotonic() - start:.1f}s", flush=True)


def storage_count(root):
    report = root / "storage.trx"
    if report.is_file():
        results = ET.parse(report).findall(".//{*}UnitTestResult")
        if len(results) >= 55 and all(r.get("outcome") == "Passed" for r in results):
            return len(results)
    raise Failure("missing, skipped or incomplete Azurite results")


def browser_count(root):
    report = root / "browser.json"
    if report.is_file():
        stats = json.loads(report.read_text()).get("stats", {})
        if stats.get("expected", 0) >= 4 and all(stats.get(k) == 0 for k in ("unexpected", "skipped", "flaky")):
            return stats["expected"]
    raise Failure("missing, skipped, flaky or incomplete Playwright results")


def storage(root):
    available(10000)
    args = ["azurite-blob", "--silent", "--disableTelemetry", "--location", str(root / "blob"),
            "--blobHost", IP, "--blobPort", "10000"]
    with process(root, "azurite", args, root) as child:
        deadline = time.monotonic() + 30
        while True:
            check_cancelled()
            if child.poll() is not None:
                raise Failure("Azurite exited before readiness")
            if time.monotonic() >= deadline:
                raise Failure("Azurite readiness timeout")
            # A listening socket alone could belong to another port contender.
            if b"successfully listens" in (root / "azurite.log").read_bytes():
                with socket.create_connection((IP, 10000), timeout=1):
                    break
            time.sleep(0.1)
        print("Owned Azurite ready", flush=True)
        step(root, "storage", ["dotnet", "test", "tests/AEIH.Azurite.Tests/AEIH.Azurite.Tests.csproj",
             "--logger", "trx;LogFileName=storage.trx", "--results-directory", str(root),
             "--disable-build-servers", "-m:1"], 360)
        if child.poll() is not None:
            raise Failure("Azurite exited during storage tests")
        print(f"Azurite passed {storage_count(root)} tests", flush=True)
    available(10000)


def suites(root):
    for port in PORTS:
        available(port)
    storage(root)
    # The disposable backend builds clear their package sources and need a populated cache.
    step(root, "solution", ["dotnet", "build", "AEIH.sln", "--disable-build-servers", "-m:1"], 360)
    for run in (1, 2):
        step(root, f"backend-{run}", ["python3", "-B", "tests/backend/acceptance.py"], 600,
             marker="TC-01..10 PASS including redaction and owned resource cleanup")
    step(root, "frontend-install", ["npm", "ci", "--ignore-scripts"], 240, FRONTEND)
    step(root, "frontend-build", ["npm", "run", "build"], 180, FRONTEND)
    step(root, "browser", ["npm", "run", "test:browser", "--", "--reporter=json",
         "--output", str(root / "playwright")], 240, FRONTEND,
         PLAYWRIGHT_JSON_OUTPUT_FILE=str(root / "browser.json"))
    print(f"Playwright passed {browser_count(root)} tests", flush=True)
    step(root, "inventory", ["npm", "run", "test:live"], 420, FRONTEND,
         marker="AEIH-011B real browser, providers, redaction and cleanup PASS")
    step(root, "suppliers", ["npm", "run", "test:suppliers"], 420, FRONTEND,
         marker="AEIH-011C browser, scope, persistence, redaction and cleanup PASS")
    step(root, "acceptance", ["npm", "run", "test:acceptance"], 420, FRONTEND,
         marker="AEIH-012 full-stack acceptance and cleanup PASS")
    for port in PORTS:
        available(port)


def main():
    start = time.monotonic()
    signal.signal(signal.SIGTERM, cancel)
    signal.signal(signal.SIGINT, cancel)
    try:
        with open(__file__) as lock, tempfile.TemporaryDirectory(prefix="aeih7b-") as folder:
            try:
                fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
            except BlockingIOError as error:
                raise Failure("integration runner already active") from error
            suites(Path(folder))
        check_cancelled()
    except Failure as error:
        print(f"FAIL {error}", file=sys.stderr)
        return 128 + cancelled if cancelled else 1
    except (OSError, subprocess.TimeoutExpired, ValueError, ET.ParseError) as error:
        print(f"FAIL setup, result or cleanup ({type(error).__name__})", file=sys.stderr)
        return 1
    finally:
        print(f"Integration elapsed {time.monotonic() - start:.1f}s", flush=True)
    print("PASS provider, backend x2, browser x4 and cleanup")
    return 0


if __name__ == "__main__":
    sys.exit(main())
