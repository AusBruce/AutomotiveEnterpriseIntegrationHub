"""Owned native hosts, synthetic credentials and read-only provider probes for #9."""
import base64
import contextlib
import email.utils
import hmac
import http.client
import json
import os
from pathlib import Path
import secrets
import shutil
import signal
import socket
import sqlite3
import ssl
import subprocess
import threading
import time
from uuid import uuid4

from contracts import ROOT
import ops_contract
from proxy import Proxy, digest, request

A, B = "oem-a", "oem-b"
INVENTORY = "/api/v1/supplier-inventory"
BATCHES = INVENTORY + "/batches"
IP = "127.0.0.1"


def encode(value):
    return json.dumps(value, separators=(",", ":")).encode()


def base64key(key):
    return base64.b64encode(key).decode()


def jwt(key, tenant, roles, delegated=None):
    def part(value):
        return base64.urlsafe_b64encode(value).rstrip(b"=")
    claims = {"iss": f"https://login.microsoftonline.com/{tenant}/v2.0", "aud": "acceptance",
              "exp": int(time.time()) + 900, "idtyp": "app",
              "roles": ["Inventory.Sync." + partner for partner in roles]}
    if delegated:
        del claims["idtyp"]
        claims.update(delegated)
    body = part(encode({"alg": "HS256", "typ": "JWT"})) + b"." + part(encode(claims))
    return (body + b"." + part(hmac.digest(key, body, "sha256"))).decode()


def wait_for(probe, label, timeout=45):
    end = time.monotonic() + timeout
    while time.monotonic() < end:
        try:
            if value := probe():
                return value
        except (ConnectionError, TimeoutError, http.client.RemoteDisconnected):
            pass
        time.sleep(0.05)
    raise TimeoutError(label)


def port():
    with socket.socket() as listener:
        listener.bind((IP, 0))
        return listener.getsockname()[1]


def build(temp, env):
    # Mirror only tracked inputs. Never load a developer's settings or use a live package source.
    files = subprocess.check_output(["git", "ls-files", "-z", "src", "docs/openapi"], cwd=ROOT)
    for name in files.decode().split("\0"):
        if name.endswith((".cs", ".csproj", "/host.json", "/appsettings.json")) or name.startswith("docs/openapi/"):
            target = temp / name
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(ROOT / name, target)
    functions = temp / "src/AEIH.Functions"
    main = functions / "Program.cs"
    marker = "builder.Build().Run();"
    code = main.read_text()
    if code.count(marker) != 1:
        raise RuntimeError("Review the Functions composition root before applying the fixture")
    main.write_text(code.replace(marker, "await LocalFixture.ConfigureAsync(builder.Services);\n" + marker))
    shutil.copyfile(Path(__file__).with_name("LocalFixture.cs"), functions / "LocalFixture.cs")
    (temp / "NuGet.Config").write_text(
        '<configuration><packageSources><clear /></packageSources></configuration>')
    for project in ("AEIH.Functions", "AEIH.MockErp.Api"):
        subprocess.run(["dotnet", "build", "--nologo", "--disable-build-servers", "-m:1",
                        "-p:NuGetAudit=false", "-v:q"],
                       cwd=temp / "src" / project, env=env, check=True, timeout=120)
    return functions / "bin/Debug/net10.0"


class Backend:
    def __init__(self, temp):
        self.temp = temp
        self.db = temp / "erp.db"
        self.children = {}
        self.logs = []
        self.stack = contextlib.ExitStack()
        self.env = {k: os.environ[k] for k in ("PATH", "HOME", "DOTNET_ROOT", "NUGET_PACKAGES", "TMPDIR")
                    if k in os.environ}
        self.env.update(DOTNET_CLI_TELEMETRY_OPTOUT="1", FUNCTIONS_CORE_TOOLS_TELEMETRY_OPTOUT="1",
                        DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true", DOTNET_ENVIRONMENT="Development")
        self.blob_key = secrets.token_bytes(64)
        self.signing = secrets.token_bytes(32)
        self.tenant = str(uuid4())
        self.token = secrets.token_hex(32)
        self.invalid = secrets.token_hex(32)
        self.jwt = jwt(self.signing, self.tenant, (A, B))
        self.only_a = jwt(self.signing, self.tenant, (A,))
        self.canary = secrets.token_hex(16)
        self.sensitive = [self.token, self.invalid, self.jwt, self.only_a, self.canary,
                          base64key(self.blob_key), base64key(self.signing)]
        self.feeds = {p: (ROOT / "mocks" / p / "inventory.json").read_bytes() for p in (A, B)}
        self.fetches = {A: 0, B: 0}
        self.mode = 200
        self.entered = threading.Event()
        self.release = threading.Event()
        self.hold_oem = False
        self.attempts = []
        self.failed = []
        self.fault = None
        self.correlations = {}

    def applications(self):
        return build(self.temp, self.env), self.temp / "src/AEIH.MockErp.Api/bin/Debug/net10.0/AEIH.MockErp.Api.dll"

    def __enter__(self):
        try:
            self.worker, self.erp_app = self.applications()
            # Isolate runtime secret stores and Core Tools state from the developer's profile.
            self.env.update(HOME=str(self.temp), DOTNET_CLI_HOME=str(self.temp),
                            DOTNET_GENERATE_ASPNET_CERTIFICATE="false")
            self.cert, self.key = self.temp / "cert.pem", self.temp / "key.pem"
            subprocess.run(["openssl", "req", "-newkey", "rsa:2048", "-nodes", "-x509", "-days", "1",
                            "-subj", "/CN=localhost", "-addext", "subjectAltName=IP:127.0.0.1",
                            "-keyout", self.key, "-out", self.cert], check=True, stderr=subprocess.DEVNULL)
            self.tls = ssl.create_default_context(cafile=str(self.cert))
            self.pin = digest(ssl.PEM_cert_to_DER_cert(self.cert.read_text())).upper()
            self.blob_port = port()
            self.start("azurite", ["azurite-blob", "--silent", "--disableTelemetry", "--location", self.temp / "storage",
                                   "--blobHost", IP, "--blobPort", str(self.blob_port)],
                       {"AZURITE_ACCOUNTS": "acceptance:" + base64key(self.blob_key)})
            self.ready("azurite", lambda: socket.create_connection((IP, self.blob_port), 1))
            self.erp_port = port()
            self.start_erp()
            self.proxy = self.stack.enter_context(Proxy(self))
            self.origin = f"https://{IP}:{self.proxy.server_port}"
            self.func_port = port()
            self.start_functions()
            return self
        except BaseException:
            self.stack.close()
            raise

    def __exit__(self, *exc):
        self.stack.close()
        self.proxy.check()
        for log in self.logs:
            self.safe(log.read_bytes(), logs=log.name)
        print("TC-08 checked", len(self.logs), "host logs for credential, URL and payload leakage")

    def safe(self, data, logs=False):
        forbidden = self.sensitive + ["-----BEGIN PRIVATE KEY", "AccountKey=", "SharedKey acceptance:"]
        if logs:
            forbidden += ["Front Brake Pad", "Engine Oil Filter", "BRK-001", "FLT-002", "Bearer eyJ"]
        for index, value in enumerate(forbidden):
            if value.encode() in data:
                raise AssertionError(f"redaction gate failed in {logs or 'response'}, marker {index}")

    def start(self, name, args, overrides, cwd=None):
        log = self.temp / f"{name}-{len(self.logs)}.log"
        self.logs.append(log)
        with log.open("wb") as stream:
            child = subprocess.Popen(args, cwd=cwd or self.temp, env={**self.env, **overrides},
                                     stdout=stream, stderr=subprocess.STDOUT, start_new_session=True)
        self.children[name] = child
        self.stack.callback(self.stop, name)

    def stop(self, name):
        child = self.children.pop(name, None)
        if child is None:
            return
        with contextlib.suppress(ProcessLookupError):
            os.killpg(child.pid, signal.SIGTERM)
        try:
            child.wait(8)
        except subprocess.TimeoutExpired:
            os.killpg(child.pid, signal.SIGKILL)
            child.wait(5)
        # Core Tools can exit before the isolated worker.
        with contextlib.suppress(ProcessLookupError):
            os.killpg(child.pid, signal.SIGKILL)

    def ready(self, name, probe):
        def live():
            if self.children[name].poll() is not None:
                raise RuntimeError(f"{name} exited during startup")
            return probe()
        result = wait_for(live, name + " readiness")
        if isinstance(result, socket.socket):
            result.close()
        print(name, "ready", flush=True)

    def start_erp(self, restricted=False):
        self.stop("erp")
        config = {"Erp__DatabasePath": str(self.db), "Erp__Token": self.token, "Erp__Partners__0": A,
                  "Erp__Permissions__0": "read", "ASPNETCORE_ENVIRONMENT": "Development",
                  "Kestrel__Certificates__Default__Path": str(self.cert),
                  "Kestrel__Certificates__Default__KeyPath": str(self.key)}
        if not restricted:
            config.update(Erp__Partners__1=B, Erp__Permissions__1="write")
        self.start("erp", ["dotnet", self.erp_app,
                           "--urls", f"https://{IP}:{self.erp_port}"], config)
        self.ready("erp", lambda: self.erp("/api/v1/health") == {"status": "ok"})

    def start_functions(self, filtered=False):
        config = {
            "FUNCTIONS_WORKER_RUNTIME": "dotnet-isolated", "AZURE_FUNCTIONS_ENVIRONMENT": "Development",
            "AzureWebJobsSecretStorageType": "files", "AzureWebJobsStorage": "",
            "Authentication__TenantId": self.tenant, "Authentication__Audience": "acceptance",
            "Operations__Enabled": "true",
            "Operations__SettingsEnabled": "true",
            "Operations__Suppliers__oem-a__Enabled": "true",
            "Operations__Suppliers__oem-b__Enabled": "true",
            "FixtureSigningKey": base64key(self.signing), "FixturePin": self.pin,
            "FixtureTrace": str(self.temp / "artifacts.txt"),
            "FixtureBlobKey": base64key(self.blob_key), "FixturePort": str(self.blob_port),
            "Storage__ConnectionString": "UseDevelopmentStorage=true", "ErpDelivery__Enabled": "true",
            "ErpDelivery__CutoverUtc": "2020-01-01T00:00:00Z", "ErpDestination__Origin": self.origin,
            "ErpDestination__Token": self.token
        }
        if filtered:
            config["Oem__oem-a__AllowedLocations__0"] = "MEL"
            config["Oem__oem-a__AllowedLocations__1"] = "SYD"
        for partner in self.feeds:
            prefix = f"Oem__{partner}__"
            config[prefix + "Endpoint"] = f"{self.origin}/{partner}?probe={self.canary}"
            config[prefix + "RequestTimeout"] = "00:00:01"
            config[prefix + "TotalRequestTimeout"] = "00:00:06"
            config[prefix + "RetryBaseDelay"] = "00:00:00.050"
        self.start("functions", ["func", "start", "--no-build", "--port", str(self.func_port)],
                   config, self.worker)
        self.ready("functions", lambda: self.api("/api/health") == {"status": "ok"})

    def downstream(self):
        return http.client.HTTPSConnection(IP, self.erp_port, timeout=10, context=self.tls)

    def call(self, client, path, expected, token, body=None, key=None):
        headers = {"X-Correlation-ID": str(uuid4())}
        if token:
            headers["Authorization"] = "Bearer " + token
        if body is not None:
            headers.update({"Content-Type": "application/json", "Idempotency-Key": key})
        if path.endswith("/sync"):
            original = self.correlations.setdefault((path, key), headers["X-Correlation-ID"])
        status, response, data = request(client, path, headers, body)
        self.safe(data + str(response).encode())
        assert status == expected, f"{path} returned {status}, expected {expected}"
        assert response.get_content_type() == "application/json"
        result = json.loads(data)
        if path.startswith("/api/v1/operations/"):
            assert response["Cache-Control"] == "no-store"
            ops_contract.response(path, "get", status, result)
        if status >= 400:
            assert {"code", "message"} <= result.keys() <= {"code", "message", "correlationId", "syncId"}
            assert "BRK-001" not in str(result) and "http://" not in str(result)
        if status == 401:
            assert response["WWW-Authenticate"] == "Bearer"
        if path.endswith("/sync"):
            assert response["X-Correlation-ID"] == result["correlationId"]
            assert result["correlationId"] == original
            if status == 409:
                assert response["Retry-After"] == "5"
        elif path != "/api/health":
            assert response["X-Correlation-ID"] == headers["X-Correlation-ID"]
        return result

    def api(self, path, expected=200, token=None, **kwargs):
        return self.call(http.client.HTTPConnection(IP, self.func_port, timeout=15), path, expected,
                         self.jwt if token is None else token, **kwargs)

    def sync(self, partner, key, expected=200, token=None, body=b"{}"):
        self.sensitive.append(key)
        result = self.api(f"/api/v1/inventory/{partner}/sync", expected, token, key=key, body=body)
        if expected == 200:
            assert result["partnerCode"] == partner
        return result

    def erp(self, path, expected=200, token=None, **kwargs):
        return self.call(self.downstream(), path, expected, self.token if token is None else token, **kwargs)

    def post(self, body, expected=200):
        return self.erp(BATCHES, expected, body=body, key=json.loads(body)["deliveryId"])

    def receipt(self, record, expected=200):
        return self.erp("/api/v1/deliveries/" + record["deliveryId"], expected)

    def brake(self):
        items = self.erp(INVENTORY + "?partnerCode=oem-a&warehouseCode=MEL")["items"]
        assert len(items) == 1 and items[0]["sku"] == "BRK-001"
        return items[0]

    def sql(self, sql, args=()):
        with contextlib.closing(sqlite3.connect(self.db.as_uri() + "?mode=ro", uri=True)) as db:
            return db.execute(sql, args).fetchall()

    def inventory(self):
        return self.sql("SELECT * FROM SupplierInventory ORDER BY InventoryId")

    def other_rows(self):
        return self.sql("SELECT * FROM SupplierInventory WHERE PartnerCode!='oem-a' OR Sku!='BRK-001' ORDER BY InventoryId")

    def snapshot(self):
        return self.inventory(), self.sql("SELECT * FROM DeliveryReceipts ORDER BY DeliveryId")

    def count(self):
        return self.sql("SELECT count(*) FROM DeliveryReceipts")[0][0]

    def rows(self):
        return self.sql("SELECT PartnerCode,Sku,WarehouseCode,AvailableQuantity FROM SupplierInventory ORDER BY 1,2,3")

    def provenance(self):
        return self.sql("SELECT lower(LastSyncId),lower(LastDeliveryId) FROM SupplierInventory "
                        "WHERE PartnerCode='oem-a' AND Sku='BRK-001' AND WarehouseCode='MEL'")

    def blob(self, path, optional=False):
        # Azurite path-style Shared Key GET. No connection string on disk.
        path = "/acceptance/" + path
        date = email.utils.formatdate(usegmt=True)
        version = "2025-07-05"
        canonical = "GET" + "\n" * 12 + f"x-ms-date:{date}\nx-ms-version:{version}\n/acceptance{path}"
        signature = base64key(hmac.digest(self.blob_key, canonical.encode(), "sha256"))
        status, _, data = request(http.client.HTTPConnection(IP, self.blob_port, timeout=5), path, {
            "x-ms-date": date, "x-ms-version": version, "Authorization": "SharedKey acceptance:" + signature})
        if optional and status == 404:
            return None
        assert status == 200, f"Azurite GET returned {status}"
        return data

    def manifest(self, partner, key):
        return json.loads(self.blob(f"integration-runs/{partner}/{digest(key.encode())}.json"))

    def artifact(self, run, kind, container):
        identity = run["identity"]
        ref = run[kind]
        assert ref["attemptId"] in run["attempts"]
        sync, attempt = (value.replace("-", "") for value in (identity["syncId"], ref["attemptId"]))
        path = f"{identity['partnerCode']}/{sync}/{attempt}.json"
        data = self.blob(f"{container}/{path}")
        assert digest(data) == ref["sha256"]
        if kind == "snapshot":
            trace = (self.temp / "artifacts.txt").read_text().splitlines()
            raw = trace.index(f"/acceptance/raw-payloads/{path}")
            assert raw < trace.index(f"/acceptance/canonical-snapshots/{path}")
        return data

    def delivery(self, summary, state, minimum=0):
        path = f"integration-deliveries/mock-erp/{summary['partnerCode']}/{summary['syncId']}.json"

        def probe():
            self.proxy.check()
            record = json.loads(self.blob(path, optional=True) or b"{}")
            if record.get("state") == state and record["attempt"] >= minimum:
                return record
        return wait_for(probe, "delivery " + state)
