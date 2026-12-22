"""Exercise a real cancellation after packaging. Supply the private release store."""
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time


def interrupt(store):
    with tempfile.TemporaryDirectory(prefix="interrupt-") as parent:
        root = Path(parent)
        sentinel = root / "unrelated"
        sentinel.write_text("keep")
        with subprocess.Popen([sys.executable, "-B", "scripts/release_ci.py", "deploy", "--store", store],
                              env=dict(os.environ, TMPDIR=parent)) as child:
            try:
                deadline = time.monotonic() + 120
                while child.poll() is None and time.monotonic() < deadline:
                    ready = next(root.glob("sandbox-*/state/ports"), None)
                    if ready:
                        ports = list(map(int, ready.read_text().split()))
                        if len(ports) != 4:
                            raise RuntimeError("missing live service ports")
                        child.terminate()
                        break
                    time.sleep(0.05)
                else:
                    raise RuntimeError("sandbox did not reach Functions startup")
                if child.wait(timeout=50) != 143:
                    raise RuntimeError("expected cancellation exit 143")
            finally:
                if child.poll() is None:
                    child.terminate()
                    child.wait(timeout=50)
        if sentinel.read_text() != "keep" or list(root.glob("sandbox-*")):
            raise RuntimeError("cancellation cleanup failed")
        for port in ports:
            with socket.socket() as check:
                check.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
                check.bind(("127.0.0.1", port))
    print("PASS cancellation, ports released, private tree removed and sentinel preserved")


if __name__ == "__main__":
    interrupt(sys.argv[1])
