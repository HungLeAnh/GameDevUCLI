using System.Collections.Generic;
using System.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Keeps `test.run` from touching a developer's scenes. The Test Runner asks to save dirty scenes before a run (a dialog
    /// that would block the Editor), so ucli used to save them first; that re-serialised a game scene in a consumer
    /// project. Now only scenes inside ucli's scratch folders are saved; any other dirty scene stops the run with an error.
    /// </summary>
    internal static class TestRunGuard
    {
        /// <summary>An error naming the first dirty scene that is not ucli's own; null when the run may start.</summary>
        public static string Problem(IEnumerable<OpenSceneInfo> scenes)
        {
            foreach (var scene in scenes)
            {
                if (!scene.IsDirty || ScratchPaths.IsScratch(scene.Path)) continue;
                var name = string.IsNullOrEmpty(scene.Path) ? "an untitled scene" : $"'{scene.Path}'";
                return $"Open scene {name} has unsaved changes and test.run does not save your scenes. Save or discard them, then run the tests again.";
            }
            return null;
        }

        /// <summary>The dirty scenes inside ucli's scratch folders: the only ones a test run saves.</summary>
        public static IReadOnlyList<string> ScenesToSave(IEnumerable<OpenSceneInfo> scenes) =>
            scenes.Where(scene => scene.IsDirty && ScratchPaths.IsScratch(scene.Path)).Select(scene => scene.Path).ToList();
    }
}
