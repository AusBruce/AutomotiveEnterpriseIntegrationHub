"""Native AEIH-012 journey. Only synthetic credentials cross the private test pipe."""
from contextlib import closing
import json
from pathlib import Path
import signal
import sqlite3
import subprocess
import sys
import tempfile
from uuid import uuid4

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tests/backend"))
import acceptance
from hosts import A, B, Backend, encode, jwt


def backup(source, destination):
    # Capture committed WAL pages through SQLite. Never overwrite a live database.
    assert not destination.exists()
    with closing(sqlite3.connect(source.as_uri() + "?mode=ro", uri=True)) as src, \
            closing(sqlite3.connect(destination)) as dest:
        src.backup(dest)
        assert dest.execute("PRAGMA integrity_check").fetchall() == [("ok",)]


def exercise(h):
    token = jwt(h.signing, h.tenant, [], {
        "scp": "Operations.Access", "oid": str(uuid4()),
        "roles": ["Operations.Read.oem-a", "Operations.Read.oem-b", "Operations.Inspect.oem-a",
                  "Inventory.Sync.oem-a", "Inventory.Sync.oem-b"],
    })
    h.sensitive.append(token)

    def browser(stage, variants=None):
        data = dict(port=h.func_port, token=token, stage=stage, rows=h.rows(), variants=variants)
        return json.loads(subprocess.check_output(["node", "tests/acceptance.live.mjs"],
                          input=json.dumps(data), text=True, timeout=90))

    assert h.erp("/api/v1/health") == h.api("/api/health") == {"status": "ok"}
    acceptance.totals(h.post(encode(acceptance.batch("2020-01-01T00:00:00Z", 30))), (1, 1, 0, 0, 0))
    assert h.rows() == [(A, "BRK-001", "MEL", 30)]
    first, second = browser("seed")
    for attempt in (first, second):
        summary, key = attempt["summary"], attempt["key"]
        h.sensitive.append(key)
        path = "/api/v1/inventory/" + summary["partnerCode"] + "/sync"
        h.correlations[(path, key)] = summary["correlationId"]
    right = acceptance.verify_pair(h, first["summary"], first["key"], second["summary"], second["key"])
    browser("restart")
    ids = acceptance.variants(h)
    browser("variants", ids)

    # TC-06/09. Checkpoint before changing stock, then restore into a new database.
    acceptance.integrity(h, receipts=4)
    before = h.snapshot()
    saved = h.temp / "checkpoint.db"
    backup(h.db, saved)
    acceptance.ordering(h)
    acceptance.integrity(h, receipts=7)
    # TC-07. Malformed input must stay private even with Inspect permission.
    original = h.feeds[A]
    h.feeds[A] = b'{"inventory":[{"sku":"<img src=x onerror=alert(1)>",'
    h.sensitive.append("onerror=alert(1)")
    acceptance.failure(h, str(uuid4()), 502, "invalid_upstream_payload", 1)
    h.feeds[A] = original
    browser("zero", [h.failed[-1]])
    h.query_fault = 503
    browser("unavailable")
    h.query_fault = None
    h.stop("erp")
    h.db = h.temp / "restored.db"
    backup(saved, h.db)
    h.start_erp()
    acceptance.integrity(h, receipts=4)
    assert h.snapshot() == before
    frozen = h.blob("integration-deliveries/" + right["body"]["reference"])
    assert h.post(frozen) == h.receipt(right)
    assert h.snapshot() == before and h.brake()["availableQuantity"] == 50
    browser("restored")
    print("TC-09 restored inventory and receipts, unchanged after replay")


if __name__ == "__main__":
    if not __debug__:
        raise SystemExit("Enable Python assertions")
    signal.signal(signal.SIGTERM, signal.default_int_handler)
    with tempfile.TemporaryDirectory(prefix="aeih012-") as folder:
        with Backend(Path(folder)) as backend:
            exercise(backend)
    assert not Path(folder).exists()
    print("AEIH-012 full-stack acceptance and cleanup PASS")
