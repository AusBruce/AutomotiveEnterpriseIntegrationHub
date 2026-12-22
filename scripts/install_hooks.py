"""Activate the tracked hook without replacing or shadowing existing hooks."""
import os
from pathlib import Path
import subprocess

ROOT = Path(__file__).resolve().parents[1]


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT, text=True).strip()


def install():
    if Path(git("rev-parse", "--show-toplevel")).resolve() != ROOT:
        raise SystemExit("Run the installer from an AEIH clone.")
    hook = ROOT / ".githooks/pre-push"
    if not hook.is_file() or not os.access(hook, os.X_OK):
        raise SystemExit("Missing executable .githooks/pre-push. Check the checkout and file mode.")

    config = subprocess.run(["git", "config", "--show-scope", "--get-all", "core.hooksPath"],
                            cwd=ROOT, text=True, stdout=subprocess.PIPE)
    if config.returncode == 1:
        directory = ROOT / git("rev-parse", "--git-path", "hooks")
        if directory.exists():
            for existing in directory.iterdir():
                if not existing.name.endswith(".sample") and os.access(existing, os.X_OK):
                    raise SystemExit(f"Refusing to hide existing hook {existing}. Resolve manually.")
        git("config", "--local", "core.hooksPath", ".githooks")
    elif config.returncode or config.stdout.splitlines() != ["local\t.githooks"]:
        raise SystemExit("Conflicting core.hooksPath. Inspect git config --show-origin --get-all core.hooksPath.")

    if (ROOT / git("rev-parse", "--git-path", "hooks/pre-push")).resolve() != hook:
        raise SystemExit("Git did not select .githooks/pre-push. Inspect core.hooksPath.")
    print(f"Active repository hook: {hook}")


if __name__ == "__main__":
    install()
