// Reference solve for T4, used only to validate the checker.
var s = UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/__bench/BenchAudio.unity",
    UnityEditor.SceneManagement.OpenSceneMode.Additive);
int removed = 0;
foreach (var root in s.GetRootGameObjects())
foreach (var src in root.GetComponentsInChildren<UnityEngine.AudioSource>(true)) {
    if (src.clip != null) continue;
    UnityEngine.Object.DestroyImmediate(src);
    removed++;
}
UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(s);
var saved = UnityEditor.SceneManagement.EditorSceneManager.SaveScene(s);
UnityEditor.SceneManagement.EditorSceneManager.CloseScene(s, true);
return removed + " saved=" + saved;
