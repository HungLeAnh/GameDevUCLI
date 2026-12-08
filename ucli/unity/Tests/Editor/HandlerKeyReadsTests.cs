using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;
using UnityEditor.PackageManager;

namespace Ucli.Tests
{
    /// <summary>
    /// The registered key list of a wire type is the contract the client is checked against (bridge_manifest.json), so a
    /// key a handler reads but does not register is one the client may never send. The scan reads each handler's own body.
    /// </summary>
    public class HandlerKeyReadsTests
    {
        private const string Source = @"
internal static class SampleOps
{
    public static UcliToolResult Run(JObject p)
    {
        var name = ParamReader.TextOf(p, ""name"") ?? ParamReader.TextOf(p, ""new_name"");
        if (p[""parent""] != null) { Touch(); }
        var mode = TryChoice(p, ""mode"", Modes);
        Control(p, ""play"");
        return null;
    }

    public static UcliToolResult Short(JObject parameters) => Act(parameters, ""flag"");

    private static UcliToolResult Other(JObject p) => Act(p, ""elsewhere"");
}";

        [Test]
        public void TheScanSeesParamReadsIndexesAndKeyedHelpersButNotActionNames()
        {
            var keys = HandlerKeyReads.KeysRead(HandlerKeyReads.MethodBody(Source, "Run")).ToArray();

            CollectionAssert.AreEquivalent(new[] { "name", "new_name", "parent", "mode" }, keys);
        }

        [Test]
        public void AnExpressionBodiedHandlerEndsAtItsSemicolon()
        {
            CollectionAssert.AreEqual(new[] { "flag" }, HandlerKeyReads.KeysRead(HandlerKeyReads.MethodBody(Source, "Short")).ToArray());
        }

        [Test]
        public void AMethodThatIsNotThereHasNoBody()
        {
            Assert.IsNull(HandlerKeyReads.MethodBody(Source, "Missing"));
        }

        [Test]
        public void SnakeAndCamelSpellingsAreOneKey()
        {
            Assert.AreEqual(HandlerKeyReads.Canon("newName"), HandlerKeyReads.Canon("new_name"));
        }

        [Test]
        public void SourcesAreFoundByTheTypesTheyDeclare()
        {
            var byType = HandlerKeyReads.SourcesByType(new[] { Source, "internal sealed class Second {}" });

            Assert.AreSame(Source, byType["SampleOps"]);
            Assert.AreEqual("internal sealed class Second {}", byType["Second"]);
        }

        [Test]
        public void AWrapperLambdaIsSeenThroughToTheMethodItWraps()
        {
            Func<int, int> inner = Twice;
            Func<int, int> wrapper = value => inner(value) + 1;

            Assert.AreEqual(nameof(Twice), HandlerKeyReads.Unwrap(inner).Name);
            Assert.AreEqual(nameof(Twice), HandlerKeyReads.Unwrap(wrapper).Name);
            Assert.IsNull(HandlerKeyReads.Unwrap((Func<int, int>)(value => value)));
        }

        [Test]
        public void EveryKeyAHandlerReadsIsInItsRegisteredKeyList()
        {
            var package = PackageInfo.FindForAssembly(typeof(ToolCatalog).Assembly);
            var tools = Path.Combine(package.resolvedPath, "Editor", "Bridge", "Tools");
            if (!Directory.Exists(tools)) Assert.Ignore($"no handler sources at {tools}");
            var drift = HandlerKeyReads.Drift(tools, ToolCatalog.Build().Entries, out var scanned);

            Assert.Greater(scanned, 200, "too few handler bodies were found: has the source layout changed?");
            CollectionAssert.IsEmpty(drift, "register these keys (and run tools/write_manifest.py), or stop reading them");
        }

        private static int Twice(int value) => value * 2;
    }
}
