using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>
    /// Where `gen` reads provider keys (decision 17): `UCLI_*` env, then `MCPFORUNITY_*` env, then the OS store. Every OS
    /// store is behind a fake here: these tests never read a real credential. Values are made up.
    /// </summary>
    public class KeyStoreTests
    {
        private const string UcliValue = "ucli-env-value-0001";
        private const string McpValue = "mcp-env-value-0002";
        private const string OsValue = "os-store-value-0003";

        private static Func<string, string> Env(params (string name, string value)[] variables)
        {
            var map = variables.ToDictionary(v => v.name, v => v.value);
            return name => map.TryGetValue(name, out var value) ? value : null;
        }

        private static KeyStore Store(Func<string, string> env, IKeySource os) =>
            new KeyStore(new EnvKeys(EnvKeys.UcliPrefix, env), new EnvKeys(EnvKeys.McpPrefix, env), os);

        [Test]
        public void TheUcliVariableWinsOverTheMcpVariableAndTheOsStore()
        {
            var os = new FakeKeySource(("fal", OsValue));
            var store = Store(Env(("UCLI_FAL_API_KEY", UcliValue), ("MCPFORUNITY_FAL_API_KEY", McpValue)), os);

            Assert.IsTrue(store.TryGet("fal", out var key));
            Assert.AreEqual(UcliValue, key);
            CollectionAssert.IsEmpty(os.Lookups, "the OS store is not asked once an env variable answered");
        }

        [Test]
        public void TheMcpVariableWinsOverTheOsStore()
        {
            var store = Store(Env(("MCPFORUNITY_TRIPO_API_KEY", McpValue)), new FakeKeySource(("tripo", OsValue)));

            Assert.IsTrue(store.TryGet("tripo", out var key));
            Assert.AreEqual(McpValue, key);
        }

        [Test]
        public void TheOsStoreAnswersWhenNoVariableIsSet()
        {
            var store = Store(Env(), new FakeKeySource(("meshy", OsValue)));

            Assert.IsTrue(store.TryGet("meshy", out var key));
            Assert.AreEqual(OsValue, key);
        }

        [Test]
        public void AnEmptyVariableCountsAsUnset()
        {
            var store = Store(Env(("UCLI_FAL_API_KEY", ""), ("MCPFORUNITY_FAL_API_KEY", "")), new FakeKeySource(("fal", OsValue)));

            Assert.IsTrue(store.TryGet("fal", out var key));
            Assert.AreEqual(OsValue, key);
        }

        [Test]
        public void NoSourceWithAKeyMeansNotConfigured()
        {
            var store = Store(Env(), new FakeKeySource());

            Assert.IsFalse(store.TryGet("sketchfab", out var key));
            Assert.IsNull(key);
            Assert.IsFalse(store.Has("sketchfab"));
        }

        [Test]
        public void AnUnknownProviderIsNeverLookedUp()
        {
            var os = new FakeKeySource(("github", OsValue));
            var store = Store(Env(("UCLI_GITHUB_API_KEY", UcliValue)), os);

            Assert.IsFalse(store.TryGet("github", out _));
            Assert.IsFalse(store.TryGet(null, out _));
            CollectionAssert.IsEmpty(os.Lookups);
        }

        [Test]
        public void AStoreThatThrowsCountsAsHavingNoKey()
        {
            var broken = new FakeKeySource(("fal", OsValue)) { ThrowOnRead = new InvalidOperationException("store locked") };
            var store = new KeyStore(broken, new FakeKeySource(("fal", McpValue)));

            Assert.IsTrue(store.TryGet("fal", out var key));
            Assert.AreEqual(McpValue, key);
        }

        [Test]
        public void EveryKeyHandedOutIsRememberedForScrubbingAndNothingElse()
        {
            var store = Store(Env(("UCLI_FAL_API_KEY", UcliValue)), new FakeKeySource(("tripo", OsValue)));

            store.Has("fal");
            store.TryGet("tripo", out _);
            store.TryGet("meshy", out _);

            CollectionAssert.AreEquivalent(new[] { UcliValue, OsValue }, store.SecretsSeen);
        }

        [Test]
        public void ThePlatformPicksItsOsStoreAfterBothVariables()
        {
            Assert.AreEqual(new[] { typeof(EnvKeys), typeof(EnvKeys), typeof(WindowsCredentialKeys) }, TypesOf(RuntimePlatform.WindowsEditor));
            Assert.AreEqual(new[] { typeof(EnvKeys), typeof(EnvKeys), typeof(MacKeychainKeys) }, TypesOf(RuntimePlatform.OSXEditor));
            Assert.AreEqual(new[] { typeof(EnvKeys), typeof(EnvKeys), typeof(LinuxSecretKeys) }, TypesOf(RuntimePlatform.LinuxEditor));
            Assert.AreEqual(new[] { typeof(EnvKeys), typeof(EnvKeys) }, TypesOf(RuntimePlatform.WebGLPlayer));
        }

        [Test]
        public void TheVariablesAreNamedPerProvider()
        {
            Assert.AreEqual("UCLI_OPENROUTER_API_KEY", new EnvKeys(EnvKeys.UcliPrefix).VariableFor("openrouter"));
            Assert.AreEqual("MCPFORUNITY_FAL_API_KEY", new EnvKeys(EnvKeys.McpPrefix).VariableFor("fal"));
        }

        [Test]
        public void TheKeychainIsAskedForTheServiceAndTheProviderAccountOnly()
        {
            var runner = new FakeCommandRunner(new CommandOutput(0, OsValue + "\n"));

            Assert.IsTrue(new MacKeychainKeys(runner).TryGet("fal", out var key));
            Assert.AreEqual(OsValue, key, "the trailing newline is not part of the key");
            Assert.AreEqual("/usr/bin/security", runner.Calls.Single().program);
            CollectionAssert.AreEqual(new[] { "find-generic-password", "-s", "MCPForUnity.AssetGen", "-a", "fal", "-w" }, runner.Calls.Single().arguments);
        }

        [Test]
        public void TheSecretServiceIsAskedWithLookupServiceAccount()
        {
            var runner = new FakeCommandRunner(new CommandOutput(0, OsValue));

            Assert.IsTrue(new LinuxSecretKeys(runner).TryGet("meshy", out var key));
            Assert.AreEqual(OsValue, key);
            CollectionAssert.AreEqual(new[] { "lookup", "service", "MCPForUnity.AssetGen", "account", "meshy" }, runner.Calls.Single().arguments);
        }

        [Test]
        public void AHelperThatFailsOrIsMissingGivesNoKey()
        {
            Assert.IsFalse(new MacKeychainKeys(new FakeCommandRunner(new CommandOutput(44, "security: not found"))).TryGet("fal", out _));
            Assert.IsFalse(new LinuxSecretKeys(new FakeCommandRunner(null)).TryGet("fal", out _));
            Assert.IsFalse(new LinuxSecretKeys(new FakeCommandRunner(new CommandOutput(0, "\n"))).TryGet("fal", out _));
        }

        [Test]
        public void TheWindowsTargetIsTheMcpAssetGenCredential()
        {
            Assert.AreEqual("MCPForUnity.AssetGen:sketchfab", WindowsCredentialKeys.TargetFor("sketchfab"));
        }

        [Test]
        public void HelperArgumentsAreQuotedOneByOne()
        {
            Assert.AreEqual("\"lookup\" \"a b\" \"q\\\"x\"", ProcessCommandRunner.Join(new[] { "lookup", "a b", "q\"x" }));
        }

        [Test]
        public void NoKeySourceCanWrite()
        {
            foreach (var type in new[] { typeof(IKeySource), typeof(KeyStore), typeof(EnvKeys), typeof(WindowsCredentialKeys), typeof(MacKeychainKeys), typeof(LinuxSecretKeys) })
            {
                var writers = type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                                              | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static)
                    .Where(m => m.Name.StartsWith("Set") || m.Name.StartsWith("Delete") || m.Name.StartsWith("Write") || m.Name.StartsWith("Cred") && m.Name != "CredRead" && m.Name != "CredFree")
                    .Where(m => !m.IsSpecialName)
                    .Select(m => m.Name)
                    .ToList();
                CollectionAssert.IsEmpty(writers, type.Name);
            }
        }

        private static Type[] TypesOf(RuntimePlatform platform) =>
            KeyStore.ForPlatform(platform, _ => null, new FakeCommandRunner(null)).Sources.Select(s => s.GetType()).ToArray();
    }
}
