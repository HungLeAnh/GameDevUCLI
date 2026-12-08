"""Write tests/fixtures/bridge_manifest.json from the Editor's own bridge (`bridge.manifest`).

The manifest is the single source of truth for the wire contract: every wire type the bridge serves, the param keys its
handler reads and whether it answers `pending`. A C# test keeps the committed file equal to the Editor's tool table, and
tests/test_wire_contract.py checks every command's wire type and keys against it. Regenerate it whenever a handler is
added, removed or reads another key, with the Editor of a project that has this checkout's package open:

    python tools/write_manifest.py --project D:/path/to/UnityProject [--out FILE]
"""
from __future__ import annotations

import argparse
import json
import subprocess
import sys
from pathlib import Path

PACKAGE_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_OUT = PACKAGE_ROOT / "tests" / "fixtures" / "bridge_manifest.json"


def fetch_manifest(project: Path) -> list[dict]:
    command = [sys.executable, "-m", "ucli.cli", "--project", str(project), "--json", "call", "bridge.manifest"]
    done = subprocess.run(command, capture_output=True, cwd=PACKAGE_ROOT, text=True, encoding="utf-8")
    if done.returncode != 0:
        raise SystemExit(f"bridge.manifest failed (exit {done.returncode}): {done.stdout.strip() or done.stderr.strip()}")
    return json.loads(done.stdout)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--project", type=Path, required=True, help="Unity project whose Editor is open")
    parser.add_argument("--out", type=Path, default=DEFAULT_OUT)
    args = parser.parse_args()
    entries = sorted(fetch_manifest(args.project), key=lambda entry: entry["type"])
    args.out.write_text(json.dumps(entries, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"wrote {len(entries)} entries to {args.out}")


if __name__ == "__main__":
    main()
