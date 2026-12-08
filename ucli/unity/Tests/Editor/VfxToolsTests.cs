using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>The `vfx.*` wire types, and what the VFX Graph commands do in a project without the package.</summary>
    public class VfxToolsTests
    {
        private const string Package = "com.unity.visualeffectgraph";

        private static BridgeToolTable Table()
        {
            var table = new BridgeToolTable();
            VfxTools.Register(table);
            return table;
        }

        [Test]
        public void AllSixtyTwoCommandsAreRegisteredUnderVfxDotItsName()
        {
            var types = Table().Entries.Select(entry => entry.WireType).ToList();

            Assert.AreEqual(62, types.Count);
            Assert.AreEqual(18, types.Count(type => type.StartsWith("vfx.particle-")));
            Assert.AreEqual(23, types.Count(type => type.StartsWith("vfx.vfx-")));
            Assert.AreEqual(13, types.Count(type => type.StartsWith("vfx.line-")));
            Assert.AreEqual(8, types.Count(type => type.StartsWith("vfx.trail-")));
        }

        [Test]
        public void EveryCommandReadsTheTargetKeys()
        {
            foreach (var entry in Table().Entries)
            {
                CollectionAssert.IsSubsetOf(new[] { "target", "searchMethod", "componentIndex" }, entry.ParamKeys, entry.WireType);
            }
        }

        [Test]
        public void WithoutTheVfxGraphPackageEveryVfxCommandSaysWhatItNeeds()
        {
            Assume.That(OptionalPackage.IsInstalled(Package), Is.False, "VFX Graph is installed: this test is the without-the-package case; VfxGraphOpsTests covers the installed one");

            foreach (var entry in Table().Entries.Where(entry => entry.WireType.StartsWith("vfx.vfx-")))
            {
                var result = entry.Handler(new JObject());

                Assert.IsFalse(result.IsSuccess, entry.WireType);
                Assert.AreEqual("vfx needs com.unity.visualeffectgraph", result.Error, entry.WireType);
            }
        }

        [Test]
        public void TheOtherFamiliesDoNotNeedThePackage()
        {
            var result = Table().Entries.First(entry => entry.WireType == "vfx.particle-get-info").Handler(new JObject());

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("ParticleSystem not found", result.Error);
        }
    }
}
