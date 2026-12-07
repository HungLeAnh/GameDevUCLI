using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>The tool table, and the wire types ucli's own tools (reflect ops, console, missing, assets, prefab) serve through it.</summary>
    public class BridgeToolTableTests : TempAssetTestBase
    {
        private static BridgeToolTable.Handler HandlerOf(string wireType)
        {
            var table = new BridgeToolTable();
            UcliOwnTools.Register(table);
            Assert.IsTrue(table.TryGet(wireType, out var entry), $"{wireType} is registered");
            return entry.Handler;
        }

        // ---- the table -------------------------------------------------------------------------

        [Test]
        public void ARegisteredTypeIsFoundWithItsParamKeys()
        {
            var table = new BridgeToolTable();
            table.Register("test.echo", p => UcliToolResult.Ok(p), "a", "b");

            Assert.IsTrue(table.TryGet("test.echo", out var entry));
            CollectionAssert.AreEqual(new[] { "a", "b" }, entry.ParamKeys);
            Assert.IsFalse(entry.Pending);
        }

        [Test]
        public void APendingRegistrationIsMarkedPending()
        {
            var table = new BridgeToolTable();
            table.RegisterPending("test.long", p => UcliToolResult.Ok(), "x");

            table.TryGet("test.long", out var entry);

            Assert.IsTrue(entry.Pending);
        }

        [Test]
        public void ARegisteringATypeTwiceIsRefused()
        {
            var table = new BridgeToolTable();
            table.Register("test.echo", p => UcliToolResult.Ok());

            Assert.Throws<ArgumentException>(() => table.Register("test.echo", p => UcliToolResult.Ok()));
        }

        [Test]
        public void AnUnknownTypeIsNotInTheTable()
        {
            var table = new BridgeToolTable();
            UcliOwnTools.Register(table);

            Assert.IsFalse(table.TryGet("no.such-tool", out _));
            Assert.IsFalse(table.TryGet(null, out _));
        }

        // ---- ucli's own tools --------------------------------------------------------------------

        [Test]
        public void EveryCommandThatUsedAUcliToolHasItsOwnWireType()
        {
            var table = new BridgeToolTable();
            UcliOwnTools.Register(table);

            CollectionAssert.AreEquivalent(new[]
            {
                "get", "set", "invoke", "dump", "find",
                "reflect.search", "reflect.get-type", "reflect.get-member",
                "console", "console.errors", "console.log", "console.all", "console.clear", "console.read",
                "missing", "asset.deps", "asset.refs", "asset.components",
                "prefab.overrides", "prefab.apply", "prefab.revert", "prefab.hierarchy",
            }, table.Entries.Select(e => e.WireType).ToArray());
        }

        [Test]
        public void TheReflectTypesReadTheKeysTheClientSends()
        {
            var table = new BridgeToolTable();
            UcliOwnTools.Register(table);
            table.TryGet("set", out var set);
            table.TryGet("dump", out var dump);
            table.TryGet("find", out var find);

            CollectionAssert.AreEquivalent(new[] { "expr", "value" }, set.ParamKeys);
            CollectionAssert.AreEquivalent(new[] { "expr", "depth" }, dump.ParamKeys);
            CollectionAssert.AreEquivalent(new[] { "expr", "limit" }, find.ParamKeys);
        }

        [Test]
        public void GetReadsAValueWithoutAnActionParam()
        {
            var result = HandlerOf("get")(new JObject { ["expr"] = "T:UnityEngine.Application.unityVersion" });

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(Application.unityVersion, (string)result.Data["value"]);
        }

        [Test]
        public void SetAssignsAndReadsBack()
        {
            var result = HandlerOf("set")(new JObject { ["expr"] = "G:/UcliTestRoot.transform.localScale", ["value"] = "(2,2,2)" });

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(new Vector3(2, 2, 2), Root.transform.localScale);
        }

        [Test]
        public void DumpInvokeAndFindAnswerThroughTheirOwnTypes()
        {
            Assert.IsTrue(HandlerOf("dump")(new JObject { ["expr"] = "G:/UcliTestRoot:SampleBehaviour", ["depth"] = 1 }).IsSuccess);
            Assert.AreEqual(Root.transform.GetSiblingIndex().ToString(), (string)HandlerOf("invoke")(new JObject { ["expr"] = "G:/UcliTestRoot.transform.GetSiblingIndex()" }).Data["value"]);
            var found = HandlerOf("find")(new JObject { ["expr"] = "UcliTestRoot" });
            CollectionAssert.Contains(((JArray)found.Data["items"]).Select(i => (string)i), "/UcliTestRoot (GameObject)");
        }

        [Test]
        public void TheCallersParamsAreNotChangedByTheHandler()
        {
            var parameters = new JObject { ["expr"] = "T:UnityEngine.Application.unityVersion" };

            HandlerOf("get")(parameters);

            CollectionAssert.AreEquivalent(new[] { "expr" }, parameters.Properties().Select(p => p.Name));
        }

        [Test]
        public void AssetDepsAndPrefabOverridesNameAMissingPath()
        {
            StringAssert.Contains("path is required", HandlerOf("asset.deps")(new JObject()).Error);
            StringAssert.Contains("path is required", HandlerOf("prefab.apply")(new JObject()).Error);
        }

        [Test]
        public void MissingScansTheSceneByDefault()
        {
            var result = HandlerOf("missing")(new JObject());

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual(((JArray)result.Data["items"]).Count, (int)result.Data["total"]);
        }
    }
}
