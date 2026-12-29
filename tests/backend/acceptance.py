"""Run from the repository root with python3 -B tests/backend/acceptance.py."""
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timedelta, timezone
import json
import signal
import subprocess
import sys
import tempfile
from pathlib import Path
from uuid import uuid4

import contracts
import operations
from hosts import Backend, A, B, INVENTORY, digest, encode

COUNTS = ("received", "accepted", "filtered", "rejected")
TOTALS = ("received", "inserted", "updated", "unchanged", "stale")


def batch(observed, quantity, *before):
    return {"schemaVersion": 1, "deliveryId": str(uuid4()), "syncId": str(uuid4()), "partnerCode": A,
            "observedAtUtc": observed, "items": [*before, {
                "sku": "BRK-001", "warehouseCode": "MEL", "availableQuantity": quantity}]}


def totals(receipt, expected):
    assert tuple(receipt[k] for k in TOTALS) == expected


def check_run(h, summary, key, raw, counts=None, state="delivered"):
    partner, sync = summary["partnerCode"], summary["syncId"]
    run = h.manifest(partner, key)
    identity = run["identity"]
    assert identity["syncId"] == sync and identity["correlationId"] == summary["correlationId"]
    assert identity["partnerCode"] == partner and identity["idempotencyKeyHash"] == digest(key.encode())
    assert len(run["attempts"]) == 1 and run["result"]["code"] == summary["status"]
    assert run["result"]["statusCode"] == 200
    assert set(summary) == {*COUNTS, "partnerCode", "syncId", "correlationId", "status"}
    assert summary["status"] == ("partially_succeeded" if counts and counts[-1] else "succeeded")
    assert tuple(summary[k] for k in COUNTS) == (counts or (2, 2, 0, 0))
    archive = h.artifact(run, "archive", "raw-payloads")
    snapshot = h.artifact(run, "snapshot", "canonical-snapshots")
    assert archive == raw and run["snapshot"]["rawSha256"] == digest(archive)
    canonical = json.loads(snapshot)
    assert canonical["counts"] == run["result"]["counts"] == {k: summary[k] for k in COUNTS}
    assert len(canonical["items"]) == summary["accepted"]
    assert canonical["observedAtUtc"] == run["archive"]["observedAtUtc"]
    record = h.delivery(summary, state)
    assert record["identity"] == identity and record["snapshot"] == run["snapshot"]
    print(partner, sync, summary["correlationId"], canonical["counts"], "raw", digest(raw),
          "canonical", digest(snapshot), state, record["deliveryId"])
    if state == "no_items":
        assert record["receipt"] is None and record["body"] is None and record["attempt"] == 0
        h.receipt(record, 404)
        return record
    body = h.blob("integration-deliveries/" + record["body"]["reference"])
    assert digest(body) == record["body"]["sha256"]
    wire = json.loads(body)
    assert wire["observedAtUtc"].replace("Z", "+00:00") == canonical["observedAtUtc"]
    assert wire["deliveryId"] == record["deliveryId"] and wire["syncId"] == sync
    assert [(x["sku"], x["warehouseCode"], x["availableQuantity"]) for x in wire["items"]] == [
        (x["sku"], x["locationCode"], x["availableQuantity"]) for x in canonical["items"]]
    receipt = h.receipt(record)
    assert receipt["payloadHash"] == digest(body) and receipt["status"] == "completed"
    assert receipt["deliveryId"] == record["deliveryId"] and receipt["received"] == summary["accepted"]
    assert all(receipt[k] == summary[k] for k in ("syncId", "correlationId", "partnerCode"))
    assert receipt == {**record["receipt"],
                       "completedAtUtc": record["receipt"]["completedAtUtc"].replace("+00:00", "Z")}
    assert h.sql("SELECT PayloadHash FROM DeliveryReceipts WHERE lower(DeliveryId)=?", (record["deliveryId"],)) == [(digest(body),)]
    print("receipt", digest(body), *(receipt[k] for k in TOTALS), "attempts", record["attempt"])
    return record


def initial(h):
    # TC-01/02. Seed via the public ERP boundary and race a live ingestion lease.
    assert h.erp("/api/v1/health") == h.api("/api/health") == {"status": "ok"}
    contracts.compare("mock-erp", h.erp("/openapi/v1.json"))
    totals(h.post(encode(batch("2020-01-01T00:00:00Z", 30))), (1, 1, 0, 0, 0))
    assert h.brake()["availableQuantity"] == 30
    key = str(uuid4())
    h.hold_oem = True
    with ThreadPoolExecutor(1) as pool:
        first = pool.submit(h.sync, A, key)
        try:
            assert h.entered.wait(10)
            active = h.sync(A, key, 409)
            assert active["code"] == "sync_in_progress"
        finally:
            h.release.set()
        a = first.result()
    assert a["syncId"] == active["syncId"] and a["correlationId"] == active["correlationId"]
    bkey = str(uuid4())
    b = h.sync(B, bkey)
    right = verify_pair(h, a, key, b, bkey)
    operations.settings(h, a, key)
    return right


def verify_pair(h, a, key, b, bkey):
    left = check_run(h, a, key, h.feeds[A])
    right = check_run(h, b, bkey, h.feeds[B])
    totals(left["receipt"], (2, 1, 1, 0, 0))
    totals(right["receipt"], (2, 2, 0, 0, 0))
    expected = [(A, "BRK-001", "MEL", 50), (A, "FLT-002", "SYD", 120),
                (B, "BRK-001", "BNE", 35), (B, "FLT-002", "MEL", 80)]
    assert h.rows() == expected and h.count() == 3
    assert h.erp("/api/v1/suppliers")["totalCount"] == 2
    page = h.erp(INVENTORY + "?pageSize=2&page=2")
    assert (page["totalCount"], page["totalPages"], len(page["items"])) == (4, 2, 2)
    brake = h.brake()
    assert brake["availableQuantity"] == 50
    assert h.provenance() == [(a["syncId"], left["deliveryId"])]
    h.start_erp()
    assert h.brake() == brake == h.erp(INVENTORY + "/" + str(brake["inventoryId"]))
    assert h.rows() == expected and h.count() == 3
    print("TC-01/02 health, restart", expected, "3 receipts")

    # TC-03. Replays under new trace IDs, changed bytes and alternate logical key.
    before = h.snapshot()
    assert h.sync(A, key) == a and h.fetches == {A: 1, B: 1}
    frozen = h.blob("integration-deliveries/" + left["body"]["reference"])
    with ThreadPoolExecutor(4) as pool:
        assert list(pool.map(h.post, [frozen] * 4)) == [h.receipt(left)] * 4
    assert h.post(frozen + b" ", 409)["code"] == "idempotency_conflict"
    changed = dict(json.loads(frozen), deliveryId=str(uuid4()))
    assert h.post(encode(changed), 409)["code"] == "idempotency_conflict"
    assert h.snapshot() == before
    print("TC-03 fetches", h.fetches, "4 identical receipts, two 409 conflicts, SQL unchanged")
    operations.reads(h, a, left, right)
    return right


def variants(h):
    # TC-04. Keep the two captured locations and exclude a synthetic third.
    h.stop("functions")
    h.start_functions(filtered=True)
    original = h.feeds[A]
    source = json.loads(original)
    row = source["inventory"][0]
    before = h.other_rows()
    start = h.count()
    ids = []
    mixed = [row, dict(row, sku="OUT", warehouse="PER"), dict(row, sku="BAD", stock=-1)]
    for rows, counts in [(mixed, (3, 1, 1, 1)), ([], (0, 0, 0, 0)), ([dict(row, stock=-1)], None)]:
        key = str(uuid4())
        h.feeds[A] = encode(dict(source, inventory=rows))
        if counts:
            summary = h.sync(A, key)
            ids.append(summary["syncId"])
            record = check_run(h, summary, key, h.feeds[A], counts,
                               "delivered" if rows else "no_items")
            if rows:
                totals(record["receipt"], (1, 0, 0, 1, 0))
                persisted, fetches = h.snapshot(), h.fetches.copy()
                assert h.sync(A, key) == summary
                assert h.fetches == fetches and h.snapshot() == persisted
        else:
            failure(h, key, 502, "invalid_upstream_payload", 1)
            ids.append(h.failed[-1])
            assert h.manifest(A, key)["result"]["counts"]["rejected"] == 1
        assert h.other_rows() == before and h.count() == start + 1
    h.feeds[A] = original
    print("TC-04 mixed/empty/all-invalid, one receipt, unrelated rows intact")
    return ids


def ordering(h):
    # TC-05. Use real batch HTTP to specify versions independently of the fetch clock.
    t = datetime.now(timezone.utc).replace(microsecond=0)

    def at(seconds):
        return (t + timedelta(seconds=seconds)).strftime("%Y-%m-%dT%H:%M:%SZ")

    newer = batch(at(10), 50)
    totals(h.post(encode(newer)), (1, 0, 0, 1, 0))
    assert h.provenance() == [(newer["syncId"], newer["deliveryId"])]
    assert h.brake()["observedAtUtc"] == at(10)
    before = h.inventory()
    totals(h.post(encode(batch(at(5), 35))), (1, 0, 0, 0, 1))
    assert h.inventory() == before
    snapshot = h.snapshot()
    conflict = batch(at(10), 35, {"sku": "ROLLBACK", "warehouseCode": "MEL", "availableQuantity": 1})
    assert h.post(encode(conflict), 409)["code"] == "inventory_version_conflict"
    assert h.snapshot() == snapshot
    zero = batch(at(15), 0)
    totals(h.post(encode(zero)), (1, 0, 1, 0, 0))
    row = h.brake()
    assert (row["availableQuantity"], row["description"], row["unitPriceText"], row["currencyCode"]) == (
        0, "Front Brake Pad", "129.99", "AUD")
    assert h.provenance() == [(zero["syncId"], zero["deliveryId"])]
    print("TC-05 newer unchanged=1, stale=1, 409 rollback, zero updated=1 with retained optionals")


def recovery(h):
    # TC-06. Hold the lookup unavailable until we observe durable uncertainty.
    for fault, quantity in [("outage", 36), ("lose", 37)]:
        start, offset = h.count(), len(h.attempts)
        feed = json.loads(h.feeds[B])
        feed["products"][0]["availability"]["quantity"] = quantity
        h.feeds[B] = encode(feed)
        previous = h.fetches.copy()
        h.fault = fault
        key = str(uuid4())
        result = h.sync(B, key)
        unknown = h.delivery(result, "confirmation_unknown", minimum=2)
        first = unknown["deliveryId"]
        assert unknown["statusCode"] == 503 and unknown["postAttempts"] == 1
        assert h.count() == start + (fault == "lose")
        if fault == "lose":
            assert h.receipt(unknown) == h.lost_receipt
        else:
            h.receipt(unknown, 404)
        h.stop("functions")
        h.fault = None
        h.start_functions()
        done = check_run(h, result, key, h.feeds[B])
        assert done["deliveryId"] == first and done["body"] == unknown["body"]
        assert h.count() == start + 1 and (B, "BRK-001", "BNE", quantity) in h.rows()
        trace = h.attempts[offset:]
        assert all(uid == first and correlation == result["correlationId"] and
                   (sha is None or sha == done["body"]["sha256"])
                   for method, code, uid, correlation, sha in trace)
        events = [(method, code) for method, code, *_ in trace]
        assert events[0] == ("POST", 503 if fault == "outage" else "lost")
        assert events[1] == ("GET", 503)
        recovery_path = [("GET", 404), ("POST", 200)] if fault == "outage" else [("GET", 200)]
        assert events[-len(recovery_path):] == recovery_path
        assert all(event == ("GET", 503) for event in events[1:-len(recovery_path)])
        if fault == "lose":
            assert h.receipt(done) == h.lost_receipt
        totals(done["receipt"], (2, 0, 1, 1, 0))
        assert done["attempt"] == len(events)
        persisted = h.snapshot()
        assert h.sync(B, key) == result
        assert h.snapshot() == persisted and h.fetches == {A: previous[A], B: previous[B] + 1}
        print("TC-06", fault, "confirmation_unknown, worker restart", events, "SQL +1")


def failure(h, key, status, code, attempts):
    before = h.fetches[A]
    error = h.sync(A, key, status)
    assert error["code"] == code and h.fetches[A] == before + attempts
    run = h.manifest(A, key)
    assert run["result"]["statusCode"] == status and run["result"]["code"] == code
    assert run["identity"]["syncId"] == error["syncId"] and run["snapshot"] is None
    if code == "invalid_upstream_payload":
        assert h.artifact(run, "archive", "raw-payloads") == h.feeds[A]
    else:
        assert run["archive"] is None
    h.failed.append(error["syncId"])
    print("TC-07", status, code, error["syncId"], "fetches", attempts)


def resilience(h):
    before = h.count()
    h.feeds[A] = b'{"manufacturer":"OEM-A","inventory":['
    for mode, status, code, attempts in [
        (200, 502, "invalid_upstream_payload", 1), (429, 502, "upstream_throttled", 3),
        (500, 502, "upstream_error", 3), ("timeout", 504, "upstream_timeout", 3)
    ]:
        h.mode = mode
        failure(h, str(uuid4()), status, code, attempts)
    key = str(uuid4())
    check_run(h, h.sync(B, key), key, h.feeds[B])
    assert h.count() == before + 1
    for sync in h.failed:
        assert h.blob(f"integration-deliveries/mock-erp/{A}/{sync}.json", optional=True) is None
        assert not h.sql("SELECT 1 FROM DeliveryReceipts WHERE lower(SyncId)=?", (sync,))
    print("TC-07 no phantom deliveries, independent B succeeded")
    operations.evidence(h)


def security(h, right):
    before, fetches = h.snapshot(), h.fetches.copy()
    h.api("/api/health", 401, token="")
    h.api("/api/health", 401, token=h.invalid)
    # Rejection precedes admission. No sync identity should have been allocated.
    for partner, status, code, options in (
        (A, 401, "unauthorized", {"token": ""}),
        (B, 403, "forbidden", {"token": h.only_a}),
        (A, 400, "invalid_request", {"body": encode({"endpoint": h.origin + "/forbidden"})}),
    ):
        error = h.sync(partner, str(uuid4()), status, **options)
        assert error["code"] == code and "syncId" not in error, f"unexpected sync error for {status}"
    h.erp(INVENTORY, 401, token="")
    h.erp(INVENTORY, 401, token=h.invalid)
    h.erp(INVENTORY + "?url=override", 400)
    h.start_erp(restricted=True)
    h.erp(INVENTORY + "?partnerCode=oem-b", 403)
    h.receipt(right, 404)
    assert h.erp(INVENTORY)["totalCount"] == 2
    h.post(encode(batch("2020-01-01T00:00:00Z", 30)), 403)
    assert h.fetches == fetches and h.snapshot() == before
    assert not (h.worker / "AEIH.MockErp.Api.dll").exists()
    assert not (h.worker / "Microsoft.Data.Sqlite.dll").exists()
    print("TC-08 401/403/404 scope, 400 overrides, no fetch or write, no ERP/SQLite dependency")


def storage_unavailable(h):
    # TC-07. Only stop this run's emulator, after all manifest assertions.
    before, fetches, attempts = h.snapshot(), h.fetches.copy(), len(h.attempts)
    h.stop("azurite")
    reader = operations.operator(h, "Read.oem-a")
    h.api(operations.ROOT + "/runs?partnerCode=oem-b", 403, reader)
    assert h.api(operations.ROOT + "/runs", 503, reader)["code"] == "storage_unavailable"
    error = h.sync(B, str(uuid4()), 503)
    assert error["code"] == "storage_unavailable" and "syncId" not in error
    assert h.fetches == fetches and h.snapshot() == before and len(h.attempts) == attempts
    print("TC-07 Azurite stopped, 503 storage_unavailable, no fetch or delivery")


def integrity(h, receipts=10):
    assert h.sql("PRAGMA integrity_check") == [("ok",)] and not h.sql("PRAGMA foreign_key_check")
    assert h.sql("PRAGMA foreign_key_list(SupplierInventory)")
    assert h.sql("SELECT MigrationId FROM __EFMigrationsHistory") == [("20261217100716_InitialMockErp",)]
    tables = {x[0] for x in h.sql("SELECT name FROM sqlite_schema WHERE type='table'")}
    assert {t for t in tables if not t.startswith(("sqlite_", "__EF"))} == {
        "Suppliers", "SupplierInventory", "DeliveryReceipts"}
    for table, columns in [("SupplierInventory", "PartnerCode,Sku,WarehouseCode"),
                           ("DeliveryReceipts", "PartnerCode,SyncId")]:
        indexes = h.sql(f"SELECT name FROM pragma_index_list('{table}') WHERE [unique]=1")
        assert columns in [",".join(c[0] for c in h.sql("SELECT name FROM pragma_index_info(?) ORDER BY seqno", index))
                           for index in indexes]
    assert len(h.rows()) == 4 and h.count() == receipts
    print("TC-10 migration, unique keys, integrity ok, FK violations 0, rows 4, receipts", h.count())


def run():
    if not __debug__:
        raise SystemExit("Acceptance requires Python assertions")
    signal.signal(signal.SIGTERM, signal.default_int_handler)
    subprocess.run([sys.executable, "-B", str(Path(__file__).with_name("test_contracts.py"))], check=True)
    with tempfile.TemporaryDirectory(prefix="aeih009h-") as temp:
        with Backend(Path(temp)) as host:
            host.api(operations.ROOT + "/overview", 401, "")
            right = initial(host)
            variants(host)
            ordering(host)
            recovery(host)
            resilience(host)
            integrity(host)
            operations.recover(host)
            security(host, right)
            storage_unavailable(host)
            assert host.count() == 11 and host.sql("PRAGMA integrity_check") == [("ok",)]
            assert not host.sql("PRAGMA foreign_key_check")
    assert not Path(temp).exists()
    print("TC-01..10 PASS including redaction and owned resource cleanup")


if __name__ == "__main__":
    run()
