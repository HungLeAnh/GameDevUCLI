using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ucli.Tests
{
    /// <summary>`gfx skybox-*`: the scene's RenderSettings (put back after each test).</summary>
    public class SkyboxOpsTests : TempAssetTestBase
    {
        private Material _skybox;
        private AmbientMode _ambientMode;
        private Color _ambientSky;
        private float _ambientIntensity;
        private bool _fog;
        private FogMode _fogMode;
        private Color _fogColor;
        private float _fogDensity, _fogStart, _fogEnd;
        private float _reflectionIntensity;
        private int _reflectionBounces;
        private DefaultReflectionMode _reflectionMode;
        private int _reflectionResolution;
        private Light _sun;

        private static JObject P(string json) => JObject.Parse(json);

        private static JObject Data(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return (JObject)result.Data;
        }

        private static string[] Keys(JObject data) => data.Properties().Select(p => p.Name).ToArray();

        [SetUp]
        public void RememberRenderSettings()
        {
            _skybox = RenderSettings.skybox;
            _ambientMode = RenderSettings.ambientMode;
            _ambientSky = RenderSettings.ambientSkyColor;
            _ambientIntensity = RenderSettings.ambientIntensity;
            _fog = RenderSettings.fog;
            _fogMode = RenderSettings.fogMode;
            _fogColor = RenderSettings.fogColor;
            _fogDensity = RenderSettings.fogDensity;
            _fogStart = RenderSettings.fogStartDistance;
            _fogEnd = RenderSettings.fogEndDistance;
            _reflectionIntensity = RenderSettings.reflectionIntensity;
            _reflectionBounces = RenderSettings.reflectionBounces;
            _reflectionMode = RenderSettings.defaultReflectionMode;
            _reflectionResolution = RenderSettings.defaultReflectionResolution;
            _sun = RenderSettings.sun;
        }

        [TearDown]
        public void RestoreRenderSettings()
        {
            RenderSettings.skybox = _skybox;
            RenderSettings.ambientMode = _ambientMode;
            RenderSettings.ambientSkyColor = _ambientSky;
            RenderSettings.ambientIntensity = _ambientIntensity;
            RenderSettings.fog = _fog;
            RenderSettings.fogMode = _fogMode;
            RenderSettings.fogColor = _fogColor;
            RenderSettings.fogDensity = _fogDensity;
            RenderSettings.fogStartDistance = _fogStart;
            RenderSettings.fogEndDistance = _fogEnd;
            RenderSettings.reflectionIntensity = _reflectionIntensity;
            RenderSettings.reflectionBounces = _reflectionBounces;
            RenderSettings.defaultReflectionMode = _reflectionMode;
            RenderSettings.defaultReflectionResolution = _reflectionResolution;
            RenderSettings.sun = _sun;
        }

        private string MakeMaterial(string name)
        {
            var path = $"{TempFolder}/{name}.mat";
            AssetDatabase.CreateAsset(new Material(Shader.Find("Unlit/Color") ?? Shader.Find("Hidden/InternalErrorShader")), path);
            return path;
        }

        [Test]
        public void GetReportsEveryEnvironmentSectionInOrder()
        {
            RenderSettings.fogColor = new Color(0.5f, 0.5f, 0.5f, 1f);

            var data = Data(SkyboxOps.Get(new JObject()));

            CollectionAssert.AreEqual(new[] { "skybox", "ambient", "fog", "reflection", "sun", "subtractiveShadowColor" }, Keys(data));
            CollectionAssert.AreEqual(new[] { "mode", "skyColor", "equatorColor", "groundColor", "ambientLight", "intensity" }, Keys((JObject)data["ambient"]));
            CollectionAssert.AreEqual(new[] { "enabled", "mode", "color", "density", "startDistance", "endDistance" }, Keys((JObject)data["fog"]));
            CollectionAssert.AreEqual(new[] { "intensity", "bounces", "mode", "resolution", "customCubemap" }, Keys((JObject)data["reflection"]));
        }

        [Test]
        public void ColorsAndFloatsKeepTheirSinglePrecisionDigits()
        {
            RenderSettings.fogColor = new Color(0.5f, 0.5f, 0.5f, 1f);
            RenderSettings.fogDensity = 0.01f;

            var fog = Data(SkyboxOps.Get(new JObject()))["fog"];

            Assert.AreEqual("[0.5,0.5,0.5,1.0]", fog["color"].ToString(Formatting.None));
            Assert.AreEqual("0.01", fog["density"].ToString(Formatting.None));
        }

        [Test]
        public void GetWithoutASunOrSkyboxReportsThemAsNull()
        {
            RenderSettings.sun = null;
            RenderSettings.skybox = null;

            var data = Data(SkyboxOps.Get(new JObject()));

            Assert.AreEqual(JTokenType.Null, data["sun"].Type);
            Assert.AreEqual(JTokenType.Null, data["skybox"].Type);
        }

        [Test]
        public void SetFogChangesTheSceneFog()
        {
            var data = Data(SkyboxOps.SetFog(P("{\"fog_enabled\":true,\"fog_mode\":\"Linear\",\"fog_start\":1,\"fog_end\":50}")));

            Assert.IsTrue(RenderSettings.fog);
            Assert.AreEqual(FogMode.Linear, RenderSettings.fogMode);
            Assert.AreEqual(1f, RenderSettings.fogStartDistance);
            Assert.AreEqual(50f, RenderSettings.fogEndDistance);
            CollectionAssert.AreEqual(new[] { "enabled", "mode", "color", "density", "startDistance", "endDistance" }, Keys(data));
            Assert.AreEqual("Linear", (string)data["mode"]);
        }

        [Test]
        public void SetFogRefusesAnUnknownMode()
        {
            var result = SkyboxOps.SetFog(P("{\"fog_mode\":\"Sideways\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Sideways", result.Error);
        }

        [Test]
        public void SetAmbientChangesModeColorAndIntensity()
        {
            var data = Data(SkyboxOps.SetAmbient(P("{\"ambient_mode\":\"Flat\",\"intensity\":1.5,\"color\":[1,0,0]}")));

            Assert.AreEqual(AmbientMode.Flat, RenderSettings.ambientMode);
            Assert.AreEqual(1.5f, RenderSettings.ambientIntensity);
            Assert.AreEqual(Color.red, RenderSettings.ambientSkyColor);
            CollectionAssert.AreEqual(new[] { "mode", "skyColor", "equatorColor", "groundColor", "intensity" }, Keys(data));
        }

        [Test]
        public void SetAmbientRefusesAnUnknownMode()
        {
            var result = SkyboxOps.SetAmbient(P("{\"ambient_mode\":\"Moonlight\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Moonlight", result.Error);
        }

        [Test]
        public void SetReflectionChangesIntensityAndBounces()
        {
            var data = Data(SkyboxOps.SetReflection(P("{\"intensity\":0.5,\"bounces\":2}")));

            Assert.AreEqual(0.5f, RenderSettings.reflectionIntensity);
            Assert.AreEqual(2, RenderSettings.reflectionBounces);
            Assert.AreEqual(2, (int)data["bounces"]);
        }

        [Test]
        public void SetReflectionRefusesAMissingCubemap()
        {
            var result = SkyboxOps.SetReflection(P("{\"cubemap_path\":\"Assets/__ucli_live/None.cubemap\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Assets/__ucli_live/None.cubemap", result.Error);
        }

        [Test]
        public void SetMaterialMakesTheMaterialTheSkybox()
        {
            var path = MakeMaterial("Sky");

            var data = Data(SkyboxOps.SetMaterial(P($"{{\"material_path\":\"{path}\"}}")));

            Assert.AreEqual(AssetDatabase.LoadAssetAtPath<Material>(path), RenderSettings.skybox);
            CollectionAssert.AreEqual(new[] { "material", "shader", "path" }, Keys(data));
            Assert.AreEqual(path, (string)data["path"]);
        }

        [Test]
        public void SetMaterialNamesAPathWithNoMaterial()
        {
            var result = SkyboxOps.SetMaterial(P("{\"material_path\":\"Assets/__ucli_live/Missing.mat\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Assets/__ucli_live/Missing.mat", result.Error);
        }

        [Test]
        public void SetPropertiesSetsKnownPropertiesAndListsTheRest()
        {
            var path = MakeMaterial("SkyProps");
            RenderSettings.skybox = AssetDatabase.LoadAssetAtPath<Material>(path);

            var data = Data(SkyboxOps.SetProperties(P("{\"properties\":{\"Color\":[0,1,0,1],\"_NoSuchThing\":1}}")));

            CollectionAssert.AreEqual(new[] { "Color" }, data["set"].Select(t => (string)t).ToArray());
            CollectionAssert.AreEqual(new[] { "_NoSuchThing" }, data["failed"].Select(t => (string)t).ToArray());
            Assert.AreEqual(Color.green, RenderSettings.skybox.GetColor("_Color"));
        }

        [Test]
        public void SetPropertiesWithoutASkyboxFails()
        {
            RenderSettings.skybox = null;

            var result = SkyboxOps.SetProperties(P("{\"properties\":{\"_Exposure\":1}}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("No skybox material", result.Error);
        }

        [Test]
        public void SetSunUsesTheTargetsLight()
        {
            var light = Root.AddComponent<Light>();
            light.type = LightType.Directional;

            var data = Data(SkyboxOps.SetSun(P("{\"target\":\"UcliTestRoot\"}")));

            Assert.AreEqual(light, RenderSettings.sun);
            CollectionAssert.AreEqual(new[] { "name", "instanceID", "lightType" }, Keys(data));
            Assert.AreEqual("Directional", (string)data["lightType"]);
            Assert.AreEqual(ObjectIds.Of(Root), (int)data["instanceID"]);
        }

        [Test]
        public void SetSunRefusesAnObjectWithoutALight()
        {
            var result = SkyboxOps.SetSun(P("{\"target\":\"UcliTestRoot\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Light", result.Error);
        }

        [Test]
        public void SetSunNamesATargetThatDoesNotExist()
        {
            var result = SkyboxOps.SetSun(P("{\"target\":\"NoSuchSun\"}"));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("NoSuchSun", result.Error);
        }
    }
}
