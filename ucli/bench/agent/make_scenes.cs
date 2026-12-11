// Builds the two benchmark scenes under Assets/__bench. Run once; the result is copied out as the pristine fixture.
// Written for the Editor's C# 6 evaluator: no local functions, no tuples.
System.IO.Directory.CreateDirectory("Assets/__bench");
var log = new System.Text.StringBuilder();
UnityEngine.SceneManagement.Scene target = default(UnityEngine.SceneManagement.Scene);

System.Func<string, UnityEngine.Transform, bool, UnityEngine.GameObject> Make = (name, parent, rect) => {
    var go = rect ? new UnityEngine.GameObject(name, typeof(UnityEngine.RectTransform)) : new UnityEngine.GameObject(name);
    if (parent != null) go.transform.SetParent(parent, false);
    else UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, target);
    return go;
};

// ---------- T1: BenchUI ----------
target = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
    UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Additive);
var canvas = Make("Canvas", null, true);
canvas.AddComponent<UnityEngine.Canvas>();
canvas.AddComponent<UnityEngine.UI.CanvasScaler>();
canvas.AddComponent<UnityEngine.UI.GraphicRaycaster>();
var panels = new System.Collections.Generic.Dictionary<string, UnityEngine.Transform>();
foreach (var p in new[] { "TopBar", "Shop", "Shop/Tabs", "Settings", "Settings/Audio", "Popup" }) {
    var parts = p.Split('/');
    var parent = parts.Length == 1 ? canvas.transform : panels[parts[0]];
    var go = Make(parts[parts.Length - 1], parent, true);
    go.AddComponent<UnityEngine.UI.Image>();
    panels[p] = go.transform;
}
// name | panel | hasImage (1/0) | active (1/0)
var buttons = new[] {
    "Btn_Home|TopBar|1|1", "Btn_Profile|TopBar|1|1", "Btn_Mail|TopBar|1|1", "Btn_Settings|TopBar|1|1", "Btn_Help|TopBar|0|1",
    "Btn_Buy_Gold|Shop|1|1", "Btn_Buy_Gem|Shop|0|1", "Btn_Buy_Energy|Shop|1|1", "Btn_Close_Shop|Shop|0|1",
    "Btn_Tab_Daily|Shop/Tabs|1|1", "Btn_Tab_Packs|Shop/Tabs|1|1", "Btn_Tab_Gems|Shop/Tabs|1|0",
    "Btn_Music|Settings/Audio|1|1", "Btn_Sfx|Settings/Audio|1|1", "Btn_Mute|Settings/Audio|0|0",
    "Btn_Language|Settings|1|1", "Btn_Support|Settings|1|1", "Btn_Logout|Settings|1|1",
    "Btn_Ok|Popup|1|1", "Btn_Cancel|Popup|1|1", "Btn_Retry|Popup|0|1", "Btn_Watch_Ad|Popup|1|1", "Btn_Skip|Popup|1|0",
    "Btn_Claim|Popup|1|1",
};
foreach (var b in buttons) {
    var f = b.Split('|');
    var go = Make(f[0], panels[f[1]], true);
    if (f[2] == "1") go.AddComponent<UnityEngine.UI.Image>();
    go.AddComponent<UnityEngine.UI.Button>();
    if (f[0] == "Btn_Close_Shop") Make("Icon", go.transform, true).AddComponent<UnityEngine.UI.Image>(); // image on a child only
    go.SetActive(f[3] == "1");
}
foreach (var deco in new[] { "Shop|Banner", "Popup|Frame", "TopBar|Avatar" }) {   // images without buttons
    var f = deco.Split('|');
    Make(f[1], panels[f[0]], true).AddComponent<UnityEngine.UI.Image>();
}
log.Append("ui saved=" + UnityEditor.SceneManagement.EditorSceneManager.SaveScene(target, "Assets/__bench/BenchUI.unity"));
UnityEditor.SceneManagement.EditorSceneManager.CloseScene(target, true);

// ---------- T2: BenchEnemies ----------
target = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
    UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Additive);
var wave1 = Make("Wave1", null, false);
var wave2 = Make("Wave2", null, false);
var flank = Make("Flank", wave2.transform, false);
for (int i = 1; i <= 13; i++) {
    var parent = i <= 6 ? wave1.transform : i <= 9 ? wave2.transform : i <= 12 ? flank.transform : null;
    var go = Make("Enemy_" + i.ToString("00"), parent, false);
    go.transform.localPosition = new UnityEngine.Vector3(i, 0, 0);
    if (i == 3) { var bc = go.AddComponent<UnityEngine.BoxCollider>(); bc.isTrigger = false; bc.size = UnityEngine.Vector3.one; }
    if (i == 8) go.AddComponent<UnityEngine.SphereCollider>();
    if (i == 13) go.SetActive(false);
}
Make("Ally_01", wave1.transform, false);
Make("Ally_02", wave1.transform, false);
Make("Ally_03", null, false);
Make("Ally_04", null, false);
Make("EnemySpawner", null, false).AddComponent<UnityEngine.BoxCollider>();
Make("enemy_14_lowercase", wave1.transform, false);
log.Append(" enemies saved=" + UnityEditor.SceneManagement.EditorSceneManager.SaveScene(target, "Assets/__bench/BenchEnemies.unity"));
UnityEditor.SceneManagement.EditorSceneManager.CloseScene(target, true);
return log.ToString();
