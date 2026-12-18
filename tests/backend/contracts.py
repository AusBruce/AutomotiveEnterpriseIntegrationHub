"""Strict structural gate. Even additive differences need explicit review."""
import functools
import json
from pathlib import Path
import subprocess

ROOT = Path(__file__).resolve().parents[2]
BASE = "da9c7834aa3e8bcc16a5c4445acef459f9cc1d6f"  # merged #27
NAMES = ("aeih", "mock-erp")


class Drift(Exception):
    pass


def path(name):
    return f"docs/openapi/{name}-v1.json"


@functools.cache
def approved(name):
    return json.loads(subprocess.check_output(["git", "show", f"{BASE}:{path(name)}"], cwd=ROOT))


def candidate(name):
    return json.loads((ROOT / path(name)).read_bytes())


def check(expected, actual, where):
    if type(expected) is not type(actual):
        raise Drift(f"{where} type changed")
    if isinstance(expected, dict):
        for key in sorted(expected.keys() | actual.keys()):
            if key not in expected or key not in actual:
                raise Drift(f"{where}/{key} added or removed")
            check(expected[key], actual[key], f"{where}/{key}")
    elif isinstance(expected, list):
        if len(actual) != len(expected):
            raise Drift(f"{where} length changed")
        for i, value in enumerate(expected):
            check(value, actual[i], f"{where}/{i}")
    elif expected != actual:
        raise Drift(f"{where} value changed")


def compare(name, document):
    check(approved(name), document, name)
