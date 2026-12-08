using NUnit.Framework;
using UnityEditor;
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
        /// <summary>
        /// Unity can keep an import of the fixture script from before its assembly existed (Ucli.Tests.Fixtures only
        /// compiles when the package is testable): the component then has no script asset, and prefab and missing-
        /// reference tests fail with misleading errors ("Could not extract GUID"). Seen after an Editor restart.
        /// </summary>
        internal const string StaleFixtureImport =
            "Unity has not bound Tests/Fixtures/SampleBehaviour.cs to its class (a stale import from before the " +
            "Ucli.Tests.Fixtures assembly compiled): reimport Packages/com.gamedev.ucli/Tests/Fixtures and run again";

        protected GameObject Root;
        protected GameObject Hidden;
        protected SampleBehaviour Sample;

        [SetUp]
        public void CreateHierarchy()
        {
            SampleBehaviour.Counter = 0;
            Root = new GameObject("UcliTestRoot");
            Sample = Root.AddComponent<SampleBehaviour>();
            Assert.IsNotNull(MonoScript.FromMonoBehaviour(Sample)?.GetClass(), StaleFixtureImport);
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
