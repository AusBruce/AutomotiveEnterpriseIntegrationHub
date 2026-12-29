"""Verify the real supplier management journey using disposable 009H providers."""
import json
from pathlib import Path
import select
import signal
import subprocess
import sys
import tempfile
from uuid import uuid4

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tests/backend"))
from acceptance import check_run
from hosts import A, B, Backend, jwt
from operations import ROOT, operator, write


def exercise(host):
    reader = operator(host, "Read.oem-a")
    manager = jwt(host.signing, host.tenant, [], {
        "scp": "Operations.Access", "oid": str(uuid4()),
        "roles": ["Operations.Read.oem-a", "Operations.Settings.oem-a", "Inventory.Sync.oem-a"],
    })
    host.sensitive.append(manager)

    def current():
        result = host.api(ROOT + "/suppliers", token=reader)
        assert result["totalCount"] == 1 and result["items"][0]["partnerCode"] == A
        return result["items"][0]

    initial = current()
    assert initial["setting"]["enabled"] and initial["lastOutcome"] is None
    host.api(ROOT + "/suppliers?partnerCode=oem-b", 403, reader)
    host.sync(B, str(uuid4()), 403, manager)
    write(host, "/suppliers/oem-b/settings", manager, {"enabled": False}, 404, initial["setting"]["version"])
    assert host.fetches == {A: 0, B: 0}
    # Pass short-lived fixture credentials over a private pipe. Never print keys or tokens.
    # Lose the first ERP acknowledgement until Chrome has seen durable uncertainty.
    host.fault = "lose"
    with subprocess.Popen(["node", "tests/suppliers.live.mjs"], text=True, stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE) as browser:
        try:
            browser.stdin.write(json.dumps(dict(port=host.func_port, reader=reader, manager=manager,
                                                inspector=operator(host, "Read.oem-a", "Inspect.oem-a"))))
            browser.stdin.close()
            browser.stdin = None
            assert select.select([browser.stdout], [], [], 90)[0], "History observation timeout"
            assert browser.stdout.readline().strip() == "confirmation_unknown"
            host.fault = None
            output, _ = browser.communicate(timeout=180)
            assert browser.returncode == 0
            attempts = json.loads(output)
        finally:
            if browser.poll() is None:
                browser.kill()
    assert len(attempts) == 3
    first, replay, new = attempts
    assert first == replay and first["key"] != new["key"]
    assert first["summary"]["syncId"] != new["summary"]["syncId"]
    for attempt in (first, new):
        key, summary = attempt["key"], attempt["summary"]
        host.sensitive.append(key)
        check_run(host, summary, key, host.feeds[A])
    assert host.fetches == {A: 2, B: 0} and host.count() == 2
    disabled = current()
    assert not disabled["setting"]["enabled"]
    assert disabled["lastOutcome"]["syncId"] == new["summary"]["syncId"]
    assert disabled["lastOutcome"]["deliveryState"] == "delivered"
    host.stop("functions")
    host.start_functions()
    assert current() == disabled
    host.sync(A, str(uuid4()), 404, manager)
    host.correlations[("/api/v1/inventory/oem-a/sync", first["key"])] = first["summary"]["correlationId"]
    assert host.sync(A, first["key"], token=manager) == first["summary"]
    assert host.fetches == {A: 2, B: 0} and host.count() == 2
    print("Two intended syncs, two OEM-A fetches, two receipts. Disabled restart and original-key replay passed.")


if __name__ == "__main__":
    if not __debug__:
        raise SystemExit("Enable Python assertions")
    signal.signal(signal.SIGTERM, signal.default_int_handler)
    with tempfile.TemporaryDirectory(prefix="aeih011c-") as folder:
        with Backend(Path(folder)) as backend:
            exercise(backend)
    print("AEIH-011C browser, scope, persistence, redaction and cleanup PASS")
