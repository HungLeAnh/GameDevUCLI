using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge;
using UnityEditor.Compilation;

namespace Ucli.Tests
{
    /// <summary>The bridge never ships in a player: it lives in the Editor-only assembly, and nothing of it in the runtime one.</summary>
    public class BridgeEditorOnlyTests
    {
        [Test]
        public void TheBridgeAssemblyIsEditorOnly()
        {
            Assert.AreEqual("Ucli.Editor", typeof(BridgeServer).Assembly.GetName().Name);
            var asmdefPath = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName("Ucli.Editor");

            var asmdef = JObject.Parse(File.ReadAllText(Path.GetFullPath(asmdefPath)));

            CollectionAssert.AreEqual(new[] { "Editor" }, asmdef["includePlatforms"].Values<string>());
        }

        [Test]
        public void TheRuntimeAssemblyHasNoBridgeType()
        {
            var runtime = typeof(AgentServer).Assembly;
            Assert.AreEqual("Ucli.Runtime", runtime.GetName().Name);

            var bridgeTypes = runtime.GetTypes().Where(type => type.Name.StartsWith("Bridge")).Select(type => type.FullName);

            CollectionAssert.IsEmpty(bridgeTypes);
        }
    }
}
