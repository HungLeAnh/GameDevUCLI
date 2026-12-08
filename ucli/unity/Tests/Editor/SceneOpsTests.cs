using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`scene active|list|build|load|save|create` and the hierarchy read behind `scene tree`.</summary>
    public class SceneOpsTests : SceneTestBase
    {
        private static JObject P(string json) => JObject.Parse(json);

        [Test]
        public void ActiveAnswersTheSceneFieldsTheGoldenShows()
        {
            var result = SceneOps.Active(new JObject());

            Assert.IsTrue(result.IsSuccess, result.Error);
            CollectionAssert.AreEqual(new[] { "name", "path", "buildIndex", "isDirty", "isLoaded", "rootCount" },
                ((JObject)result.Data).Properties().Select(p => p.Name).ToArray());
            Assert.IsTrue((bool)result.Data["isLoaded"]);
            Assert.GreaterOrEqual((int)result.Data["rootCount"], 1);
        }

        [Test]
        public void ListAnswersOneEntryPerOpenSceneMarkingTheActiveOne()
        {
            var result = SceneOps.List(new JObject());

            Assert.IsTrue(result.IsSuccess, result.Error);
            var scenes = (JArray)result.Data["scenes"];
            Assert.AreEqual(EditorSceneManager.sceneCount, scenes.Count);
            CollectionAssert.AreEqual(new[] { "name", "path", "buildIndex", "isLoaded", "isDirty", "isActive", "rootCount" },
                ((JObject)scenes[0]).Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual(1, scenes.Count(s => (bool)s["isActive"]));
        }

        [Test]
        public void BuildListsTheBuildSettingsScenesWithTheirIndexInTheList()
        {
            var original = EditorBuildSettings.scenes;
            try
            {
                EditorBuildSettings.scenes = new[]
                {
                    new EditorBuildSettingsScene("Assets/UcliA.unity", true),
                    new EditorBuildSettingsScene("Assets/UcliB.unity", false),
                };

                var data = (JArray)SceneOps.Build(new JObject()).Data;

                Assert.AreEqual(2, data.Count);
                CollectionAssert.AreEqual(new[] { "path", "guid", "enabled", "buildIndex" }, ((JObject)data[0]).Properties().Select(p => p.Name).ToArray());
                Assert.AreEqual("Assets/UcliB.unity", (string)data[1]["path"]);
                Assert.IsFalse((bool)data[1]["enabled"]);
                Assert.AreEqual(1, (int)data[1]["buildIndex"]);
            }
            finally
            {
                EditorBuildSettings.scenes = original;
            }
        }

        [Test]
        public void LoadOfAMissingFileSaysSoTheGoldenWay()
        {
            var result = SceneOps.Load(P("{\"path\":\"Assets/__ucli_golden/NoSuchScene.unity\"}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("Scene file not found at 'Assets/__ucli_golden/NoSuchScene.unity'.", result.Error);
        }

        [Test]
        public void LoadWithoutAPathNameOrBuildIndexNamesWhatIsNeeded()
        {
            var result = SceneOps.Load(new JObject());

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("path", result.Error);
        }

        [Test]
        public void LoadOfABuildIndexOutOfRangeSaysTheRange()
        {
            var result = SceneOps.Load(P("{\"buildIndex\":9999}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("9999", result.Error);
        }

        [Test]
        public void LoadRefusesToDiscardUnsavedChanges()
        {
            Assert.IsTrue(EditorSceneManager.GetActiveScene().isDirty || (Root != null && EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene())));
            var path = AssetDatabase.GetAllAssetPaths().FirstOrDefault(p => p.EndsWith(".unity"));
            if (path == null) Assert.Ignore("the project has no scene to load");

            var result = SceneOps.Load(P("{\"path\":\"" + path + "\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("unsaved changes", result.Error);
        }

        [Test]
        public void CreateRefusesToReplaceASceneWithUnsavedChanges()
        {
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());

            var result = SceneOps.Create(P("{\"name\":\"UcliNeverMade\",\"path\":\"Assets/__ucli_live\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("unsaved changes", result.Error);
            Assert.IsFalse(System.IO.File.Exists("Assets/__ucli_live/UcliNeverMade.unity"));
        }

        [Test]
        public void SaveOfAnUntitledSceneWithoutAPathExplainsWhatIsNeeded()
        {
            if (!string.IsNullOrEmpty(EditorSceneManager.GetActiveScene().path)) Assert.Ignore("the test scene has a file");

            var result = SceneOps.Save(new JObject());

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("untitled", result.Error);
        }

        // ---- hierarchy (behind `scene tree`) ----

        [Test]
        public void TheHierarchyListsRootsWithTheirChildrenToTheDepth()
        {
            var result = SceneOps.Hierarchy(P("{\"depth\":2,\"pageSize\":500}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            var root = ((JArray)result.Data["nodes"]).First(n => (string)n["name"] == "UcliTestRoot");
            Assert.AreEqual(ObjectIds.Of(Root), (int)root["instanceID"]);
            Assert.IsTrue((bool)root["activeSelf"]);
            CollectionAssert.AreEqual(new[] { "Transform", "SampleBehaviour" }, root["componentTypes"].Select(t => (string)t).ToArray());
            Assert.AreEqual(1, (int)root["childCount"]);
            Assert.AreEqual("Hidden", (string)root["children"][0]["name"]);
            Assert.IsFalse((bool)root["children"][0]["activeSelf"]);
        }

        [Test]
        public void TheHierarchyAtDepthOneLeavesChildrenOut()
        {
            var result = SceneOps.Hierarchy(P("{\"depth\":1,\"pageSize\":500}"));

            var root = ((JArray)result.Data["nodes"]).First(n => (string)n["name"] == "UcliTestRoot");
            Assert.AreEqual(1, (int)root["childCount"]);
            Assert.AreEqual(0, root["children"].Count());
        }

        [Test]
        public void TheHierarchyFromARootPathStartsThere()
        {
            var result = SceneOps.Hierarchy(P("{\"root\":\"UcliTestRoot\",\"depth\":2,\"pageSize\":500}"));

            var nodes = (JArray)result.Data["nodes"];
            Assert.AreEqual(1, nodes.Count);
            Assert.AreEqual("UcliTestRoot", (string)nodes[0]["name"]);
            Assert.AreEqual("Hidden", (string)nodes[0]["children"][0]["name"]);
        }

        [Test]
        public void TheHierarchyFromAMissingRootNamesIt()
        {
            var result = SceneOps.Hierarchy(P("{\"root\":\"No/Such/Path\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("No/Such/Path", result.Error);
        }

        [Test]
        public void ALongLevelIsTruncatedToThePageSizeAndSaysHowManyWereLeftOut()
        {
            var extra = Enumerable.Range(0, 4).Select(i => new GameObject("UcliExtra" + i)).ToList();
            try
            {
                var result = SceneOps.Hierarchy(P("{\"depth\":1,\"pageSize\":1}"));

                Assert.AreEqual(1, result.Data["nodes"].Count());
                Assert.IsTrue((bool)result.Data["truncated"]);
                Assert.GreaterOrEqual((int)result.Data["total"], 5);
            }
            finally
            {
                extra.ForEach(Object.DestroyImmediate);
            }
        }

        [Test]
        public void ThePageSizeIsOneBudgetForTheWholeTreeNotOnePerLevel()
        {
            var parent = new GameObject("UcliWide");
            for (var i = 0; i < 5; i++) new GameObject("Child" + i).transform.SetParent(parent.transform);
            try
            {
                var result = SceneOps.Hierarchy(P("{\"root\":\"UcliWide\",\"depth\":2,\"pageSize\":3}"));

                Assert.IsTrue(result.IsSuccess, result.Error);
                var node = (JObject)result.Data["nodes"][0];
                Assert.AreEqual(2, node["children"].Count(), "the root spends one of the three");
                Assert.AreEqual(3, (int)node["moreChildren"]);
                Assert.IsFalse((bool)result.Data["truncated"]);
            }
            finally
            {
                Object.DestroyImmediate(parent);
            }
        }
    }
}
