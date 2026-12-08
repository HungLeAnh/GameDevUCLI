using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ucli.Tests
{
    /// <summary>
    /// The success paths of `scene create`, `scene save` and `scene load`, in scratch scenes under Assets/__ucli_live. Each test
    /// starts from a clean empty scene (SceneOpsTests covers the refusals) and uses file names of its own: recreating a scene
    /// at a path just deleted makes the Editor ask "modified externally", a dialog that blocks the run. Opening a saved scene
    /// adds it to the Editor's recently used scenes, which Unity keeps in UserSettings/EditorUserSettings.asset: each test
    /// leaves that list as it found it, so the project's file is not rewritten with scratch scenes.
    /// </summary>
    public class SceneOpsSuccessTests
    {
        private const string ScratchRoot = "Assets/__ucli_live";
        private const string RecentSceneKeyPrefix = "RecentlyUsedSceneGuid-";
        private string _folder;
        private Dictionary<string, string> _recentScenes;

        private static JObject P(string json) => JObject.Parse(json);

        [SetUp]
        public void CleanSceneAndFolder()
        {
            _recentScenes = RecentScenes();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (!AssetDatabase.IsValidFolder(ScratchRoot)) AssetDatabase.CreateFolder("Assets", "__ucli_live");
            var leaf = "__UcliSceneOps" + Guid.NewGuid().ToString("N").Substring(0, 8);
            AssetDatabase.CreateFolder(ScratchRoot, leaf);
            _folder = ScratchRoot + "/" + leaf;
        }

        [TearDown]
        public void RemoveFolder()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(_folder);
            if (AssetDatabase.IsValidFolder(ScratchRoot) && !Directory.EnumerateFileSystemEntries(ScratchRoot).Any(e => !e.EndsWith(".meta")))
            {
                AssetDatabase.DeleteAsset(ScratchRoot);
            }
            PutRecentScenesBack(_recentScenes);
            CollectionAssert.AreEquivalent(_recentScenes, RecentScenes(), "the Editor's recently used scenes were not put back");
        }

        private static SerializedObject EditorUserSettingsObject() =>
            new SerializedObject(Resources.FindObjectsOfTypeAll<EditorUserSettings>()[0]);

        private static Dictionary<string, string> RecentScenes()
        {
            var found = new Dictionary<string, string>();
            var map = EditorUserSettingsObject().FindProperty("m_ConfigSettings");
            for (var i = 0; i < map.arraySize; i++)
            {
                var key = map.GetArrayElementAtIndex(i).FindPropertyRelative("first").stringValue;
                if (key.StartsWith(RecentSceneKeyPrefix, StringComparison.Ordinal)) found[key] = EditorUserSettings.GetConfigValue(key);
            }
            return found;
        }

        // SetConfigValue(key, null) keeps the key with an empty value, so an entry the test added is removed from the map.
        private static void PutRecentScenesBack(Dictionary<string, string> before)
        {
            var settings = EditorUserSettingsObject();
            var map = settings.FindProperty("m_ConfigSettings");
            for (var i = map.arraySize - 1; i >= 0; i--)
            {
                var key = map.GetArrayElementAtIndex(i).FindPropertyRelative("first").stringValue;
                if (key.StartsWith(RecentSceneKeyPrefix, StringComparison.Ordinal) && !before.ContainsKey(key)) map.DeleteArrayElementAtIndex(i);
            }
            settings.ApplyModifiedPropertiesWithoutUndo();
            foreach (var pair in before)
            {
                if (EditorUserSettings.GetConfigValue(pair.Key) != pair.Value) EditorUserSettings.SetConfigValue(pair.Key, pair.Value);
            }
        }

        [Test]
        public void CreateMakesTheSceneFileAndOpensIt()
        {
            var result = SceneOps.Create(P("{\"name\":\"Made\",\"path\":\"" + _folder + "\"}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            var path = _folder + "/Made.unity";
            Assert.AreEqual(path, (string)result.Data["path"]);
            Assert.IsTrue(File.Exists(path), "the scene file was not written");
            Assert.AreEqual(path, SceneManager.GetActiveScene().path);
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty);
        }

        [Test]
        public void CreateRefusesAnExistingSceneFileAndLeavesItAlone()
        {
            Assert.IsTrue(SceneOps.Create(P("{\"name\":\"Twice\",\"path\":\"" + _folder + "\"}")).IsSuccess);
            var before = File.ReadAllBytes(_folder + "/Twice.unity");

            var second = SceneOps.Create(P("{\"name\":\"Twice\",\"path\":\"" + _folder + "\"}"));

            Assert.IsFalse(second.IsSuccess);
            StringAssert.Contains("already exists", second.Error);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_folder + "/Twice.unity"));
        }

        [Test]
        public void SaveWithAPathWritesTheActiveSceneThereAndRenamesIt()
        {
            var target = _folder + "/SavedAs.unity";

            var result = SceneOps.Save(P("{\"path\":\"" + target + "\"}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(target, (string)result.Data["path"]);
            Assert.AreEqual("SavedAs", (string)result.Data["name"]);
            Assert.IsTrue(File.Exists(target));
            Assert.AreEqual(target, SceneManager.GetActiveScene().path);
        }

        [Test]
        public void SaveWithoutAPathSavesTheOpenSceneAndClearsItsDirtyFlag()
        {
            Assert.IsTrue(SceneOps.Create(P("{\"name\":\"Open\",\"path\":\"" + _folder + "\"}")).IsSuccess);
            new GameObject("Added");
            Assert.IsTrue(EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene()));

            var result = SceneOps.Save(new JObject());

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(_folder + "/Open.unity", (string)result.Data["path"]);
            Assert.IsFalse(SceneManager.GetActiveScene().isDirty);
            StringAssert.Contains("Added", File.ReadAllText(_folder + "/Open.unity"));
        }

        [Test]
        public void LoadOpensASavedSceneByPath()
        {
            var path = _folder + "/Loaded.unity";
            Assert.IsTrue(SceneOps.Save(P("{\"path\":\"" + path + "\"}")).IsSuccess);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Assert.AreNotEqual(path, SceneManager.GetActiveScene().path);

            var result = SceneOps.Load(P("{\"path\":\"" + path + "\"}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(path, (string)result.Data["path"]);
            Assert.AreEqual("Loaded", (string)result.Data["name"]);
            Assert.AreEqual(path, SceneManager.GetActiveScene().path);
            Assert.AreEqual(1, SceneManager.sceneCount);
        }

        [Test]
        public void LoadAdditiveKeepsTheOpenSceneAndAddsTheOther()
        {
            var path = _folder + "/Extra.unity";
            Assert.IsTrue(SceneOps.Save(P("{\"path\":\"" + path + "\"}")).IsSuccess);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var result = SceneOps.Load(P("{\"path\":\"" + path + "\",\"additive\":true}"));

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(2, SceneManager.sceneCount);
            Assert.IsTrue(Enumerable.Range(0, SceneManager.sceneCount).Any(i => SceneManager.GetSceneAt(i).path == path));
        }
    }
}
