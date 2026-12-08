using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>
    /// The VFX Graph commands (`vfx.vfx-*`) against the real package. They need com.unity.visualeffectgraph, so every test is
    /// gated with Assume (inconclusive, never a pass) and they only run in a project that has it (DailyCooking, VFX Graph 17.6).
    /// The component is reached through <see cref="OptionalPackage"/> and the handlers' own `vfx-get-info`: the package is not a
    /// compile-time dependency of ucli. The "empty" template is the package's Editor/Templates/Empty.vfx.
    /// </summary>
    public class VfxGraphOpsTests : TempAssetTestBase
    {
        private const string Package = "com.unity.visualeffectgraph";
        private const string EffectType = "UnityEngine.VFX.VisualEffect";
        private const string HostName = "UcliVfxHost";

        private BridgeToolTable _table;
        private GameObject _host;

        private static string Target => $"\"target\":\"{HostName}\",\"searchMethod\":\"by_name\"";

        [SetUp]
        public void RequireThePackageAndBuildAHost()
        {
            Assume.That(OptionalPackage.IsInstalled(Package), Is.True, "VFX Graph is not installed in this project");
            var effect = OptionalPackage.Find(EffectType);
            Assume.That(effect, Is.Not.Null, "UnityEngine.VFX.VisualEffect is not loaded");
            _table = new BridgeToolTable();
            VfxTools.Register(_table);
            _host = new GameObject(HostName);
            _host.AddComponent(effect);
        }

        [TearDown]
        public void RemoveTheHost()
        {
            if (_host != null) Object.DestroyImmediate(_host);
        }

        private UcliToolResult Call(string name, string json = "{}") =>
            _table.Entries.First(entry => entry.WireType == "vfx." + name).Handler(JObject.Parse(json));

        private string CreateAsset(string assetName = "UcliFx")
        {
            var result = Call("vfx-create-asset", $"{{\"assetName\":\"{assetName}\",\"folderPath\":\"{TempFolder}\",\"template\":\"empty\"}}");
            Assert.IsTrue(result.IsSuccess, result.Error);
            return (string)result.Data["assetPath"];
        }

        [Test]
        public void CreateAssetCopiesTheEmptyTemplateIntoTheFolder()
        {
            var path = CreateAsset();

            Assert.AreEqual($"{TempFolder}/UcliFx.vfx", path);
            Assert.IsNotNull(AssetDatabase.LoadMainAssetAtPath(path));
        }

        [Test]
        public void CreateAssetRefusesAnExistingAssetUnlessOverwriteIsSet()
        {
            CreateAsset();

            var refused = Call("vfx-create-asset", $"{{\"assetName\":\"UcliFx\",\"folderPath\":\"{TempFolder}\"}}");
            var replaced = Call("vfx-create-asset", $"{{\"assetName\":\"UcliFx\",\"folderPath\":\"{TempFolder}\",\"overwrite\":true}}");

            Assert.IsFalse(refused.IsSuccess);
            StringAssert.Contains("already exists", refused.Error);
            Assert.IsTrue(replaced.IsSuccess, replaced.Error);
        }

        [Test]
        public void CreateAssetRejectsAFolderOutsideAssets()
        {
            var result = Call("vfx-create-asset", "{\"assetName\":\"UcliFx\",\"folderPath\":\"Packages/x\"}");

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Assets", result.Error);
        }

        [Test]
        public void ListTemplatesNamesThePackagesEmptyTemplate()
        {
            var result = Call("vfx-list-templates");

            Assert.IsTrue(result.IsSuccess, result.Error);
            var empty = result.Data["templates"].FirstOrDefault(t => (string)t["name"] == "Empty");
            Assert.IsNotNull(empty, "the package's Empty template is not listed");
            Assert.AreEqual("package", (string)empty["source"]);
            StringAssert.StartsWith("Packages/" + Package, (string)empty["path"]);
        }

        [Test]
        public void ListAssetsFindsTheCreatedAssetInItsFolderOnly()
        {
            var path = CreateAsset();

            var inFolder = Call("vfx-list-assets", $"{{\"folder\":\"{TempFolder}\"}}");
            AssetDatabase.CreateFolder(TempFolder, "Other");
            var elsewhere = Call("vfx-list-assets", $"{{\"folder\":\"{TempFolder}/Other\"}}");

            Assert.IsTrue(inFolder.IsSuccess, inFolder.Error);
            Assert.AreEqual(1, (int)inFolder.Data["count"]);
            Assert.AreEqual(path, (string)inFolder.Data["assets"][0]["path"]);
            Assert.AreEqual(AssetDatabase.AssetPathToGUID(path), (string)inFolder.Data["assets"][0]["guid"]);
            Assert.IsTrue(elsewhere.IsSuccess, elsewhere.Error);
            Assert.AreEqual(0, (int)elsewhere.Data["count"]);
        }

        [Test]
        public void AssignAssetSetsTheEffectsAssetAndGetInfoReportsIt()
        {
            var path = CreateAsset();

            var assigned = Call("vfx-assign-asset", $"{{{Target},\"assetPath\":\"{path}\"}}");
            var info = Call("vfx-get-info", $"{{{Target}}}");

            Assert.IsTrue(assigned.IsSuccess, assigned.Error);
            Assert.AreEqual("UcliFx", (string)assigned.Data["assetName"]);
            Assert.AreEqual(path, (string)assigned.Data["assetPath"]);
            Assert.IsTrue(info.IsSuccess, info.Error);
            Assert.AreEqual(HostName, (string)info.Data["gameObject"]);
            Assert.AreEqual("UcliFx", (string)info.Data["assetName"]);
        }

        [Test]
        public void AssignAssetRefusesTraversalAndAMissingAsset()
        {
            Assert.IsFalse(Call("vfx-assign-asset", $"{{{Target},\"assetPath\":\"../x.vfx\"}}").IsSuccess);
            var missing = Call("vfx-assign-asset", $"{{{Target},\"assetPath\":\"Assets/__ucli_live/NoSuchEffect.vfx\"}}");

            Assert.IsFalse(missing.IsSuccess);
            StringAssert.Contains("not found", missing.Error);
        }

        [Test]
        public void PlaybackSpeedAndSeedAreWrittenToTheEffect()
        {
            Assert.IsTrue(Call("vfx-assign-asset", $"{{{Target},\"assetPath\":\"{CreateAsset()}\"}}").IsSuccess);

            Assert.IsTrue(Call("vfx-set-playback-speed", $"{{{Target},\"playRate\":2.5}}").IsSuccess);
            Assert.IsTrue(Call("vfx-set-seed", $"{{{Target},\"seed\":7,\"resetSeedOnPlay\":false}}").IsSuccess);
            var info = Call("vfx-get-info", $"{{{Target}}}");

            Assert.AreEqual(2.5f, (float)info.Data["playRate"], 1e-5f);
            Assert.AreEqual(7u, (uint)info.Data["startSeed"]);
        }

        [Test]
        public void PauseTogglesAndPlayStopReinitAnswer()
        {
            Assert.IsTrue(Call("vfx-assign-asset", $"{{{Target},\"assetPath\":\"{CreateAsset()}\"}}").IsSuccess);

            Assert.IsTrue(Call("vfx-pause", $"{{{Target}}}").IsSuccess);
            Assert.IsTrue((bool)Call("vfx-get-info", $"{{{Target}}}").Data["pause"]);
            Assert.IsTrue(Call("vfx-pause", $"{{{Target}}}").IsSuccess);
            Assert.IsFalse((bool)Call("vfx-get-info", $"{{{Target}}}").Data["pause"]);
            foreach (var action in new[] { "vfx-play", "vfx-stop", "vfx-reinit" })
            {
                var result = Call(action, $"{{{Target}}}");
                Assert.IsTrue(result.IsSuccess, result.Error);
                Assert.AreEqual("VFX " + action.Substring("vfx-".Length), result.Message);
            }
        }

        [Test]
        public void SendEventAnswersWithTheEventName()
        {
            Assert.IsTrue(Call("vfx-assign-asset", $"{{{Target},\"assetPath\":\"{CreateAsset()}\"}}").IsSuccess);

            var result = Call("vfx-send-event", $"{{{Target},\"eventName\":\"OnPlay\"}}");

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("Sent event 'OnPlay'", result.Message);
        }

        [Test]
        public void AParameterSetterNeedsAParameterNameAndAValue()
        {
            Assert.IsTrue(Call("vfx-assign-asset", $"{{{Target},\"assetPath\":\"{CreateAsset()}\"}}").IsSuccess);

            Assert.AreEqual("Parameter name required", Call("vfx-set-float", $"{{{Target},\"value\":1}}").Error);
            Assert.AreEqual("Value required", Call("vfx-set-float", $"{{{Target},\"parameter\":\"Rate\"}}").Error);
            Assert.AreEqual("Parameter name required", Call("vfx-set-vector3", $"{{{Target},\"value\":[1,2,3]}}").Error);
        }

        [Test]
        public void EveryCommandOnAMissingTargetSaysSo()
        {
            foreach (var name in new[] { "vfx-get-info", "vfx-play", "vfx-set-playback-speed", "vfx-set-seed" })
            {
                var result = Call(name, "{\"target\":\"NoSuchVfxObject\",\"searchMethod\":\"by_name\"}");

                Assert.IsFalse(result.IsSuccess, name);
                Assert.AreEqual("VisualEffect not found", result.Error, name);
            }
        }
    }
}
