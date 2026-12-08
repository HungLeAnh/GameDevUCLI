using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>
    /// A scene with solid cubes for the `phys` tests; every object made here is destroyed after the test. The physics
    /// project settings are left exactly as found: a test that changes them puts the values back in its own TearDown,
    /// and this base then clears the dirty flag the change left (so no later save rewrites the file) and checks that
    /// the files on disk did not change.
    /// </summary>
    public abstract class PhysicsTestBase : SceneTestBase
    {
        private static readonly string[] SettingsFiles = { "ProjectSettings/DynamicsManager.asset", "ProjectSettings/Physics2DSettings.asset" };

        private readonly List<GameObject> _made = new List<GameObject>();
        private readonly Dictionary<string, byte[]> _settingsBytes = new Dictionary<string, byte[]>();
        private readonly Dictionary<string, bool> _settingsWereDirty = new Dictionary<string, bool>();

        [SetUp]
        public void RememberPhysicsSettingsFiles()
        {
            _settingsBytes.Clear();
            _settingsWereDirty.Clear();
            foreach (var path in SettingsFiles)
            {
                _settingsBytes[path] = File.Exists(path) ? File.ReadAllBytes(path) : null;
                var asset = SettingsAsset(path);
                _settingsWereDirty[path] = asset != null && EditorUtility.IsDirty(asset);
            }
        }

        [TearDown]
        public void LeavePhysicsSettingsFilesAsFound()
        {
            foreach (var path in SettingsFiles)
            {
                var asset = SettingsAsset(path);
                if (asset != null && !_settingsWereDirty[path]) EditorUtility.ClearDirty(asset);
                var now = File.Exists(path) ? File.ReadAllBytes(path) : null;
                var before = _settingsBytes[path];
                var same = before == null ? now == null : now != null && System.Linq.Enumerable.SequenceEqual(before, now);
                Assert.IsTrue(same, path + " changed on disk during the test");
            }
        }

        private static Object SettingsAsset(string path)
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath(path);
            return assets != null && assets.Length > 0 ? assets[0] : null;
        }

        [TearDown]
        public void DestroyMade()
        {
            foreach (var go in _made)
            {
                if (go != null) Object.DestroyImmediate(go);
            }
            _made.Clear();
        }

        protected static JObject P(string json) => JObject.Parse(json);

        protected static void AssertOk(UcliToolResult result) => Assert.IsTrue(result.IsSuccess, result.Error);

        /// <summary>A 1x1x1 cube with a BoxCollider at <paramref name="position"/>, with a Rigidbody when <paramref name="body"/>.</summary>
        protected GameObject Cube(string name, Vector3 position, bool body = false)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.position = position;
            if (body) go.AddComponent<Rigidbody>();
            _made.Add(go);
            return go;
        }

        protected GameObject Empty(string name)
        {
            var go = new GameObject(name);
            _made.Add(go);
            return go;
        }

        protected static float[] Floats(JToken array)
        {
            var values = new List<float>();
            foreach (var item in array) values.Add((float)item);
            return values.ToArray();
        }
    }
}
