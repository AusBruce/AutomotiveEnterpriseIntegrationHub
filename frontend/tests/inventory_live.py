"""Real AEIH-011B stack, with disposable providers and only synthetic data."""
from datetime import datetime, timezone
import time
import json
from pathlib import Path
import signal
import subprocess
import sys
import tempfile
from uuid import uuid4

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tests/backend"))
from acceptance import batch, check_run
from hosts import A, B, Backend, encode, wait_for
from operations import operator


def seed(host):
    def item(sku, warehouse, quantity):
        return {"sku": sku, "warehouseCode": warehouse, "availableQuantity": quantity}

    first = "2020-01-01T00:00:00Z"
    variant = dict(item("00ab", "PER", 2), description="Brake 100%_ & kit")
    a = batch(first, 30, item("BRK-001", "SYD", 10), item("00AB", "PER", 2), variant)
    assert host.post(encode(a))["inserted"] == 4
    b = dict(batch(first, 45), partnerCode=B)
    assert host.post(encode(b))["inserted"] == 1


def verify(host, reader, expected):
    path = "/api/v1/operations/supplier-inventory?partnerCode=oem-a&warehouseCode=MEL"
    rows = host.api(path, token=reader)
    assert rows["totalCount"] == 1 and rows["items"][0]["availableQuantity"] == expected
    assert host.brake()["availableQuantity"] == expected
    assert (A, "BRK-001", "MEL", expected) in host.rows()
    print("Operations GET, ERP GET and SQLite agree on OEM-A BRK-001/MEL", expected, flush=True)


def journey(host, browser):
    reader = operator(host, "Read.oem-a", "Read.oem-b")

    def send(**message):
        # Private test process pipe. Never print claims or add them to Vite environment variables.
        print(json.dumps(message), file=browser.stdin, flush=True)

    def expect(stage):
        if browser.stdout.readline().strip() != stage:
            raise RuntimeError(f"Browser did not confirm {stage}")

    verify(host, reader, 30)
    send(port=host.func_port, reader=reader)
    expect("seeded")

    host.fault = "outage"
    key = str(uuid4())
    summary = host.sync(A, key)
    unknown = host.delivery(summary, "confirmation_unknown", minimum=2)
    host.receipt(unknown, 404)
    verify(host, reader, 30)
    send(stage="pending")
    expect("pending")

    host.stop("functions")
    host.fault = None
    host.start_functions()
    done = check_run(host, summary, key, host.feeds[A])
    assert done["deliveryId"] == unknown["deliveryId"] and done["receipt"]["updated"] == 1
    assert host.provenance() == [(summary["syncId"], done["deliveryId"])]
    host.start_erp()
    verify(host, reader, 50)
    send(stage="confirmed")
    expect("confirmed")
    assert browser.wait(timeout=20) == 0


def recovery(host, fault, state, quantity):
    # Exhaust real automatic cycles without changing records or advancing the clock.
    source = json.loads(host.feeds[A])
    row = next(r for r in source["inventory"] if r["sku"] == "BRK-001" and r["warehouse"] == "MEL")
    row["stock"] = quantity
    host.feeds[A] = encode(source)
    before = host.count()
    host.fault = fault
    key = str(uuid4())
    summary = host.sync(A, key)
    path = f"integration-deliveries/mock-erp/{A}/{summary['syncId']}.json"

    def exhausted():
        host.proxy.check()
        record = json.loads(host.blob(path, optional=True) or b"{}")
        if record.get("state") == state and record["automaticCycles"] == 3 and not record["autoEnabled"]:
            due = datetime.fromisoformat(record["nextEligibleAtUtc"])
            if due <= datetime.now(timezone.utc):
                return record
        time.sleep(0.2)

    record = wait_for(exhausted, "manual recovery due", timeout=100)
    host.fault = None
    lost = state == "confirmation_unknown"
    assert host.count() == before + int(lost)
    if lost:
        assert host.receipt(record) == host.lost_receipt
    start, fetches = len(host.attempts), host.fetches.copy()
    actor = str(uuid4())
    reader = operator(host, "Read.oem-a", actor=actor)
    context = dict(port=host.func_port, reader=reader, operator=operator(host, "Read.oem-a", "Recover.oem-a", actor=actor),
                   id=record["deliveryId"], sync=summary["syncId"], attempt=record["attempt"], state=state, quantity=quantity)
    result = subprocess.check_output(["node", "tests/recovery.live.mjs"], input=json.dumps(context), text=True, timeout=75)
    final = check_run(host, summary, key, host.feeds[A])
    assert final["deliveryId"] == record["deliveryId"] and final["body"] == record["body"]
    assert len(final["grants"]) == 1 and final["grants"][0]["request"]["actionId"] == json.loads(result)["actionId"]
    assert [event[:2] for event in host.attempts[start:]] == [("GET" if lost else "POST", 200)]
    assert host.fetches == fetches and host.count() == before + 1
    assert final["receipt"]["updated"] == 1
    assert host.provenance() == [(summary["syncId"], final["deliveryId"])]
    verify(host, reader, quantity)
    print("011F", state, "one grant, unchanged identity and hash, no OEM fetch, one SQL receipt", flush=True)


if __name__ == "__main__":
    if not __debug__:
        raise SystemExit("Enable Python assertions")
    signal.signal(signal.SIGTERM, signal.default_int_handler)
    with tempfile.TemporaryDirectory(prefix="aeih011b-") as root:
        with Backend(Path(root)) as host:
            seed(host)
            with subprocess.Popen(["node", "tests/inventory.live.mjs", *sys.argv[1:]],
                                  stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True) as browser:
                try:
                    journey(host, browser)
                finally:
                    if browser.poll() is None:
                        browser.terminate()
            if "--inspect" not in sys.argv:
                recovery(host, "lost_exhaust", "confirmation_unknown", 51)
                recovery(host, "throttle", "retry_pending", 52)
    print("AEIH-011B real browser, providers, redaction and cleanup PASS")
