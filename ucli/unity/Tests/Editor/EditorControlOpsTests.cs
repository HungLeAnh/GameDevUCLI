using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`editor state|play|stop|pause|undo|redo|selection|tool|windows`.</summary>
    public class EditorControlOpsTests : SceneTestBase
    {
        private static JObject P(string json) => JObject.Parse(json);

        [Test]
        public void StateIsTheStatusSnapshot()
        {
            var result = EditorControlOps.State(new JObject());

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(StatusOps.SchemaVersion, (string)result.Data["schema_version"]);
            Assert.IsNotNull(result.Data["editor"]["active_scene"]);
        }

        // ---- tool ----

        [Test]
        public void ToolSetsTheActiveToolCaseInsensitivelyAndSaysSo()
        {
            var before = Tools.current;
            try
            {
                var result = EditorControlOps.Tool(P("{\"toolName\":\"rotate\"}"));

                Assert.IsTrue(result.IsSuccess, result.Error);
                Assert.AreEqual(Tool.Rotate, Tools.current);
                Assert.AreEqual("Set active tool to 'Rotate'.", result.Message);
                Assert.IsNull(result.Data);
            }
            finally
            {
                Tools.current = before;
            }
        }

        [TestCase("Nonsense")]
        [TestCase("None")]
        [TestCase("Custom")]
        public void ToolRefusesWhatIsNotAStandardTool(string name)
        {
            var result = EditorControlOps.Tool(P("{\"toolName\":\"" + name + "\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains(name, result.Error);
        }

        [Test]
        public void ToolWithoutANameNamesTheKey()
        {
            var result = EditorControlOps.Tool(new JObject());

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("toolName", result.Error);
        }

        // ---- undo / redo ----

        [Test]
        public void UndoTakesBackTheLastGroupAndNamesItAndTheNextOne()
        {
            Undo.IncrementCurrentGroup();
            var probe = new GameObject("UcliUndoProbe");
            Undo.RegisterCreatedObjectUndo(probe, "Create UcliUndoProbe");

            var result = EditorControlOps.Undo(new JObject());

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("Create UcliUndoProbe", (string)result.Data["undone_group"]);
            CollectionAssert.AreEqual(new[] { "undone_group", "next_group" }, ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            Assert.IsNull(GameObject.Find("UcliUndoProbe"));
            Assert.AreEqual("Undid: Create UcliUndoProbe", result.Message);
        }

        [Test]
        public void RedoPutsItBackAndNamesTheCurrentGroup()
        {
            Undo.IncrementCurrentGroup();
            var probe = new GameObject("UcliUndoProbe");
            Undo.RegisterCreatedObjectUndo(probe, "Create UcliUndoProbe");
            EditorControlOps.Undo(new JObject());

            var result = EditorControlOps.Redo(new JObject());
            var back = GameObject.Find("UcliUndoProbe");
            try
            {
                Assert.IsTrue(result.IsSuccess, result.Error);
                Assert.AreEqual("Create UcliUndoProbe", (string)result.Data["current_group"]);
                Assert.IsNotNull(back);
            }
            finally
            {
                if (back != null) Object.DestroyImmediate(back);
            }
        }

        // ---- play / pause / stop (against a recording seam: the real ones change the Editor's mode) ----

        private sealed class RecordingPlayMode : IPlayModeControl
        {
            public bool IsPlaying { get; set; }
            public bool IsPaused { get; set; }
        }

        [Test]
        public void PlayStartsPlayModeOnce()
        {
            var mode = new RecordingPlayMode();

            Assert.AreEqual("Entered play mode.", EditorControlOps.Play(mode).Message);
            Assert.IsTrue(mode.IsPlaying);
            mode.IsPlaying = true;
            Assert.AreEqual("Already in play mode.", EditorControlOps.Play(mode).Message);
        }

        [Test]
        public void StopLeavesPlayModeAndIsHarmlessWhenNotPlaying()
        {
            var mode = new RecordingPlayMode { IsPlaying = true };

            Assert.AreEqual("Exited play mode.", EditorControlOps.Stop(mode).Message);
            Assert.IsFalse(mode.IsPlaying);
            Assert.AreEqual("Already stopped (not in play mode).", EditorControlOps.Stop(mode).Message);
        }

        [Test]
        public void PauseTogglesWhilePlayingAndFailsOtherwise()
        {
            var mode = new RecordingPlayMode();
            var notPlaying = EditorControlOps.Pause(mode);
            Assert.IsFalse(notPlaying.IsSuccess);
            StringAssert.Contains("Not in play mode", notPlaying.Error);

            mode.IsPlaying = true;
            Assert.AreEqual("Game paused.", EditorControlOps.Pause(mode).Message);
            Assert.AreEqual("Game resumed.", EditorControlOps.Pause(mode).Message);
        }

        // ---- selection ----

        [Test]
        public void SelectionDescribesWhatIsSelectedTheGoldenWay()
        {
            var before = Selection.objects;
            try
            {
                Selection.activeGameObject = Root;

                var result = EditorControlOps.Selection(new JObject());

                Assert.IsTrue(result.IsSuccess, result.Error);
                CollectionAssert.AreEqual(
                    new[] { "activeObject", "activeGameObject", "activeTransform", "activeInstanceID", "count", "objects", "gameObjects", "assetGUIDs" },
                    ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
                Assert.AreEqual("UcliTestRoot", (string)result.Data["activeGameObject"]);
                Assert.AreEqual(ObjectIds.Of(Root), (int)result.Data["activeInstanceID"]);
                Assert.AreEqual(1, (int)result.Data["count"]);
                Assert.AreEqual("UnityEngine.GameObject", (string)result.Data["objects"][0]["type"]);
                CollectionAssert.AreEqual(new[] { "name", "instanceID" }, ((JObject)result.Data["gameObjects"][0]).Properties().Select(p => p.Name).ToArray());
            }
            finally
            {
                Selection.objects = before;
            }
        }

        [Test]
        public void SelectionWithNothingSelectedHasNullNamesAndZeroId()
        {
            var before = Selection.objects;
            try
            {
                Selection.objects = new Object[0];

                var data = (JObject)EditorControlOps.Selection(new JObject()).Data;

                Assert.AreEqual(JTokenType.Null, data["activeObject"].Type);
                Assert.AreEqual(0, (int)data["activeInstanceID"]);
                Assert.AreEqual(0, (int)data["count"]);
            }
            finally
            {
                Selection.objects = before;
            }
        }

        // ---- windows ----

        [Test]
        public void WindowsListsTheOpenEditorWindowsWithTheirRectangles()
        {
            var window = EditorWindow.CreateInstance<UcliProbeWindow>();
            try
            {
                var data = (JArray)EditorControlOps.Windows(new JObject()).Data;

                var entry = data.FirstOrDefault(w => (string)w["typeName"] == typeof(UcliProbeWindow).FullName);
                Assert.IsNotNull(entry);
                CollectionAssert.AreEqual(new[] { "title", "typeName", "isFocused", "position", "instanceID" },
                    ((JObject)entry).Properties().Select(p => p.Name).ToArray());
                CollectionAssert.AreEqual(new[] { "x", "y", "width", "height" },
                    ((JObject)entry["position"]).Properties().Select(p => p.Name).ToArray());
                Assert.AreEqual(ObjectIds.Of(window), (int)entry["instanceID"]);
            }
            finally
            {
                Object.DestroyImmediate(window);
            }
        }

        public class UcliProbeWindow : EditorWindow
        {
        }
    }
}
