"""rs/registry.json (embedded by the Rust build) must equal a fresh export of the command registry."""
import subprocess
import sys
from pathlib import Path

PACKAGE_ROOT = Path(__file__).resolve().parent.parent
EXPORTED = PACKAGE_ROOT / "rs" / "registry.json"


def test_the_committed_registry_json_matches_a_fresh_export():
    fresh = subprocess.run([sys.executable, str(PACKAGE_ROOT / "tools" / "export_registry.py"), "--stdout"],
                           capture_output=True, check=True, cwd=PACKAGE_ROOT).stdout.decode("utf-8")
    committed = EXPORTED.read_text(encoding="utf-8")
    assert committed == fresh, "rs/registry.json is stale: run `python tools/export_registry.py`"
