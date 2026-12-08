using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Ucli.Tests
{
    /// <summary>
    /// `gfx volume-*` against URP's real volume system (Volume, VolumeProfile, the Bloom and Vignette overrides). They need a
    /// scriptable pipeline with volumes (URP or HDRP), so each is gated with Assume and runs where one is active (DailyCooking, URP
    /// 17.6). Volume.isGlobal / weight / priority / blendDistance / sharedProfile and VolumeProfile.components / Add / Remove are
    /// the 17.6 core API; Bloom.intensity is a MinFloatParameter and Vignette.intensity a ClampedFloatParameter (0..1).
    /// Profiles are written inside the scratch folder only.
    /// </summary>
    public class VolumeOpsTests : TempAssetTestBase
    {
        private static JObject P(string json) => JObject.Parse(json);

        [SetUp]
        public void RequireAVolumeCapablePipeline()
        {
            Assume.That(VolumeApi.Refusal("test"), Is.Null, "the active pipeline has no volume system (Built-in, or its package is missing)");
        }

        [TearDown]
        public void RemoveTheVolumes()
        {
            foreach (var go in SceneManager.GetActiveScene().GetRootGameObjects().Where(go => go.name.StartsWith("UcliVol"))) Object.DestroyImmediate(go);
        }

        private static UcliToolResult Ok(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return result;
        }

        private static string Target(string name) => $"\"target\":\"{name}\"";

        private static JToken Info(string name) => Ok(VolumeOps.GetInfo(P($"{{{Target(name)}}}"))).Data;

        [Test]
        public void CreateMakesAGlobalVolumeWithAnEmbeddedProfileByDefault()
        {
            var result = Ok(VolumeOps.Create(P("{\"name\":\"UcliVolA\"}")));

            Assert.IsTrue((bool)result.Data["isGlobal"]);
            Assert.AreEqual(1f, (float)result.Data["weight"]);
            Assert.AreEqual(0f, (float)result.Data["priority"]);
            Assert.AreEqual(VolumeOps.Embedded, (string)result.Data["profilePath"]);
            Assert.AreEqual("Created global Volume 'UcliVolA'", result.Message);
            Assert.IsNotNull(GameObject.Find("UcliVolA").GetComponent(VolumeApi.VolumeType));
        }

        [Test]
        public void CreateWithAProfilePathAndEffectsWritesTheProfileAssetAndOverridesTheParameters()
        {
            var path = TempFolder + "/UcliProfile.asset";

            var result = Ok(VolumeOps.Create(P("{\"name\":\"UcliVolB\",\"is_global\":false,\"weight\":0.5,\"priority\":2,\"profile_path\":\"" + path
                + "\",\"effects\":[{\"type\":\"Bloom\",\"parameters\":{\"intensity\":1.5}},{\"type\":\"NoSuchEffect\"}]}")));

            Assert.IsFalse((bool)result.Data["isGlobal"]);
            Assert.AreEqual(path, (string)result.Data["profilePath"]);
            CollectionAssert.AreEqual(new[] { "Bloom" }, result.Data["effects"].Select(t => (string)t).ToArray());
            StringAssert.StartsWith("Created local Volume 'UcliVolB' with effects: Bloom", result.Message);
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath(path, VolumeApi.ProfileType), "the profile asset was not created");
            var info = Info("UcliVolB");
            Assert.AreEqual(path, (string)info["profile_path"]);
            Assert.AreEqual("Bloom", (string)info["effects"][0]["type"]);
            CollectionAssert.Contains(info["effects"][0]["overridden_params"].Select(t => (string)t).ToArray(), "intensity");
        }

        [Test]
        public void CreateRejectsAProfilePathOutsideAssets()
        {
            var result = VolumeOps.Create(P("{\"name\":\"UcliVolC\",\"profile_path\":\"../Outside\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.StartsWith("Invalid profile path", result.Error);
            Assert.IsNull(GameObject.Find("UcliVolC"), "a volume was created although the path was refused");
        }

        [Test]
        public void AddEffectThenAddAgainSaysItExists()
        {
            Ok(VolumeOps.Create(P("{\"name\":\"UcliVolD\"}")));

            var added = Ok(VolumeOps.AddEffect(P($"{{{Target("UcliVolD")},\"effect\":\"Vignette\"}}")));
            var again = VolumeOps.AddEffect(P($"{{{Target("UcliVolD")},\"effect\":\"Vignette\"}}"));

            Assert.AreEqual("Added 'Vignette' to Volume 'UcliVolD'.", added.Message);
            Assert.AreEqual("Vignette", (string)Info("UcliVolD")["effects"][0]["type"]);
            Assert.IsFalse(again.IsSuccess);
            StringAssert.Contains("already exists", again.Error);
        }

        [Test]
        public void SetEffectWritesTheParameterAndReportsTheOnesThatFailed()
        {
            Ok(VolumeOps.Create(P("{\"name\":\"UcliVolE\"}")));
            Ok(VolumeOps.AddEffect(P($"{{{Target("UcliVolE")},\"effect\":\"Vignette\"}}")));

            var result = Ok(VolumeOps.SetEffect(P($"{{{Target("UcliVolE")},\"effect\":\"Vignette\",\"parameters\":{{\"intensity\":0.4,\"nope\":1}}}}")));

            CollectionAssert.AreEqual(new[] { "intensity" }, result.Data["set"].Select(t => (string)t).ToArray());
            CollectionAssert.AreEqual(new[] { "nope" }, result.Data["failed"].Select(t => (string)t).ToArray());
            var volume = GameObject.Find("UcliVolE").GetComponent(VolumeApi.VolumeType);
            var effect = VolumeApi.Effects(VolumeApi.Profile(volume)).Single();
            var parameter = effect.GetType().GetField("intensity").GetValue(effect);
            Assert.AreEqual(0.4f, (float)parameter.GetType().GetProperty("value").GetValue(parameter), 1e-5f);
        }

        [Test]
        public void SetEffectBeforeAddingItSaysToAddItFirst()
        {
            Ok(VolumeOps.Create(P("{\"name\":\"UcliVolF\"}")));

            var result = VolumeOps.SetEffect(P($"{{{Target("UcliVolF")},\"effect\":\"Bloom\",\"parameters\":{{\"intensity\":1}}}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("volume-add-effect first", result.Error);
        }

        [Test]
        public void RemoveEffectTakesItOutAndAskingAgainFails()
        {
            Ok(VolumeOps.Create(P("{\"name\":\"UcliVolG\"}")));
            Ok(VolumeOps.AddEffect(P($"{{{Target("UcliVolG")},\"effect\":\"Bloom\"}}")));

            var removed = Ok(VolumeOps.RemoveEffect(P($"{{{Target("UcliVolG")},\"effect\":\"Bloom\"}}")));
            var again = VolumeOps.RemoveEffect(P($"{{{Target("UcliVolG")},\"effect\":\"Bloom\"}}"));

            Assert.AreEqual("Removed 'Bloom' from Volume.", removed.Message);
            Assert.AreEqual(0, ((JArray)Info("UcliVolG")["effects"]).Count);
            Assert.IsFalse(again.IsSuccess);
            StringAssert.Contains("not found on this Volume", again.Error);
        }

        [Test]
        public void SetPropertiesChangesWeightPriorityGlobalnessAndBlendDistance()
        {
            Ok(VolumeOps.Create(P("{\"name\":\"UcliVolH\"}")));

            var result = Ok(VolumeOps.SetProperties(P($"{{{Target("UcliVolH")},\"weight\":0.25,\"priority\":3,\"is_global\":false,\"blend_distance\":2}}")));

            CollectionAssert.AreEquivalent(new[] { "weight", "priority", "isGlobal", "blendDistance" }, result.Data["changed"].Select(t => (string)t).ToArray());
            var info = Info("UcliVolH");
            Assert.AreEqual(0.25f, (float)info["weight"], 1e-5f);
            Assert.AreEqual(3f, (float)info["priority"], 1e-5f);
            Assert.IsFalse((bool)info["is_global"]);
            Assert.AreEqual(2f, (float)info["blend_distance"], 1e-5f);
        }

        [Test]
        public void SetPropertiesWithNothingToChangeSaysWhichKeysExist()
        {
            Ok(VolumeOps.Create(P("{\"name\":\"UcliVolI\"}")));

            var result = VolumeOps.SetProperties(P($"{{{Target("UcliVolI")}}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.StartsWith("No properties specified.", result.Error);
        }

        [Test]
        public void ListEffectsNamesTheUniversalEffectsAndThePipeline()
        {
            var result = Ok(VolumeOps.ListEffects(new JObject()));

            var names = result.Data["effects"].Select(e => (string)e["name"]).ToList();
            CollectionAssert.IsSubsetOf(new[] { "Bloom", "Vignette" }, names);
            Assert.AreEqual(RenderPipelines.DisplayName(RenderPipelines.Active), (string)result.Data["pipeline"]);
        }

        [Test]
        public void CreateProfileWritesAProfileAssetAtThePath()
        {
            var path = TempFolder + "/UcliMade.asset";

            var result = Ok(VolumeOps.CreateProfile(P("{\"path\":\"" + path + "\"}")));

            Assert.AreEqual(path, (string)result.Data["path"]);
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath(path, VolumeApi.ProfileType));
        }

        [Test]
        public void GetInfoWithoutAnyVolumeSaysNoneWasFound()
        {
            Assume.That(VolumeApi.Find(null), Is.Null, "the open scene already has a Volume");

            var result = VolumeOps.GetInfo(new JObject());

            Assert.IsFalse(result.IsSuccess);
            StringAssert.StartsWith("No Volume found in the open scenes.", result.Error);
        }

        [Test]
        public void AnUnknownEffectNamesSomeOfTheAvailableOnes()
        {
            Ok(VolumeOps.Create(P("{\"name\":\"UcliVolJ\"}")));

            var result = VolumeOps.AddEffect(P($"{{{Target("UcliVolJ")},\"effect\":\"NoSuchEffect\"}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.StartsWith("Effect type 'NoSuchEffect' not found. Available:", result.Error);
        }
    }
}
