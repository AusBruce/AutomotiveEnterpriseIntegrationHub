"""Run as a bounded child process against a verified, extracted bundle only."""
from functools import partial
import http.client
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import re
import signal
import socket
import sys
import threading
from uuid import uuid4

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "backend"))
from acceptance import check_run
from hosts import A, B, Backend, IP
from operations import ROOT, operator
from proxy import request


class PackagedBackend(Backend):
    def __init__(self, sandbox, installed, fixture):
        super().__init__(sandbox)
        self.installed = installed
        self.fixture = fixture

    def applications(self):
        return self.installed / "functions", self.installed / "erp/AEIH.MockErp.Api.dll"

    def start(self, name, args, overrides, cwd=None):
        if name == "functions":
            overrides["DOTNET_STARTUP_HOOKS"] = str(self.fixture)
        if name == "erp":
            cwd = self.installed / "erp"
        super().start(name, args, overrides, cwd)


class Static(SimpleHTTPRequestHandler):
    def log_message(self, *args):
        pass


class InjectedFailure(Exception):
    pass


def frontend(folder, fail):
    handler = partial(Static, directory=str(folder))
    with ThreadingHTTPServer((IP, 0), handler) as server:
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            def get(path, expected=200):
                client = http.client.HTTPConnection(IP, server.server_port, timeout=5)
                status, _, data = request(client, path, {})
                assert status == expected
                return data
            if fail:
                get("/missing.html", 404)
                return
            page = get("/")
            assert page == (folder / "index.html").read_bytes()
            for asset in re.findall(r'(?:href|src)="(/assets/[^"]+)"', page.decode()):
                assert get(asset) == (folder / asset[1:]).read_bytes()
            get("/api/v1/operations/supplier-inventory", 404)
        finally:
            server.shutdown()
            thread.join(timeout=5)


def smoke(sandbox, installed, fixture, fail):
    with PackagedBackend(sandbox, installed, fixture) as h:
        ports = (h.blob_port, h.erp_port, h.func_port, h.proxy.server_port)
        (sandbox / "ports.tmp").write_text(" ".join(map(str, ports)))
        (sandbox / "ports.tmp").rename(sandbox / "ports")
        assert h.api("/api/health") == h.erp("/api/v1/health") == {"status": "ok"}
        reader = operator(h, "Read.oem-a")
        inventory = ROOT + "/supplier-inventory"
        h.api(inventory, 401, "")
        h.api(inventory + "?partnerCode=oem-b", 403, reader)
        h.sync(B, str(uuid4()), 403, h.only_a)
        assert h.fetches == {A: 0, B: 0} and h.count() == 0
        key = str(uuid4())
        result = h.sync(A, key, token=h.only_a)
        record = check_run(h, result, key, h.feeds[A])
        assert h.provenance() == [(result["syncId"], record["deliveryId"])]
        assert h.rows() == [(A, "BRK-001", "MEL", 50), (A, "FLT-002", "SYD", 120)]
        assert h.api(inventory, token=reader)["totalCount"] == 2
        before = h.snapshot()
        assert h.sync(A, key, token=h.only_a) == result
        assert h.snapshot() == before and h.count() == 1 and h.fetches == {A: 1, B: 0}
        assert h.sql("PRAGMA integrity_check") == [("ok",)] and not h.sql("PRAGMA foreign_key_check")
        h.start_erp()
        assert h.snapshot() == before and h.receipt(record)["syncId"] == result["syncId"]
        frontend(installed / "frontend", fail)
    for port in ports:
        with socket.socket() as check:
            check.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            check.bind((IP, port))
    if fail:
        raise InjectedFailure()
    print("Packaged smoke PASS")


if __name__ == "__main__":
    if not __debug__:
        raise SystemExit("Enable assertions")
    signal.signal(signal.SIGTERM, signal.default_int_handler)
    try:
        smoke(*map(Path, sys.argv[1:4]), sys.argv[4] == "fail")
    except InjectedFailure:
        print("Injected missing frontend asset")
        sys.exit(41)
