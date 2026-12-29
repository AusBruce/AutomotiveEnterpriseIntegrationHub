"""Two captured HTTPS feeds and a loopback-only fault proxy in front of Kestrel."""
import contextlib
import hashlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import ssl
import sys
import threading
import time


def digest(data):
    return hashlib.sha256(data).hexdigest()


def request(client, path, headers, body=None, method=None):
    with contextlib.closing(client):
        client.request(method or ("GET" if body is None else "POST"), path, body, headers)
        response = client.getresponse()
        return response.status, response.headers, response.read()


class Proxy(ThreadingHTTPServer):
    def __init__(self, host):
        super().__init__(("127.0.0.1", 0), Handler)
        self.host = host
        self.failed = False
        tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        tls.load_cert_chain(host.cert, host.key)
        self.socket = tls.wrap_socket(self.socket, server_side=True)
        self.thread = threading.Thread(target=self.serve_forever, daemon=True)

    def __enter__(self):
        self.thread.start()
        return self

    def __exit__(self, *exc):
        self.shutdown()
        self.server_close()
        self.thread.join()

    def handle_error(self, request, client_address):
        self.failed = type(sys.exception()).__name__  # never dump request paths or credentials

    def check(self):
        assert not self.failed, f"unexpected proxy request or failure ({self.failed})"


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def reply(self, status, data, headers):
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        for key in ("Retry-After", "X-Correlation-ID"):
            if key in headers:
                self.send_header(key, headers[key])
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        h = self.server.host
        if self.path.split("?")[0] in ("/api/v1/suppliers", "/api/v1/supplier-inventory"):
            assert self.headers["Authorization"] == "Bearer " + h.token
            if getattr(h, "query_fault", None):
                return self.reply(h.query_fault, h.canary.encode(), {"Retry-After": "1"})
            headers = {k: self.headers[k] for k in ("Authorization", "X-Correlation-ID")}
            status, response, data = request(h.downstream(), self.path, headers)
            return self.reply(status, data, response)
        if self.path.startswith("/api/v1/deliveries/"):
            return self.forward(None)
        partner = self.path.split("?")[0][1:]
        assert partner in h.feeds and self.path == f"/{partner}?probe={h.canary}"
        assert "Authorization" not in self.headers
        h.fetches[partner] += 1
        if h.hold_oem:
            h.hold_oem = False
            h.entered.set()
            assert h.release.wait(5)
        mode = h.mode if partner == "oem-a" else 200
        if mode == "timeout":
            time.sleep(1.5)
            return
        self.reply(mode, h.feeds[partner] if mode == 200 else b"{}", {"Retry-After": "0"} if mode == 429 else {})

    def do_POST(self):
        assert self.path == "/api/v1/supplier-inventory/batches"
        self.forward(self.rfile.read(int(self.headers["Content-Length"])))

    def forward(self, body):
        h = self.server.host
        assert self.headers["Authorization"] == "Bearer " + h.token
        uid = self.headers["Idempotency-Key"] if body else self.path.split("/")[-1]
        trace = self.headers["X-Correlation-ID"]
        drop = h.fault in ("lose", "lost_exhaust") and body is not None
        if h.fault == "throttle":
            # Known refusal. Retry-After exceeds one cycle's remaining budget.
            status, headers, data = 429, {"X-Correlation-ID": trace, "Retry-After": "16"}, b"{}"
        elif h.fault == "exhaust" or (h.fault == "lost_exhaust" and not body):
            status, headers, data = 503 if body else 403, {"X-Correlation-ID": trace}, b"{}"
        elif h.fault == "outage" or (h.fault == "lose" and not body):
            status, headers, data = 503, {"X-Correlation-ID": trace}, b"{}"
        else:
            headers = {k: self.headers[k] for k in ("Authorization", "X-Correlation-ID", "Idempotency-Key",
                                                     "Content-Type") if k in self.headers}
            status, headers, data = request(h.downstream(), self.path, headers, body)
        if drop:
            assert status == 200
            h.lost_receipt = json.loads(data)
            assert h.sql("SELECT PayloadHash FROM DeliveryReceipts WHERE lower(DeliveryId)=?", (uid,)) == [(digest(body),)]
        h.attempts.append((self.command, "lost" if drop else status, uid, trace, digest(body) if body else None))
        if drop:
            self.close_connection = True
            return
        self.reply(status, data, headers)
