using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Marks what a command changed as unsaved: the object and its scene (or the open prefab stage). Nothing is saved.</summary>
    internal static class SceneChanges
    {
        public static void MarkDirty(GameObject go)
        {
            EditorUtility.SetDirty(go);
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            EditorSceneManager.MarkSceneDirty(stage != null ? stage.scene : go.scene);
        }

        public static void MarkDirty(Component component)
        {
            EditorUtility.SetDirty(component);
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            EditorSceneManager.MarkSceneDirty(stage != null ? stage.scene : component.gameObject.scene);
        }

        /// <summary>For RenderSettings changes, which belong to the active scene.</summary>
        public static void MarkActiveSceneDirty() => EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
    }
}
