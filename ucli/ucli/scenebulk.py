"""`go match` and `comp ensure`: objects picked by a name pattern in one scene, in one bridge call.

Both run a generated C# body through the `exec` wire type, so they need nothing new in the Unity package.
A scene given with `--scene` that is not loaded is opened additively for the call and closed again
(`comp ensure` closes it only once saved). The C# answers JSON: `{"error": ...}` or the command's data.
"""
from __future__ import annotations

import json
import re

from . import runner
from .context import Context, Result, UcliError
from .execute import EXEC_WIRE_TYPE
from .output import format_result


def glob_regex(pattern: str) -> str:
    """`Enemy_*` -> `^Enemy_.*$`. Case-sensitive; `*` any run, `?` one character, everything else literal."""
    out = []
    for ch in pattern:
        out.append(".*" if ch == "*" else "." if ch == "?" else re.escape(ch))
    return "^" + "".join(out) + "$"


def cs_string(text: str) -> str:
    """A C# verbatim string literal holding `text`."""
    return '@"' + text.replace('"', '""') + '"'


# ---- shared C#: open the scene, collect the matches ---------------------------------------------

_PRELUDE = r"""
var scenePath = __SCENE__;
var rx = new System.Text.RegularExpressions.Regex(__REGEX__);
bool includeInactive = __INACTIVE__;
System.Func<string, string> q = s => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
System.Func<UnityEngine.Transform, string> pathOf = t => {
    var s = t.name; var p = t.parent;
    while (p != null) { s = p.name + "/" + s; p = p.parent; }
    return s;
};
UnityEngine.SceneManagement.Scene scene;
bool opened = false;
if (scenePath.Length == 0) scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
else {
    scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(scenePath);
    if (!scene.IsValid() || !scene.isLoaded) {
        if (!System.IO.File.Exists(scenePath)) return "{\"error\":" + q("no scene file " + scenePath) + "}";
        scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(scenePath,
            UnityEditor.SceneManagement.OpenSceneMode.Additive);
        opened = true;
    }
}
var hits = new System.Collections.Generic.List<UnityEngine.Transform>();
foreach (var root in scene.GetRootGameObjects())
    foreach (var t in root.GetComponentsInChildren<UnityEngine.Transform>(true))
        if (rx.IsMatch(t.name) && (includeInactive || t.gameObject.activeInHierarchy)) hits.Add(t);
"""


def _prelude(scene: str | None, pattern: str, inactive: bool) -> str:
    return (_PRELUDE.replace("__SCENE__", cs_string(scene or ""))
            .replace("__REGEX__", cs_string(glob_regex(pattern)))
            .replace("__INACTIVE__", "true" if inactive else "false"))


def _call(ctx: Context, code: str):
    reply = runner.call_tool(ctx, EXEC_WIRE_TYPE, {"code": code, "safety_checks": True})
    data = reply.get("data") or {}
    value = data.get("result") if isinstance(data, dict) else data
    try:
        parsed = json.loads(value) if isinstance(value, str) else value
    except ValueError as exc:
        raise UcliError(f"unexpected reply from the Editor: {str(value)[:200]}") from exc
    if isinstance(parsed, dict) and parsed.get("error"):
        raise UcliError(parsed["error"])
    return parsed


# ---- go match ------------------------------------------------------------------------------------

_MATCH = r"""
var has = __HAS__; var missing = __MISSING__;
System.Func<UnityEngine.Component, string, bool> isType = (c, n) =>
    c != null && (c.GetType().Name == n || c.GetType().FullName == n);
var rows = new System.Collections.Generic.List<string>();
foreach (var t in hits) {
    var comps = t.GetComponents<UnityEngine.Component>();
    if (has.Length > 0 && System.Array.FindIndex(comps, c => isType(c, has)) < 0) continue;
    if (missing.Length > 0 && System.Array.FindIndex(comps, c => isType(c, missing)) >= 0) continue;
    var names = new System.Collections.Generic.List<string>();
    foreach (var c in comps) names.Add(q(c == null ? "Missing" : c.GetType().Name));
    rows.Add("{\"path\":" + q(pathOf(t)) + ",\"componentTypes\":[" + string.Join(",", names.ToArray()) + "]"
             + ",\"activeInHierarchy\":" + (t.gameObject.activeInHierarchy ? "true" : "false") + "}");
}
if (opened) UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true);
return "[" + string.Join(",", rows.ToArray()) + "]";
"""


def match_code(pattern: str, scene: str | None, inactive: bool, has: str | None, missing: str | None) -> str:
    return _prelude(scene, pattern, inactive) + (_MATCH.replace("__HAS__", cs_string(has or ""))
                                                       .replace("__MISSING__", cs_string(missing or "")))


def run_match(ctx: Context, params: dict) -> Result:
    code = match_code(params["pattern"], params.get("scene"), bool(params.get("inactive")),
                      params.get("has"), params.get("missing"))
    objects = _call(ctx, code) or []
    return Result(True, format_result("go_list", objects, ctx) if objects else "no matches", objects)


# ---- comp ensure ---------------------------------------------------------------------------------

_ENSURE = r"""
var typeName = __TYPE__;
bool save = __SAVE__;
var setNames = new string[] { __SET_NAMES__ };
var setValues = new string[] { __SET_VALUES__ };
var inv = System.Globalization.CultureInfo.InvariantCulture;
var candidates = new System.Collections.Generic.List<System.Type>();
foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies()) {
    System.Type[] ts;
    try { ts = asm.GetTypes(); } catch (System.Reflection.ReflectionTypeLoadException e) { ts = e.Types; }
    foreach (var t in ts)
        if (t != null && typeof(UnityEngine.Component).IsAssignableFrom(t) && (t.Name == typeName || t.FullName == typeName))
            candidates.Add(t);
}
var unityOnes = candidates.FindAll(t => t.Namespace == "UnityEngine");
if (candidates.Count == 0) return "{\"error\":" + q("no component type " + typeName) + "}";
if (candidates.Count > 1 && unityOnes.Count != 1)
    return "{\"error\":" + q("ambiguous type " + typeName + ": " + string.Join(", ", candidates.ConvertAll(t => t.FullName).ToArray())) + "}";
var type = unityOnes.Count == 1 ? unityOnes[0] : candidates[0];
System.Func<string, float[]> nums = s => {
    var parts = s.Trim().TrimStart('[', '(').TrimEnd(']', ')').Split(',');
    var r = new float[parts.Length];
    for (int i = 0; i < parts.Length; i++) r[i] = float.Parse(parts[i].Trim(), inv);
    return r;
};
System.Func<string, System.Type, object> convert = (raw, target) => {
    var s = raw.Trim();
    if (s.Length > 1 && s[0] == '"' && s[s.Length - 1] == '"') s = s.Substring(1, s.Length - 2);
    if (target == typeof(bool)) return s == "true" || s == "1";
    if (target == typeof(int)) return int.Parse(s, inv);
    if (target == typeof(float)) return float.Parse(s, inv);
    if (target == typeof(double)) return double.Parse(s, inv);
    if (target == typeof(string)) return s;
    if (target.IsEnum) return System.Enum.Parse(target, s, true);
    var f = nums(s);
    if (target == typeof(UnityEngine.Vector2)) return new UnityEngine.Vector2(f[0], f[1]);
    if (target == typeof(UnityEngine.Vector3)) return new UnityEngine.Vector3(f[0], f[1], f[2]);
    if (target == typeof(UnityEngine.Vector4)) return new UnityEngine.Vector4(f[0], f[1], f[2], f[3]);
    if (target == typeof(UnityEngine.Vector2Int)) return new UnityEngine.Vector2Int((int)f[0], (int)f[1]);
    if (target == typeof(UnityEngine.Vector3Int)) return new UnityEngine.Vector3Int((int)f[0], (int)f[1], (int)f[2]);
    if (target == typeof(UnityEngine.Color)) return new UnityEngine.Color(f[0], f[1], f[2], f.Length > 3 ? f[3] : 1f);
    throw new System.ArgumentException("cannot make a " + target.Name + " from " + raw);
};
var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
var props = new System.Reflection.PropertyInfo[setNames.Length];
var fields = new System.Reflection.FieldInfo[setNames.Length];
var values = new object[setNames.Length];
for (int i = 0; i < setNames.Length; i++) {
    var p = type.GetProperty(setNames[i], System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
    if (p != null && p.CanWrite) props[i] = p;
    else fields[i] = type.GetField(setNames[i], flags);
    if (props[i] == null && fields[i] == null) return "{\"error\":" + q(type.Name + " has no settable " + setNames[i]) + "}";
    try { values[i] = convert(setValues[i], props[i] != null ? props[i].PropertyType : fields[i].FieldType); }
    catch (System.Exception e) { return "{\"error\":" + q(setNames[i] + ": " + e.Message) + "}"; }
}
var rows = new System.Collections.Generic.List<string>();
int added = 0, updated = 0, skipped = 0;
foreach (var t in hits) {
    var comps = t.GetComponents(type);
    string what;
    UnityEngine.Component c;
    if (comps.Length > 1) { skipped++; rows.Add(q(pathOf(t) + " skipped: " + comps.Length + " " + type.Name)); continue; }
    if (comps.Length == 0) { c = UnityEditor.Undo.AddComponent(t.gameObject, type); what = "added"; }
    else { c = comps[0]; UnityEditor.Undo.RecordObject(c, "ucli comp ensure"); what = "updated"; }
    if (c == null) { skipped++; rows.Add(q(pathOf(t) + " skipped: cannot add " + type.Name)); continue; }
    for (int i = 0; i < setNames.Length; i++) {
        if (props[i] != null) props[i].SetValue(c, values[i], null); else fields[i].SetValue(c, values[i]);
    }
    UnityEditor.EditorUtility.SetDirty(c);
    if (what == "added") added++; else updated++;
    var readBack = "";
    for (int i = 0; i < setNames.Length; i++) {
        var v = props[i] != null ? props[i].GetValue(c, null) : fields[i].GetValue(c);
        readBack += " " + setNames[i] + "=" + System.Convert.ToString(v, inv);
    }
    rows.Add(q(pathOf(t) + " " + what + readBack));
}
bool saved = false;
string note = "";
var sceneFile = scene.path ?? "";
if (added + updated > 0) UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
if (save) {
    if (sceneFile.Length == 0) note = "not saved: the scene has no file yet";
    else saved = UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
}
if (opened && (saved || added + updated == 0)) UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true);
else if (opened) note = "left open with unsaved changes (add --save)";
return "{\"type\":" + q(type.Name) + ",\"scene\":" + q(sceneFile) + ",\"matched\":" + hits.Count
    + ",\"added\":" + added + ",\"updated\":" + updated + ",\"skipped\":" + skipped
    + ",\"saved\":" + (saved ? "true" : "false") + ",\"note\":" + q(note)
    + ",\"objects\":[" + string.Join(",", rows.ToArray()) + "]}";
"""


def _flatten(values: dict, prefix: str = "") -> list[tuple[str, object]]:
    out = []
    for key, value in values.items():
        name = f"{prefix}{key}"
        if isinstance(value, dict):
            raise UcliError(f"--set {name}: comp ensure sets plain fields only (no dotted names)")
        out.append((name, value))
    return out


def ensure_code(type_name: str, pattern: str, scene: str | None, inactive: bool, sets: dict, save: bool) -> str:
    pairs = _flatten(sets or {})
    names = ", ".join(cs_string(name) for name, _ in pairs)
    values = ", ".join(cs_string(value if isinstance(value, str) else json.dumps(value)) for _, value in pairs)
    return _prelude(scene, pattern, inactive) + (_ENSURE.replace("__TYPE__", cs_string(type_name))
                                                        .replace("__SAVE__", "true" if save else "false")
                                                        .replace("__SET_NAMES__", names)
                                                        .replace("__SET_VALUES__", values))


def run_ensure(ctx: Context, params: dict) -> Result:
    code = ensure_code(params["type"], params["match"], params.get("scene"), bool(params.get("inactive")),
                       params.get("set") or {}, bool(params.get("save")))
    data = _call(ctx, code)
    lines = [f"/{line}" for line in data.get("objects", [])]
    summary = (f"{data['matched']} matched: {data['added']} added, {data['updated']} updated, "
               f"{data['skipped']} skipped; " + (f"saved {data['scene']}" if data["saved"] else "not saved"))
    if data.get("note"):
        summary += f" ({data['note']})"
    return Result(True, "\n".join(lines + [summary]), data)
