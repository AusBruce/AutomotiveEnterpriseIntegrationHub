"""Private, local release rehearsal. No deployment target or credentials accepted."""
import argparse
from dataclasses import dataclass
import json
from pathlib import Path
import shutil
import signal
import subprocess
import sys
import tempfile
import time
from uuid import uuid4
from zipfile import BadZipFile

import integration_ci as ci
import release_bundle as bundle

BASELINE = "4689ff8bee750a37302e805a98062a146db018c3"  # merged #43
ERRORS = (ci.Failure, bundle.Invalid, OSError, ValueError, KeyError, TypeError,
          subprocess.SubprocessError, BadZipFile)


@dataclass(frozen=True)
class Release:
    directory: Path
    commit: str
    pin: str
    adapter: str


def select(store, commit, build):
    directory = store / commit
    if build:
        bundle.package(store, commit)
    pin = bundle.proof(directory)
    record = bundle.verify(directory / "bundle", commit, pin)
    print(f"Verified {commit} manifest {pin}", flush=True)
    for item in record["artifacts"].values():
        print(item["name"], item["size"], item["sha256"], flush=True)
    return Release(directory, commit, pin, bundle.sha((directory / "Fixture.dll").read_bytes()))


def corruption_probe(release):
    with tempfile.TemporaryDirectory(prefix="corrupt-") as tmp:
        copy = Path(tmp) / "bundle"
        shutil.copytree(release.directory / "bundle", copy)
        with next(copy.glob("functions-*.zip")).open("ab") as stream:
            stream.write(b"damaged")
        try:
            bundle.verify(copy, release.commit, release.pin)
        except bundle.Invalid as error:
            if str(error) == "archive checksum mismatch":
                print("Rejected corrupt copy before activation", flush=True)
                return
            raise
        raise bundle.Invalid("corruption was accepted")


def activate(release, name, inject, events):
    ci.check_cancelled()
    start = time.monotonic()
    event = {"stage": name, "commit": release.commit, "manifest": release.pin, "result": "failed"}
    events.append(event)
    print(f"Activating {name} {release.commit}", flush=True)
    root = None
    try:
        with tempfile.TemporaryDirectory(prefix="sandbox-") as tmp:
            root = Path(tmp)
            fixture = release.directory / "Fixture.dll"
            bundle.require(bundle.sha(fixture.read_bytes()) == release.adapter, "adapter changed")
            bundle.verify(release.directory / "bundle", release.commit, release.pin, root)
            for path in ("functions/AEIH_Functions.dll", "erp/AEIH.MockErp.Api.dll"):
                bundle.require(release.commit.encode() in (root / path).read_bytes(), "binary revision mismatch")
            state = root / "state"
            state.mkdir()
            try:
                ci.step(root, name, ["python3", "-B", "tests/rehearsal/smoke.py", str(state),
                        str(root), str(fixture), "fail" if inject else "normal"], 180,
                        marker="Packaged smoke PASS")
            except ci.Failure as error:
                if (inject and str(error) == f"{name} exit 41" and
                        "Injected missing frontend asset" in (root / f"{name}.log").read_text().splitlines()):
                    event["result"] = "injected-http-404"
                raise
        event["result"] = "passed"
    finally:
        event["seconds"] = round(time.monotonic() - start, 2)
        event["cleaned"] = root is not None and not root.exists()
        print(name, event["result"], "cleaned", event["cleaned"], flush=True)


def rollout(baseline, candidate, fault, events):
    activate(baseline, "baseline", False, events)
    try:
        activate(candidate, "candidate", fault != "none", events)
    except ERRORS:
        ci.check_cancelled()
        try:
            activate(baseline, "rollback", fault == "rollback", events)
        except ERRORS:
            ci.check_cancelled()
            print("Candidate and rollback failed", flush=True)
            return 3
        print("Candidate failed, baseline restored", flush=True)
        return 2
    return 0


def run(args, events):
    tools = ["git", "python3", "dotnet", "func", "azurite-blob", "openssl", "node", "npm"]
    for tool in tools:
        bundle.require(shutil.which(tool), "missing prerequisite " + tool)
    candidate = bundle.git(ci.ROOT, "rev-parse", "HEAD")
    baseline = bundle.git(ci.ROOT, "rev-parse", "--verify", "--end-of-options", args.baseline + "^{commit}")
    bundle.require(candidate != baseline, "select a different baseline")
    bundle.require(not bundle.git(ci.ROOT, "status", "--porcelain"), "clean checkout required")
    build = args.action in ("package", "rehearse")
    old = select(args.store, baseline, build)
    new = select(args.store, candidate, build)
    if args.action in ("package", "verify"):
        return 0
    corruption_probe(new)
    if args.action == "rehearse":
        # These are negative controls. Only the precise injected fault is expected.
        for fault, expected in (("candidate", 2), ("rollback", 3)):
            attempts = []
            events.append({"control": fault, "attempts": attempts})
            code = rollout(old, new, fault, attempts)
            events[-1]["candidateJobExit"] = code
            outcomes = ["passed", "injected-http-404", "passed" if expected == 2 else "injected-http-404"]
            if (code != expected or [a["result"] for a in attempts] != outcomes or
                    not all(a["cleaned"] for a in attempts)):
                return code or 1
    return rollout(old, new, args.fault, events)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", nargs="?", choices=("package", "verify", "deploy", "rehearse"),
                        default="rehearse")
    parser.add_argument("--store", type=Path, default=Path.home() / ".local/share/aeih-rehearsals")
    parser.add_argument("--baseline", default=BASELINE)
    parser.add_argument("--fault", choices=("none", "candidate", "rollback"), default="none")
    args = parser.parse_args()
    if args.fault != "none" and args.action != "deploy":
        parser.error("use deploy for a single injected failure")
    args.store = args.store.resolve()
    if args.store.is_relative_to(ci.ROOT):
        parser.error("choose a private local store outside this checkout")
    args.store.mkdir(mode=0o700, parents=True, exist_ok=True)
    if args.store.stat().st_mode & 0o077:
        parser.error("use a private directory (mode 700)")
    signal.signal(signal.SIGTERM, ci.cancel)
    signal.signal(signal.SIGINT, ci.cancel)
    start = time.monotonic()
    events = []
    code = 1
    try:
        code = run(args, events)
        ci.check_cancelled()
    except ERRORS as error:
        code = 128 + ci.cancelled if ci.cancelled else 1
        print("FAIL", error if isinstance(error, (bundle.Invalid, ci.Failure)) else type(error).__name__)
    report = args.store / f"run-{uuid4().hex}.json"
    elapsed = round(time.monotonic() - start, 2)
    report.write_text(json.dumps({"action": args.action, "events": events, "exit": code,
                                  "seconds": elapsed}, indent=2))
    print(f"Release {args.action} exit {code} in {elapsed}s. Evidence {report.name}")
    return code


if __name__ == "__main__":
    sys.exit(main())
