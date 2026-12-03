using NUnit.Framework;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>
    /// Builds the same small hierarchy in the active scene for every test and destroys it afterwards.
    /// (The Unity test runner gives EditMode tests a scratch scene and restores the user's scenes when it finishes.)
    ///   /UcliTestRoot  (SampleBehaviour)
    ///     /Hidden      (inactive)
    /// </summary>
    public abstract class SceneTestBase
    {
        protected GameObject Root;
        protected GameObject Hidden;
        protected SampleBehaviour Sample;

        [SetUp]
        public void CreateHierarchy()
        {
            SampleBehaviour.Counter = 0;
            Root = new GameObject("UcliTestRoot");
            Sample = Root.AddComponent<SampleBehaviour>();
            Hidden = new GameObject("Hidden");
            Hidden.transform.SetParent(Root.transform);
            Hidden.SetActive(false);
        }

        [TearDown]
        public void DestroyHierarchy()
        {
            Object.DestroyImmediate(Root);
        }
    }
}
