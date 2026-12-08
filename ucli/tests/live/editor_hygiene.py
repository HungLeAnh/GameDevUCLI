"""Leave the Editor the way live runs found it: no Play mode, no `Assets/UI Toolkit` that a run created.

Creating a PanelSettings asset (uitk commands, the uitk EditMode tests) makes Unity add `Assets/UI Toolkit` with its
default runtime theme. A run that did not find that folder removes it afterwards, through the Editor (AssetDatabase),
so no stale import is left. `ucli` is anything with `run(argv, timeout) -> (exit code, stdout)` (golden_state.Ucli).
"""
from __future__ import annotations

import json
from pathlib import Path

UI_TOOLKIT_FOLDER = "Assets/UI Toolkit"
LIVE_SCRATCH = "Assets/__ucli_live"
STOP_TIMEOUT_SECONDS = 60


def ui_toolkit_present(project: Path) -> bool:
    return (Path(project) / UI_TOOLKIT_FOLDER).exists()


def remove_ui_toolkit_if_new(ucli, project: Path, existed_before: bool) -> bool:
    """Deletes the folder when it was absent before the run and is there now. True when a delete was sent."""
    if existed_before or not ui_toolkit_present(project):
        return False
    ucli.run(["asset", "delete", UI_TOOLKIT_FOLDER])
    return True


def is_playing(ucli) -> bool:
    code, out = ucli.run(["--json", "status"], STOP_TIMEOUT_SECONDS)
    if code != 0:
        return False
    try:
        data = json.loads(out)
    except ValueError:
        return False
    return bool(((data.get("data") or data).get("editor") or {}).get("play_mode", {}).get("is_playing"))


def stop_play_mode(ucli) -> bool:
    """Stops Play mode when the Editor is in it (a failed or interrupted live test can leave it there). True when it stopped one."""
    if not is_playing(ucli):
        return False
    ucli.run(["editor", "stop"], STOP_TIMEOUT_SECONDS)
    return True


def new_untitled_scene_code(delete: str | None = None) -> str:
    """An `exec --unsafe` body that opens a fresh untitled scene (dropping the live test's scratch scene) and optionally
    deletes `delete`. It returns 0 and does nothing when any open scene is dirty and not under the live scratch folder:
    `NewScene(Single)` throws unsaved changes away, and those would be the developer's."""
    guard = (
        "for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++) { "
        "var open = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i); "
        f'if (open.isDirty && !open.path.StartsWith("{LIVE_SCRATCH}")) return 0; }} '
    )
    new_scene = ("UnityEditor.SceneManagement.EditorSceneManager.NewScene("
                 "UnityEditor.SceneManagement.NewSceneSetup.DefaultGameObjects, UnityEditor.SceneManagement.NewSceneMode.Single); ")
    remove = f'UnityEditor.AssetDatabase.DeleteAsset("{delete}"); ' if delete else ""
    return guard + new_scene + remove + "return 1;"
