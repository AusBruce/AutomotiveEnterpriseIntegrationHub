"""Real AEIH-011B stack, with disposable providers and only synthetic data."""
import json
from pathlib import Path
import signal
import subprocess
import sys
import tempfile
from uuid import uuid4

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tests/backend"))
from acceptance import batch, check_run
from hosts import A, B, Backend, encode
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
    print("AEIH-011B real browser, providers, redaction and cleanup PASS")
