using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using Ucli.Editor;
using Ucli.Editor.Bridge;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>The `gen.*` table entries: their wire types and keys, and the scrubbing guard around every handler.</summary>
    public class GenToolsTests
    {
        private const string Secret = "fake-key-value-31415926";

        private static BridgeToolTable Table(GenOps ops, params string[] secrets)
        {
            var table = new BridgeToolTable();
            var start = new GenStartOps(() => new KeyStore(new FakeKeySource()), () => new GenJobStore(), () => new GenQueryStore(),
                new FakeModelImportBackend(System.IO.Path.GetTempPath()), () => new FakeHttpTransport());
            GenTools.Register(table, () => ops, () => start, () => secrets);
            return table;
        }

        private static GenOps Ops() => new GenOps(() => new KeyStore(new FakeKeySource()), () => new GenJobStore(), new FakeModelImportBackend(System.IO.Path.GetTempPath()));

        [Test]
        public void EveryGenCommandHasItsWireTypeAndKeys()
        {
            var entries = Table(Ops()).Entries.ToDictionary(e => e.WireType);
            var expected = new Dictionary<string, string[]>();
            foreach (var family in new[] { "image", "audio", "model", "import" })
            {
                expected[$"gen.{family}-providers"] = new string[0];
                expected[$"gen.{family}-status"] = new[] { "job_id" };
                expected[$"gen.{family}-cancel"] = new[] { "job_id" };
            }
            expected["gen.image-remove-background"] = new[] { "imagePath" };
            expected["gen.import-file"] = new[] { "sourcePath", "name", "outputFolder", "targetSize", "animationType" };
            expected["gen.image"] = new[] { "prompt", "provider", "model", "mode", "imagePath", "imageUrl", "transparent", "asSprite", "width", "height", "name", "outputFolder" };
            expected["gen.audio"] = new[] { "prompt", "provider", "model", "duration", "name", "outputFolder" };
            expected["gen.model"] = new[] { "prompt", "provider", "model", "mode", "imagePath", "imageUrl", "format", "targetSize", "texture", "tier", "name", "outputFolder" };
            expected["gen.import"] = new[] { "uid", "targetSize", "name", "outputFolder" };
            expected["gen.import-search"] = new[] { "query", "categories", "downloadable", "count", "cursor", "job_id" };
            expected["gen.import-preview"] = new[] { "uid", "job_id" };

            CollectionAssert.AreEquivalent(expected.Keys, entries.Keys);
            foreach (var pair in expected) CollectionAssert.AreEqual(pair.Value, entries[pair.Key].ParamKeys, pair.Key);
            CollectionAssert.AreEquivalent(new[] { "gen.image-status", "gen.audio-status", "gen.model-status", "gen.import-status",
                    "gen.image", "gen.audio", "gen.model", "gen.import", "gen.import-search", "gen.import-preview" },
                entries.Values.Where(e => e.Pending).Select(e => e.WireType));
        }

        [Test]
        public void TheEditorTableServesTheGenTypes()
        {
            var table = BridgeHost.BuildToolTable();

            Assert.IsTrue(table.TryGet("gen.image-providers", out _));
            Assert.IsTrue(table.TryGet("gen.import-file", out _));
            Assert.IsTrue(table.TryGet("gen.model", out _));
        }

        [Test]
        public void AToolErrorCarryingAKeyLeavesScrubbed()
        {
            var handler = GenTools.Guarded(_ => UcliToolResult.Fail("meshy said: bad key " + Secret, new JObject { ["detail"] = Secret }), () => new[] { Secret });

            var result = handler(new JObject());

            StringAssert.DoesNotContain(Secret, result.Error);
            StringAssert.DoesNotContain(Secret, result.Data.ToString());
        }

        [Test]
        public void AnExceptionCarryingAKeyLeavesScrubbed()
        {
            var handler = GenTools.Guarded(_ => throw new InvalidOperationException("Authorization: Bearer " + Secret), () => new[] { Secret });

            var result = handler(new JObject());

            Assert.IsFalse(result.IsSuccess);
            StringAssert.DoesNotContain(Secret, result.Error);
        }

        [Test]
        public void TheSecretsInUseAreThoseTheKeyStoreHandedOut()
        {
            var keys = new KeyStore(new FakeKeySource(("fal", Secret)));
            keys.Has("fal");
            var handler = GenTools.Guarded(_ => UcliToolResult.Ok(null, "echo " + Secret), () => keys.SecretsSeen);

            Assert.AreEqual("echo [redacted]", handler(new JObject()).Message);
        }

        [Test]
        public void TheMissingKeyMessageNamesWhereToPutAKeyAndNoValue()
        {
            var message = GenProviders.MissingKeyMessage("fal");

            StringAssert.StartsWith("gen fal needs an API key (set UCLI_FAL_API_KEY", message);
            StringAssert.Contains("MCPFORUNITY_FAL_API_KEY", message);
            StringAssert.Contains("MCPForUnity.AssetGen:fal", message);
        }

        [Test]
        public void TheMissingKeyMessageSaysTheVariableIsReadFromTheEditorsEnvironment()
        {
            Assert.AreEqual(
                "gen fal needs an API key (set UCLI_FAL_API_KEY or MCPFORUNITY_FAL_API_KEY in the Unity Editor's environment, "
                + "not ucli's shell, and restart the Editor; or store it in the OS credential store as MCPForUnity.AssetGen:fal)",
                GenProviders.MissingKeyMessage("fal"));
        }

        [Test]
        public void OnlyTheFiveKnownProvidersHaveKeys()
        {
            CollectionAssert.AreEqual(new[] { "tripo", "meshy", "sketchfab", "fal", "openrouter" }, GenProviders.Ids);
            Assert.IsFalse(GenProviders.IsKnown("FAL"));
            Assert.IsFalse(GenProviders.IsKnown("../fal"));
        }
    }
}
