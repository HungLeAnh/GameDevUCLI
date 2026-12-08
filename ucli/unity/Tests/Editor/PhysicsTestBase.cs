using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>A scene with solid cubes for the `phys` tests; every object made here is destroyed after the test.</summary>
    public abstract class PhysicsTestBase : SceneTestBase
    {
        private readonly List<GameObject> _made = new List<GameObject>();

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
