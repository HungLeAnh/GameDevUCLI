// Reference solve for T2, used only to validate the checker.
var s = UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/__bench/BenchEnemies.unity",
    UnityEditor.SceneManagement.OpenSceneMode.Additive);
int n = 0;
foreach (var root in s.GetRootGameObjects())
foreach (var t in root.GetComponentsInChildren<UnityEngine.Transform>(true)) {
    if (!t.name.StartsWith("Enemy_")) continue;
    var bc = t.GetComponent<UnityEngine.BoxCollider>();
    if (bc == null) bc = t.gameObject.AddComponent<UnityEngine.BoxCollider>();
    bc.isTrigger = true; bc.size = new UnityEngine.Vector3(1, 2, 1); n++;
}
UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(s);
var saved = UnityEditor.SceneManagement.EditorSceneManager.SaveScene(s);
UnityEditor.SceneManagement.EditorSceneManager.CloseScene(s, true);
return n + " saved=" + saved;
