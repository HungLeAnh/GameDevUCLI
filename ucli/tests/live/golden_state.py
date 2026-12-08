"""The fixed Editor state that goldens are captured in and live tests compare in.

A golden can only be compared exactly if the Editor is in the same state when it is captured and when it is checked.
That state is:
  - the golden scene is the active scene: `Assets/__ucli_golden/GoldenScene.unity`, with a fixed asset GUID (its
    `.meta` is written before Unity creates the scene, so the GUID is the same in every session and project);
  - the Editor is in Edit mode and is not the focused application (the CLI runs from a terminal; an Editor that was
    just (re)started takes the focus, so `return_focus` gives it back to the window that had it before);
  - no test has run since the last domain reload (`tests.last_run` is null);
  - for `editor.windows` only: Unity's own `Default` window layout is loaded (`normalise_window_layout`), and the
    developer's layout is put back afterwards (`save_window_layout` / `restore_window_layout`).

The Editor is driven through a ucli that can still do it (`Ucli`): until the own bridge serves scene and exec
commands, that is a Dev checkout on the MCP for Unity path (`ucli_path`).
"""
from __future__ import annotations

import ctypes
import json
import os
import subprocess
import sys
import time
from dataclasses import dataclass
from pathlib import Path

SCRATCH = "Assets/__ucli_golden"
GOLDEN_SCENE_NAME = "GoldenScene"
GOLDEN_SCENE = f"{SCRATCH}/{GOLDEN_SCENE_NAME}.unity"
GOLDEN_SCENE_GUID = "ba02659f029b2f9429658a8a486abdb2"
STEP_TIMEOUT_SECONDS = 180
GOLDEN_MAIN_WINDOW = {"x": 0, "y": 40, "width": 1600, "height": 900}  # on the primary display of any machine
PACKAGE_ROOT = Path(__file__).resolve().parents[2]

SCENE_META = (
    "fileFormatVersion: 2\n"
    f"guid: {GOLDEN_SCENE_GUID}\n"
    "DefaultImporter:\n"
    "  externalObjects: {}\n"
    "  userData: \n"
    "  assetBundleName: \n"
    "  assetBundleVariant: \n"
)

# C# for `exec --unsafe` (layout APIs are partly internal: UnityEditor.WindowLayout.SaveWindowLayout).
_SAVE_LAYOUT = (
    'var layouts = typeof(UnityEditor.EditorWindow).Assembly.GetType("UnityEditor.WindowLayout"); '
    'System.Reflection.MethodInfo save = null; '
    'foreach (var m in layouts.GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public '
    '| System.Reflection.BindingFlags.NonPublic)) '
    '{{ var ps = m.GetParameters(); if (m.Name == "SaveWindowLayout" && ps.Length >= 1 && ps[0].ParameterType == typeof(string)) '
    '{{ save = m; break; }} }} '
    'var args = new object[save.GetParameters().Length]; args[0] = @"{path}"; '
    'for (int i = 1; i < args.Length; i++) args[i] = save.GetParameters()[i].HasDefaultValue ? save.GetParameters()[i].DefaultValue : null; '
    'save.Invoke(null, args); '
    'var r = UnityEditor.EditorGUIUtility.GetMainWindowPosition(); '
    'var focused = UnityEditor.EditorWindow.focusedWindow; '
    'return new System.Collections.Generic.Dictionary<string, object> {{ '
    '{{ "x", r.x }}, {{ "y", r.y }}, {{ "width", r.width }}, {{ "height", r.height }}, '
    '{{ "focused", focused == null ? null : focused.GetType().FullName }}, '
    '{{ "saved", System.IO.File.Exists(@"{path}") }} }};'
)
# The Default layout keeps the main window where it was (and maximised or not), and docked windows are placed inside
# it, so the main window is then moved to one fixed rectangle on the primary display.
_LOAD_DEFAULT_LAYOUT = (
    'var loaded = UnityEditor.EditorUtility.LoadWindowLayout('
    'UnityEditor.EditorApplication.applicationContentsPath + "/Resources/Layouts/Default.wlt"); '
    'UnityEditor.EditorGUIUtility.SetMainWindowPosition(new UnityEngine.Rect({x}f, {y}f, {width}f, {height}f)); '
    'return loaded;'
)
_RESTORE_LAYOUT = (
    'var loaded = UnityEditor.EditorUtility.LoadWindowLayout(@"{path}"); '
    'UnityEditor.EditorGUIUtility.SetMainWindowPosition(new UnityEngine.Rect({x}f, {y}f, {width}f, {height}f)); '
    'foreach (var w in UnityEngine.Resources.FindObjectsOfTypeAll<UnityEditor.EditorWindow>()) '
    '{{ if (w.GetType().FullName == "{focused}") {{ w.Focus(); break; }} }} '
    'return loaded;'
)
_NEW_UNTITLED_SCENE = (
    "UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.DefaultGameObjects, "
    "UnityEditor.SceneManagement.NewSceneMode.Single); return 1;"
)
_GUID_OF = 'return UnityEditor.AssetDatabase.AssetPathToGUID("{path}");'


class Ucli:
    """Runs the ucli CLI in a subprocess against one project; `ucli_path` puts another checkout's `ucli` first."""

    def __init__(self, project: Path, ucli_path: Path | None):
        self.project = project
        self.env = dict(os.environ)
        # `python -m` puts the working directory first on sys.path, so it must be the checkout that is meant to run.
        self.cwd = ucli_path if ucli_path is not None else PACKAGE_ROOT
        if ucli_path is not None:
            self.env["PYTHONPATH"] = str(ucli_path) + os.pathsep + self.env.get("PYTHONPATH", "")

    def run(self, argv: list[str], timeout: float | None = None) -> tuple[int, str]:
        command = [sys.executable, "-m", "ucli.cli", "--project", str(self.project), *argv]
        try:
            done = subprocess.run(command, capture_output=True, env=self.env, cwd=self.cwd,
                                  timeout=timeout or STEP_TIMEOUT_SECONDS)
        except subprocess.TimeoutExpired:
            return -1, f"<timed out after {timeout or STEP_TIMEOUT_SECONDS}s>\n"
        return done.returncode, done.stdout.decode("utf-8", errors="replace").replace("\r\n", "\n")

    def step(self, argv: list[str]) -> bool:
        code, out = self.run(argv)
        if code != 0:
            print(f"  step {' '.join(argv)} -> exit {code}: {out.strip()[:200]}", file=sys.stderr)
        return code == 0

    def exec_json(self, code: str):
        """The value a C# body returns (`exec --unsafe --json`)."""
        exit_code, out = self.run(["--json", "exec", "--unsafe", code])
        if exit_code != 0:
            raise RuntimeError(f"exec failed (exit {exit_code}): {out.strip()[:300]}")
        return json.loads(out)["result"]


def active_scene_path(ucli: Ucli) -> str:
    code, out = ucli.run(["--json", "scene", "active"])
    if code != 0:
        raise RuntimeError(f"cannot read the active scene: {out.strip()}")
    return json.loads(out)["path"]


def enter_golden_scene(ucli: Ucli) -> str:
    """Makes the golden scene (fixed GUID) the active scene; returns the scene that was active before."""
    original = active_scene_path(ucli)
    ucli.step(["asset", "folder", SCRATCH])
    meta = ucli.project / f"{GOLDEN_SCENE}.meta"
    meta.parent.mkdir(parents=True, exist_ok=True)
    meta.write_text(SCENE_META, encoding="utf-8", newline="\n")
    ucli.step(["scene", "create", GOLDEN_SCENE_NAME, "--path", SCRATCH])
    active = active_scene_path(ucli)
    guid = ucli.exec_json(_GUID_OF.format(path=GOLDEN_SCENE))
    if active != GOLDEN_SCENE or guid != GOLDEN_SCENE_GUID:
        raise RuntimeError(f"golden scene not set up: active {active!r}, guid {guid!r}")
    return original


def leave_golden_scene(ucli: Ucli, original: str) -> None:
    """Back to `original`; only a scene inside the scratch folder is ever saved; the scratch folder is deleted."""
    ucli.step(["prefab", "close", "--save"])
    active = active_scene_path(ucli)
    if active != original:
        if active.startswith(SCRATCH + "/"):
            ucli.step(["scene", "save"])
        if original:
            ucli.step(["scene", "load", original])
        else:  # the Editor started on an untitled scene: there is no file to load, so open a fresh one
            ucli.exec_json(_NEW_UNTITLED_SCENE)
    ucli.step(["asset", "delete", SCRATCH])


@dataclass
class SavedLayout:
    path: Path
    main_window: dict


def save_window_layout(ucli: Ucli, path: Path) -> SavedLayout:
    """The developer's window layout, main window rectangle and focused window, to put back afterwards."""
    state = ucli.exec_json(_SAVE_LAYOUT.format(path=path.as_posix()))
    if not state.get("saved"):
        raise RuntimeError(f"the window layout was not saved to {path}")
    return SavedLayout(path, state)


def normalise_window_layout(ucli: Ucli) -> None:
    """Loads Unity's own Default layout in a fixed main window: the same windows at the same places on every run."""
    if ucli.exec_json(_LOAD_DEFAULT_LAYOUT.format(**GOLDEN_MAIN_WINDOW)) is not True:
        raise RuntimeError("Unity's Default window layout did not load")


def restore_window_layout(ucli: Ucli, saved: SavedLayout) -> None:
    window = saved.main_window
    ucli.exec_json(_RESTORE_LAYOUT.format(path=saved.path.as_posix(), x=window["x"], y=window["y"],
                                          width=window["width"], height=window["height"],
                                          focused=window.get("focused") or ""))


# ---- OS focus (Windows) ---------------------------------------------------------------------------------------------

def foreground_window() -> int | None:
    """The window that has the OS focus now (Windows only; None elsewhere)."""
    if sys.platform != "win32":
        return None
    return ctypes.windll.user32.GetForegroundWindow() or None


def return_focus(window: int | None, attempts: int = 3) -> bool:
    """Gives the OS focus back to `window` (taken by an Editor that was just opened). Windows lets only the focused
    thread hand the focus on, so this briefly attaches to that thread's input; it never touches the Editor itself."""
    if sys.platform != "win32" or not window:
        return False
    user32, kernel32 = ctypes.windll.user32, ctypes.windll.kernel32
    user32.GetForegroundWindow.restype = ctypes.c_void_p
    for _ in range(attempts):
        focused = user32.GetForegroundWindow()
        if focused == window:
            return True
        focused_thread = user32.GetWindowThreadProcessId(ctypes.c_void_p(focused), None)
        own_thread = kernel32.GetCurrentThreadId()
        user32.AttachThreadInput(own_thread, focused_thread, True)
        user32.SetForegroundWindow(ctypes.c_void_p(window))
        user32.AttachThreadInput(own_thread, focused_thread, False)
        time.sleep(1)
    return user32.GetForegroundWindow() == window
