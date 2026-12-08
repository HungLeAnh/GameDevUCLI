"""Slice 9 live smoke: `gen` over ucli's own bridge.

Opt in with UCLI_LIVE=1 for the free, read-only checks (provider listings; they read whether a key exists, never its
value). The one test that calls a provider COSTS MONEY and also needs UCLI_LIVE_GEN=1: it generates the cheapest asset
the catalog has (CassetteAI sound effect on fal, about $0.01 per call, 1 second) into the scratch folder
Assets/__ucli_live, checks it was imported, and removes the folder again. It needs a fal key in UCLI_FAL_API_KEY,
MCPFORUNITY_FAL_API_KEY or the OS credential store. Never run it in CI or in a loop.
"""
import json
import os
import uuid

import pytest

from ucli import cli

SCRATCH = "Assets/__ucli_live"
CLEAN_UP = "UnityEditor.AssetDatabase.DeleteAsset(\"" + SCRATCH + "\"); return 1;"
CHEAPEST_AUDIO_MODEL = "cassetteai/sound-effects-generator"

pytestmark = [
    pytest.mark.live,
    pytest.mark.skipif(os.environ.get("UCLI_LIVE") != "1", reason="set UCLI_LIVE=1 with a Unity Editor open"),
]

paid = pytest.mark.skipif(os.environ.get("UCLI_LIVE_GEN") != "1",
                          reason="calls a paid provider: set UCLI_LIVE_GEN=1 as well (about $0.01 per run)")


def run(capsys, *argv):
    code = cli.main(list(argv))
    return code, capsys.readouterr().out


@pytest.mark.parametrize("family, count", [("image", 2), ("audio", 1), ("model", 2), ("import", 1)])
def test_a_provider_listing_names_every_provider_of_its_family(family, count, capsys):
    code, out = run(capsys, "--json", "gen", f"{family}-providers")
    assert code == 0, out
    providers = json.loads(out)["providers"]
    assert len(providers) == count
    assert all(set(p) == {"id", "kind", "configured", "capabilities"} for p in providers)


@paid
def test_one_paid_sound_effect_is_generated_imported_and_removed(capsys):
    folder = f"{SCRATCH}/Gen{uuid.uuid4().hex[:8]}"
    try:
        code, out = run(capsys, "--json", "gen", "audio", "a short soft click", "--provider", "fal",
                        "--model", CHEAPEST_AUDIO_MODEL, "--duration", "1", "--name", "live_click",
                        "--output-folder", folder)
        assert code == 0, out
        done = json.loads(out)
        assert done["state"] == "done"
        assert done["asset_path"].startswith(folder + "/live_click.")
        assert done["asset_guid"]
        code, out = run(capsys, "--json", "asset", "info", done["asset_path"])
        assert code == 0, out
    finally:
        cli.main(["exec", "--unsafe", CLEAN_UP])
