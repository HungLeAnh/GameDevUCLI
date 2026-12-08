using System.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>One resolver finds GameObjects for every command: by name, path, id, tag, layer and component.</summary>
    public class TargetResolverTests : SceneTestBase
    {
        private static string Names(System.Collections.Generic.IEnumerable<GameObject> found) =>
            string.Join(",", found.Select(go => go.name).OrderBy(name => name));

        [Test]
        public void ByNameFindsActiveObjectsOnlyUnlessInactiveIsIncluded()
        {
            Assert.AreEqual("", Names(TargetResolver.Find("by_name", "Hidden", false)));
            Assert.AreEqual("Hidden", Names(TargetResolver.Find("by_name", "Hidden", true)));
        }

        [Test]
        public void ByPathMatchesTheFullPathAndATrailingPathSuffix()
        {
            Assert.AreEqual("Hidden", Names(TargetResolver.Find("by_path", "UcliTestRoot/Hidden", true)));
            Assert.AreEqual("Hidden", Names(TargetResolver.Find("by_path", "Hidden", true)));
            Assert.AreEqual("UcliTestRoot", Names(TargetResolver.Find("by_path", "UcliTestRoot", false)));
        }

        [Test]
        public void ByIdFindsTheObjectWithThatInstanceId()
        {
            var id = ObjectIds.Of(Root).ToString();

            Assert.AreEqual("UcliTestRoot", Names(TargetResolver.Find("by_id", id, false)));
            Assert.AreEqual("", Names(TargetResolver.Find("by_id", "not-a-number", false)));
        }

        [Test]
        public void ByTagFindsObjectsWithThatTagAndAnUnknownTagFindsNothing()
        {
            Root.tag = "Respawn";

            Assert.AreEqual("UcliTestRoot", Names(TargetResolver.Find("by_tag", "Respawn", false)));
            Assert.AreEqual("", Names(TargetResolver.Find("by_tag", "NoSuchTagAnywhere", false)));
        }

        [Test]
        public void ByLayerAcceptsALayerNameOrItsNumber()
        {
            Root.layer = LayerMask.NameToLayer("Water");

            Assert.AreEqual("UcliTestRoot", Names(TargetResolver.Find("by_layer", "Water", false)));
            Assert.AreEqual("UcliTestRoot", Names(TargetResolver.Find("by_layer", Root.layer.ToString(), false)));
        }

        [Test]
        public void ByComponentFindsObjectsCarryingTheComponentType()
        {
            Assert.AreEqual("UcliTestRoot", Names(TargetResolver.Find("by_component", "SampleBehaviour", false)));
            Assert.AreEqual("", Names(TargetResolver.Find("by_component", "NoSuchComponentType", false)));
        }

        [Test]
        public void AnUnknownSearchMethodSearchesByName()
        {
            Assert.AreEqual("UcliTestRoot", Names(TargetResolver.Find("by_by_component", "UcliTestRoot", false)));
        }

        [Test]
        public void TheMaximumLimitsTheNumberOfMatches()
        {
            var twin = new GameObject("UcliTestRoot");
            try
            {
                Assert.AreEqual(2, TargetResolver.Find("by_name", "UcliTestRoot", false).Count);
                Assert.AreEqual(1, TargetResolver.Find("by_name", "UcliTestRoot", false, 1).Count);
            }
            finally
            {
                Object.DestroyImmediate(twin);
            }
        }

        [Test]
        public void ATargetWithoutAMethodIsReadAsAnIdWhenItIsANumberElseAPathWhenItHasASlashElseAName()
        {
            Assert.AreSame(Root, TargetResolver.FindTarget(ObjectIds.Of(Root).ToString(), null));
            Assert.AreSame(Hidden, TargetResolver.FindTarget("UcliTestRoot/Hidden", null));
            Assert.AreSame(Root, TargetResolver.FindTarget("UcliTestRoot", null));
        }

        [Test]
        public void AnExplicitMethodIsHonouredAndInactiveObjectsAreFoundAsTargets()
        {
            Assert.AreSame(Hidden, TargetResolver.FindTarget("Hidden", "by_name"));
            Assert.IsNull(TargetResolver.FindTarget("Hidden", "by_tag"));
        }

        [Test]
        public void TheErrorForAMissingTargetNamesItAndTheMethod()
        {
            Assert.AreEqual("Target GameObject ('Nope') not found using method 'default'.", TargetResolver.NotFound("Nope", null));
            Assert.AreEqual("Target GameObject ('Nope') not found using method 'by_path'.", TargetResolver.NotFound("Nope", "by_path"));
        }

        [Test]
        public void ThePathOfANestedObjectIsItsAncestorsJoinedBySlashes()
        {
            Assert.AreEqual("UcliTestRoot/Hidden", TargetResolver.PathOf(Hidden));
        }
    }
}
