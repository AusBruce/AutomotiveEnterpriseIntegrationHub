"""AEIH-009I delegated, real Functions HTTP cases against the 009H fixtures."""
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone
import http.client
import json
import time
from uuid import uuid4

import ops_contract
from hosts import A, B, IP, encode, jwt, request

ROOT = "/api/v1/operations"


def operator(h, *roles, actor=None):
    claims = {"scp": "profile Operations.Access", "oid": actor or str(uuid4()),
              "roles": ["Operations." + role for role in roles]}
    token = jwt(h.signing, h.tenant, [], claims)
    h.sensitive.append(token)
    return token


def reads(h, a, left, right):
    reader = operator(h, "Read.oem-a")
    inspector = operator(h, "Read.oem-a", "Inspect.oem-a")
    both = operator(h, "Read.oem-a", "Read.oem-b")
    get = lambda path, status=200: h.api(ROOT + path, status, reader)
    h.api(ROOT + "/overview", 401, "")
    h.api(ROOT + "/overview", 403, h.jwt)
    assert get("/overview")["totalRuns"] == 1
    assert get("/overview")["deliveryCounts"]["delivered"] == 1
    assert h.api(ROOT + "/overview", token=both)["totalRuns"] == 2
    assert get("/suppliers")["items"][0]["lastOutcome"]["syncId"] == a["syncId"]
    assert get("/suppliers")["totalCount"] == 1
    rows = get("/supplier-inventory?sort=availableQuantity&warehouseCode=mel&minQuantity=50")
    assert rows["totalCount"] == 1 and rows["items"][0]["unitPriceText"] == "129.99"
    assert get("/supplier-inventory?search=%25")["totalCount"] == 0
    assert get("/supplier-inventory?page=2147483647")["items"] == []
    assert get("/supplier-inventory")["totalCount"] == 2
    assert h.api(ROOT + "/supplier-inventory", token=both)["totalCount"] == 4
    for status, expected, code in [(401, 502, "invalid_upstream_response"), (503, 503, "erp_unavailable"),
                                   (429, 429, "rate_limited"), (504, 504, "timeout"), (200, 502, "invalid_upstream_response")]:
        h.query_fault = status
        assert get("/supplier-inventory", expected)["code"] == code
    h.query_fault = None
    for path in ("overview", "runs", "suppliers", "supplier-inventory"):
        get("/" + path + "?partnerCode=oem-b", 403)
    for query in ("page=0", "pageSize=101", "sort=sku", "page=1&page=2", "fromUtc=",
                  "unknown=1", "direction=ASC", "deliveryState=missing", "toUtc=tomorrow",
                  "fromUtc=2026-01-02T00:00:00Z&toUtc=2026-01-01T00:00:00Z"):
        get("/runs?" + query, 400)
    assert get("/runs?deliveryState=delivered&ingestionStatus=succeeded")["totalCount"] == 1
    assert get("/runs?fromUtc=2020-01-01T00:00:00Z&toUtc=2020-01-02T00:00:00Z")["totalCount"] == 0
    assert get("/runs?page=2")["items"] == []
    run = "/runs/" + a["syncId"]
    detail = get(run + "?partnerCode=oem-a")
    assert detail["delivery"]["receiptSummary"]["updated"] == 1
    assert get("/deliveries/" + left["deliveryId"] + "?partnerCode=oem-a") == detail["delivery"]
    get("/deliveries/" + right["deliveryId"] + "?partnerCode=oem-b", 404)
    get("/runs/" + right["identity"]["syncId"] + "?partnerCode=oem-a", 404)
    get("/runs/bad?partnerCode=oem-a", 400)
    get(run + "/artifacts/raw?partnerCode=oem-a", 403)
    for kind in ("raw", "canonical", "receipt", "rejections"):
        result = h.api(ROOT + run + "/artifacts/" + kind + "?partnerCode=oem-a", token=inspector)
        assert result["kind"] == kind and result["syncId"] == a["syncId"]
        if kind == "receipt":
            assert result["data"] == h.receipt(left)
        if kind == "canonical":
            assert result["data"]["items"]["totalCount"] == 2
    print("009I TC-01..06/09 scoped totals, inventory, validation, UUID and inspection passed")


def evidence(h):
    token = operator(h, "Read.oem-a", "Inspect.oem-a")
    def read(sync, kind):
        return h.api(f"{ROOT}/runs/{sync}/artifacts/{kind}?partnerCode=oem-a", token=token)["data"]
    assert read(h.failed[0], "rejections")["totalCount"] == 1
    assert read(h.failed[1], "raw")["redacted"]
    overview = h.api(ROOT + "/overview", token=token)
    assert overview["deliveryCounts"]["no_items"] == 1
    assert overview["ingestionCounts"]["failed"] == len(h.failed)
    print("009I TC-01/06 malformed archive, rejection and no_items passed")


def write(h, path, token, body, expected, tag=None):
    headers = {"Authorization": "Bearer " + token, "Content-Type": "application/json"}
    if tag:
        headers["If-Match"] = tag
    method = "PUT" if path.endswith("/settings") else "POST"
    status, response, data = request(http.client.HTTPConnection(IP, h.func_port, timeout=35),
                                     ROOT + path, headers, encode(body), method)
    h.safe(data + str(response).encode())
    assert status == expected, f"{method} {path} returned {status}, expected {expected}"
    result = json.loads(data)
    ops_contract.response(ROOT + path, method.lower(), status, result)
    if status >= 400:
        assert set(result) == {"code", "message", "correlationId"}
    elif method == "PUT":
        assert response["ETag"] == result["version"]
    return result


def settings(h, summary, key):
    token = operator(h, "Read.oem-a", "Settings.oem-a")
    path = "/suppliers/oem-a/settings"
    def current():
        return h.api(ROOT + "/suppliers", token=token)["items"][0]["setting"]
    version = current()["version"]
    body = {"enabled": False}
    write(h, path, operator(h, "Read.oem-a"), body, 403, version)
    write(h, path, token, body, 428)
    write(h, path, token, body, 400, "*")
    write(h, path, token, {"enabled": "x" * 1024}, 413, version)
    write(h, path, token, dict(body, endpoint=h.origin), 400, version)
    write(h, path, token, {"enabled": 1}, 422, version)
    write(h, "/suppliers/oem-b/settings", token, body, 404, version)
    disabled = write(h, path, token, body, 200, version)
    assert not disabled["enabled"] and disabled["version"] != version
    write(h, path, token, body, 412, version)
    h.stop("functions")
    h.start_functions()
    assert current() == disabled
    assert h.sync(A, str(uuid4()), 404)["code"] == "partner_not_found"
    assert h.sync(A, key) == summary and h.fetches == {A: 1, B: 1}
    assert write(h, path, token, {"enabled": True}, 200, disabled["version"])["enabled"]
    print("009I TC-02 supplier denial, restart, conditional update and original replay passed")


def recover(h):
    token = operator(h, "Read.oem-b", "Recover.oem-b")
    before = h.count()
    h.fault = "exhaust"
    summary = h.sync(B, str(uuid4()))
    record = h.delivery(summary, "confirmation_unknown", minimum=4)
    assert record["automaticCycles"] == 3 and not record["autoEnabled"]
    h.fault = None
    path = "/deliveries/" + record["deliveryId"] + "/recoveries?partnerCode=oem-b"
    body = {"expectedAttempt": record["attempt"], "actionId": str(uuid4())}
    start, fetches = len(h.attempts), h.fetches.copy()
    write(h, path, operator(h, "Read.oem-b"), body, 403)
    write(h, path, token, dict(body, actorId=str(uuid4())), 400)
    assert write(h, path, token, dict(body, expectedAttempt=1), 409)["code"] == "stale_attempt"
    assert len(h.attempts) == start
    due = datetime.fromisoformat(record["nextEligibleAtUtc"])
    time.sleep(max(0, (due - datetime.now(timezone.utc)).total_seconds()) + 0.1)
    with ThreadPoolExecutor(2) as pool:
        replies = list(pool.map(lambda _: write(h, path, token, body, 200), range(2)))
    final = h.delivery(summary, "delivered")
    assert len(final["grants"]) == 1 and final["body"] == record["body"]
    assert replies[0] == replies[1] == write(h, path, token, body, 200)
    assert replies[0]["actionId"] == body["actionId"] and replies[0]["outcome"] == "granted"
    assert replies[0]["deliveryId"] == record["deliveryId"]
    changed = operator(h, "Read.oem-b", "Recover.oem-b")
    assert write(h, path, changed, body, 409)["code"] == "action_conflict"
    assert write(h, path, token, dict(body, expectedAttempt=2), 409)["code"] == "action_conflict"
    other = dict(body, expectedAttempt=final["attempt"], actionId=str(uuid4()))
    assert write(h, path, token, other, 409)["code"] == "recovery_ineligible"
    assert [x[:2] for x in h.attempts[start:]] == [("GET", 404), ("POST", 200)]
    assert h.fetches == fetches and h.count() == before + 1
    print("009I TC-07/08 one grant, lookup before exact replay, concurrent and terminal duplicates passed")
