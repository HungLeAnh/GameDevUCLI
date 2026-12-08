using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>`vfx particle-*`: replies in the shapes of the goldens (tests/live/goldens/atlantis/vfx/particle-*).</summary>
    public class ParticleOpsTests : SceneTestBase
    {
        private ParticleSystem _system;

        private static JObject P(string json) => JObject.Parse(json);

        private static void AssertOk(UcliToolResult result, string message)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(message, result.Message);
            Assert.IsNull(result.Data);
        }

        private static string Target(GameObject go) => $"\"target\":\"{go.name}\",\"searchMethod\":\"by_name\"";

        [SetUp]
        public void AddSystem()
        {
            _system = Root.AddComponent<ParticleSystem>();
            ParticleOps.ApplySensibleDefaults(_system);
        }

        private JObject Args(string rest = null) => P("{" + Target(Root) + (rest == null ? "" : "," + rest) + "}");

        [TearDown]
        public void RemoveCreated()
        {
            var made = GameObject.Find("UcliMadeFx");
            if (made != null) Object.DestroyImmediate(made);
        }

        // ---- create ----

        [Test]
        public void CreateMakesTheGameObjectWithASmallSystemAndAMaterial()
        {
            var result = ParticleOps.Create(P("{\"target\":\"UcliMadeFx\",\"position\":[1,2,3]}"));

            AssertOk(result, "ParticleSystem ready on 'UcliMadeFx'");
            var made = GameObject.Find("UcliMadeFx");
            Assert.IsNotNull(made);
            Assert.AreEqual(new Vector3(1, 2, 3), made.transform.position);
            var system = made.GetComponent<ParticleSystem>();
            Assert.AreEqual(100, system.main.maxParticles);
            Assert.AreEqual(0.1f, system.main.startSize.constant, 1e-6f);
            Assert.AreEqual(2f, system.main.startLifetime.constant, 1e-6f);
            Assert.IsFalse(system.main.playOnAwake);
            Assert.IsNotNull(made.GetComponent<ParticleSystemRenderer>().sharedMaterial);
        }

        [Test]
        public void CreateOnAnExistingObjectKeepsItsSystemAndAppliesLooping()
        {
            _system.Stop();
            var before = _system.main.maxParticles;

            var result = ParticleOps.Create(Args("\"looping\":false"));

            AssertOk(result, "ParticleSystem ready on 'UcliTestRoot'");
            Assert.AreEqual(before, _system.main.maxParticles);
            Assert.IsFalse(_system.main.loop);
        }

        [Test]
        public void CreateNeedsATarget()
        {
            var result = ParticleOps.Create(P("{}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("target is required for particle_create", result.Error);
        }

        // ---- info ----

        [Test]
        public void GetInfoAnswersTheFieldsTheGoldenShows()
        {
            var result = ParticleOps.GetInfo(Args());

            Assert.IsTrue(result.IsSuccess, result.Error);
            var data = (JObject)result.Data;
            CollectionAssert.AreEqual(new[] { "gameObject", "isPlaying", "isPaused", "particleCount", "main", "emission", "shape", "renderer" },
                data.Properties().Select(p => p.Name).ToArray());
            CollectionAssert.AreEqual(new[] { "duration", "looping", "startLifetime", "startSpeed", "startSize", "gravityModifier", "simulationSpace", "maxParticles" },
                ((JObject)data["main"]).Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual("constant", (string)data["main"]["startLifetime"]["mode"]);
            Assert.AreEqual(2.0, (double)data["main"]["startLifetime"]["value"], 1e-6);
            CollectionAssert.AreEqual(new[] { "enabled", "rateOverTime", "burstCount" }, ((JObject)data["emission"]).Properties().Select(p => p.Name).ToArray());
            CollectionAssert.AreEqual(new[] { "enabled", "shapeType", "radius", "angle" }, ((JObject)data["shape"]).Properties().Select(p => p.Name).ToArray());
            CollectionAssert.AreEqual(
                new[] { "renderMode", "sortMode", "material", "trailMaterial", "minParticleSize", "maxParticleSize", "shadowCastingMode", "receiveShadows",
                        "lightProbeUsage", "reflectionProbeUsage", "sortingOrder", "sortingLayerName", "renderingLayerMask" },
                ((JObject)data["renderer"]).Properties().Select(p => p.Name).ToArray());
            Assert.AreEqual(JTokenType.Null, data["renderer"]["trailMaterial"].Type);
        }

        [Test]
        public void ACommandOnAnObjectWithoutASystemSaysSo()
        {
            var result = ParticleOps.GetInfo(P("{\"target\":\"Hidden\",\"searchMethod\":\"by_name\"}"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("ParticleSystem not found", result.Error);
        }

        [Test]
        public void AComponentIndexPastTheEndSaysHowManyThereAre()
        {
            var result = ParticleOps.GetInfo(Args("\"componentIndex\":3"));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("component_index 3 out of range. Found 1 ParticleSystem component(s) on 'UcliTestRoot'.", result.Error);
        }

        // ---- modules ----

        [Test]
        public void SetMainChangesWhatItNamesAndSaysSo()
        {
            var result = ParticleOps.SetMain(Args("\"duration\":2,\"looping\":false,\"startSize\":{\"mode\":\"two_constants\",\"min\":1,\"max\":2}"));

            AssertOk(result, "Updated: duration, looping, startSize");
            Assert.AreEqual(2f, _system.main.duration, 1e-6f);
            Assert.IsFalse(_system.main.loop);
            Assert.AreEqual(ParticleSystemCurveMode.TwoConstants, _system.main.startSize.mode);
        }

        [Test]
        public void SetMainSkipsAnEnumNameItDoesNotKnow()
        {
            var result = ParticleOps.SetMain(Args("\"simulationSpace\":\"Nowhere\",\"maxParticles\":50"));

            AssertOk(result, "Updated: maxParticles");
            Assert.AreEqual(50, _system.main.maxParticles);
        }

        [Test]
        public void AValueThatIsNoNumberIsAFailureNotAnException()
        {
            var result = VfxTargets.Safe(ParticleOps.SetMain)(Args("\"duration\":\"long\""));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("long", result.Error);
        }

        [Test]
        public void SetEmissionSetsTheRate()
        {
            var result = ParticleOps.SetEmission(Args("\"rateOverTime\":5"));

            AssertOk(result, "Updated emission: rateOverTime");
            Assert.AreEqual(5f, _system.emission.rateOverTime.constant, 1e-6f);
        }

        [Test]
        public void SetShapeSetsTheTypeAndRadius()
        {
            var result = ParticleOps.SetShape(Args("\"shapeType\":\"Sphere\",\"radius\":2"));

            AssertOk(result, "Updated shape: shapeType, radius");
            Assert.AreEqual(ParticleSystemShapeType.Sphere, _system.shape.shapeType);
            Assert.AreEqual(2f, _system.shape.radius, 1e-6f);
        }

        [Test]
        public void SetSizeOverLifetimeTurnsTheModuleOnWhenGivenASize()
        {
            var result = ParticleOps.SetSizeOverLifetime(Args("\"size\":0.5"));

            AssertOk(result, "Updated: enabled, size");
            Assert.IsTrue(_system.sizeOverLifetime.enabled);
        }

        [Test]
        public void SetColorOverLifetimeReadsOnlyColor()
        {
            var result = ParticleOps.SetColorOverLifetime(Args("\"gradient\":{\"colorKeys\":[]}"));

            AssertOk(result, "Updated: ");

            var colored = ParticleOps.SetColorOverLifetime(Args("\"enabled\":true,\"color\":[1,0,0,1]"));
            AssertOk(colored, "Updated: enabled, color");
            Assert.IsTrue(_system.colorOverLifetime.enabled);
        }

        [Test]
        public void SetVelocityOverLifetimeSetsAnAxis()
        {
            var result = ParticleOps.SetVelocityOverLifetime(Args("\"y\":1"));

            AssertOk(result, "Updated: y");
            Assert.AreEqual(1f, _system.velocityOverLifetime.y.constant, 1e-6f);
        }

        [Test]
        public void SetNoiseSetsTheStrength()
        {
            var result = ParticleOps.SetNoise(Args("\"strength\":0.5"));

            AssertOk(result, "Updated noise: strength");
            Assert.AreEqual(0.5f, _system.noise.strength.constant, 1e-6f);
        }

        [Test]
        public void SetRendererSetsTheRenderMode()
        {
            var result = ParticleOps.SetRenderer(Args("\"renderMode\":\"Stretch\",\"sortingOrder\":3"));

            AssertOk(result, "Updated renderer: renderMode, sortingOrder");
            var renderer = Root.GetComponent<ParticleSystemRenderer>();
            Assert.AreEqual(ParticleSystemRenderMode.Stretch, renderer.renderMode);
            Assert.AreEqual(3, renderer.sortingOrder);
        }

        [Test]
        public void EnableModuleTurnsOneOnAndOff()
        {
            AssertOk(ParticleOps.EnableModule(Args("\"module\":\"noise\",\"enabled\":true")), "Module 'noise' enabled");
            Assert.IsTrue(_system.noise.enabled);
            AssertOk(ParticleOps.EnableModule(Args("\"module\":\"color_over_lifetime\",\"enabled\":false")), "Module 'color_over_lifetime' disabled");
            Assert.IsFalse(_system.colorOverLifetime.enabled);
        }

        [Test]
        public void EnableModuleRefusesAnUnknownModule()
        {
            var result = ParticleOps.EnableModule(Args("\"module\":\"gravity\""));

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("Unknown module: gravity", result.Error);
        }

        // ---- bursts and playback ----

        [Test]
        public void AddBurstAppendsOneAndClearBurstsCountsThem()
        {
            AssertOk(ParticleOps.AddBurst(Args("\"time\":0,\"count\":10")), "Added burst at t=0");
            AssertOk(ParticleOps.AddBurst(Args("\"time\":1.5,\"minCount\":2,\"maxCount\":4")), "Added burst at t=1.5");
            Assert.AreEqual(2, _system.emission.burstCount);
            Assert.AreEqual(10, (int)_system.emission.GetBurst(0).count.constantMax);

            AssertOk(ParticleOps.ClearBursts(Args()), "Cleared 2 bursts");
            Assert.AreEqual(0, _system.emission.burstCount);
        }

        [Test]
        public void ThePlaybackCommandsAnswerTheirName()
        {
            AssertOk(ParticleOps.Play(Args()), "ParticleSystem play");
            Assert.IsTrue(_system.isPlaying);
            AssertOk(ParticleOps.Pause(Args()), "ParticleSystem pause");
            AssertOk(ParticleOps.Stop(Args()), "ParticleSystem stop");
            AssertOk(ParticleOps.Restart(Args()), "ParticleSystem restart");
            AssertOk(ParticleOps.Clear(Args("\"withChildren\":false")), "ParticleSystem clear");
        }
    }
}
