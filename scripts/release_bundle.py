"""Build from a tested Git object and verify private, content-pinned ZIP bundles."""
from datetime import datetime, timezone
import hashlib
import io
import json
from pathlib import Path
import re
import shutil
import stat
import subprocess
import tempfile
from zipfile import ZipFile, ZIP_DEFLATED

from integration_ci import ROOT, Failure, step

PROJECTS = {"functions": "AEIH.Functions", "erp": "AEIH.MockErp.Api"}
PARTS = [*PROJECTS, "frontend"]
FILES = set(Path(__file__).with_name("release-files.txt").read_text().splitlines())
SENSITIVE = re.compile(
    rb'-----BEGIN [^-]*PRIVATE KEY|AccountKey=[A-Za-z0-9+/]{20}|Bearer eyJ|github_pat_|'
    rb'gh[pousr]_[A-Za-z0-9]{20}|BRK-001|FLT-002|FixtureSigningKey|^SQLite format 3\x00|'
    rb'"(?:token|password|secret|clientsecret|connectionstring|apikey)"\s*:\s*"[^"]+', re.I)


class Invalid(Exception):
    pass


def require(condition, reason):
    if not condition:
        raise Invalid(reason)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def version(commit):
    require(re.fullmatch("[0-9a-f]{40}", commit), "expected full revision")
    return "0.0.0-rehearsal.g" + commit[:12]


def validate(part, name, data):
    if part == "frontend":
        allowed = name == "index.html" or re.fullmatch(r"assets/index-[\w-]+\.(css|js)", name)
    else:
        allowed = f"{part}/{name}" in FILES
    require(allowed and data, "unexpected or empty publish file")
    # The ERP embeds its approved schema, including its example SKU.
    if part == "erp" and name == "AEIH.MockErp.Api.dll":
        data = data.replace((ROOT / "docs/openapi/mock-erp-v1.json").read_bytes(), b"", 1)
    if name.startswith("AEIH") and name.endswith(".dll"):
        data = data.replace(b"\x00", b"")  # managed strings can use UTF-16
    require(not SENSITIVE.search(data), "sensitive content in publish output")
    if name == "appsettings.json":
        require(json.loads(data) == {"Urls": "https://localhost:7101", "AllowedHosts": "localhost;127.0.0.1",
                                     "Erp": {"DatabasePath": ".local/mock-erp.db"}}, "unexpected ERP settings")


def member(info, seen):
    name = info.filename
    require(name not in seen and not name.startswith("/") and "\\" not in name
            and all(item not in ("", ".", "..") for item in name.split("/"))
            and stat.S_IFMT(info.external_attr >> 16) in (0, stat.S_IFREG),
            "unsafe or duplicate ZIP entry")
    seen.add(name)


def inspect_zip(path, part, expected, target=None):
    raw = path.read_bytes()
    require(sha(raw) == expected, "archive checksum mismatch")
    inventory = {}
    seen = set()
    with ZipFile(io.BytesIO(raw)) as archive:
        require(sum(info.file_size for info in archive.infolist()) <= 150_000_000, "oversized archive")
        for info in archive.infolist():
            member(info, seen)
            data = archive.read(info)
            validate(part, info.filename, data)
            inventory[info.filename] = {"size": len(data), "sha256": sha(data)}
        if part == "frontend":
            require("index.html" in seen, "missing frontend")
            assets = set(re.findall(r'(?:src|href)="/(assets/[^"]+)"', archive.read("index.html").decode()))
            require(assets == seen - {"index.html"} and {Path(a).suffix for a in assets} == {".css", ".js"},
                    "frontend asset mismatch")
        else:
            require({f"{part}/{name}" for name in seen} == {f for f in FILES if f.startswith(part + "/")},
                    "incomplete publish inventory")
        if target:
            target.mkdir()
            for name in seen:
                dest = target / name
                dest.parent.mkdir(parents=True, exist_ok=True)
                with dest.open("xb") as stream:
                    stream.write(archive.read(name))
    return {"name": path.name, "size": len(raw), "sha256": expected, "files": inventory}


def verify(directory, commit, pin, install=None):
    release = version(commit)
    manifest = directory / "manifest.json"
    require(manifest.is_file() and not manifest.is_symlink(), "missing manifest")
    raw = manifest.read_bytes()
    require(sha(raw) == pin, "manifest checksum mismatch")
    record = json.loads(raw)
    require(record["commit"] == commit and record["version"] == release
            and record["passed"] == ["fast_ci", "integration_ci"]
            and set(record["artifacts"]) == set(PARTS), "revision or gate mismatch")
    names = {part: f"{part}-{release}.zip" for part in PARTS}
    require({f.name for f in directory.iterdir()} == {"manifest.json", *names.values()},
            "unexpected bundle inventory")
    for part, name in names.items():
        entry = record["artifacts"][part]
        path = directory / name
        require(path.is_file() and not path.is_symlink(), "invalid archive")
        actual = inspect_zip(path, part, entry["sha256"], install / part if install else None)
        require(entry == actual, "inventory mismatch")
    return record


def git(cwd, *args):
    return subprocess.check_output(["git", *args], cwd=cwd, text=True, timeout=60,
                                   stderr=subprocess.DEVNULL).strip()


def proof(directory):
    pins = json.loads((directory / "proof.json").read_bytes())
    fixture = directory / "Fixture.dll"
    require(not fixture.is_symlink() and sha(fixture.read_bytes()) == pins["fixture"], "fixture mismatch")
    return pins["manifest"]


def gate(root, source, name, timeout):
    log = root / f"{name}.log"
    try:
        step(root, name, ["python3", "-B", f"scripts/{name}.py"], timeout, source)
    except Failure as error:
        if name == "integration_ci" and log.exists():
            stages = re.findall(r"^Running (storage|solution|backend-[12]|frontend-install|frontend-build|"
                                r"browser|inventory|suppliers|acceptance)$", log.read_text(errors="replace"), re.M)
            if stages:
                raise Invalid(f"integration_ci failed during or after {stages[-1]}") from error
        raise
    lines = log.read_text(errors="replace").splitlines()
    if name == "fast_ci":
        require(any(re.fullmatch(r"PASS npm run build \(\d+\.\d+s\)", line) for line in lines),
                "fast_ci incomplete")
    else:
        # Older approved baselines predate the fourth browser suite.
        suites = 4 if (source / "frontend/tests/acceptance_live.py").is_file() else 3
        require(f"PASS provider, backend x2, browser x{suites} and cleanup" in lines, "integration_ci incomplete")


def package(store, commit):
    release = version(commit)
    directory = store / commit
    if directory.exists():
        pin = proof(directory)
        verify(directory / "bundle", commit, pin)
        return pin
    with tempfile.TemporaryDirectory(prefix="build-", dir=store) as tmp:
        root = Path(tmp)
        source = root / "source"
        git(root, "clone", "--quiet", "--shared", "--no-checkout", "--template=", str(ROOT), str(source))
        git(source, "checkout", "--quiet", "--detach", commit)
        require(git(source, "rev-parse", "HEAD") == commit, "incorrect checkout")
        for name, timeout in (("fast_ci", 900), ("integration_ci", 3600)):
            gate(root, source, name, timeout)
        require(not git(source, "status", "--porcelain"), "tests modified source")
        outputs = {"frontend": source / "frontend/dist"}
        for part, project in PROJECTS.items():
            outputs[part] = root / part
            step(root, part, ["dotnet", "publish", f"src/{project}", "-c", "Release", "-o", str(root / part),
                 "-m:1", "--disable-build-servers", "-p:UseAppHost=false", "-p:DebugType=None",
                 "-p:DebugSymbols=false", f"-p:SourceRevisionId={commit}"], 360, source)
        (outputs["erp"] / "appsettings.Development.example.json").unlink(missing_ok=True)
        require(not git(source, "status", "--porcelain"), "publish modified source")
        ready = root / "ready"
        staging = ready / "bundle"
        staging.mkdir(parents=True)
        # Build test infrastructure separately. Never add it to a deployment archive.
        step(root, "adapter", ["dotnet", "build", "tests/rehearsal/Fixture.csproj",
             "--disable-build-servers", "-m:1", "-c", "Release", f"-p:Worker={outputs['functions']}",
             "--artifacts-path", str(root / "tool")], 120)
        fixture = ready / "Fixture.dll"
        shutil.copyfile(root / "tool/bin/Fixture/release/Fixture.dll", fixture)
        artifacts = {}
        for part, folder in outputs.items():
            path = staging / f"{part}-{release}.zip"
            with ZipFile(path, "x", ZIP_DEFLATED) as archive:
                for file in sorted(folder.rglob("*")):
                    require(not file.is_symlink(), "publish symlink")
                    if file.is_file():
                        archive.write(file, file.relative_to(folder))
            artifacts[part] = inspect_zip(path, part, sha(path.read_bytes()))
        record = {"commit": commit, "version": release, "builtUtc": datetime.now(timezone.utc).isoformat(),
                  "passed": ["fast_ci", "integration_ci"], "artifacts": artifacts}
        raw = json.dumps(record, indent=2, sort_keys=True).encode()
        pin = sha(raw)
        (staging / "manifest.json").write_bytes(raw)
        verify(staging, commit, pin)
        (ready / "proof.json").write_text(json.dumps({"manifest": pin, "fixture": sha(fixture.read_bytes())}))
        ready.rename(directory)
        return pin
