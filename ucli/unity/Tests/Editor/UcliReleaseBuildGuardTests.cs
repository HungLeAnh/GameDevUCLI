using NUnit.Framework;
using Ucli.Editor;
using UnityEditor;

namespace Ucli.Tests
{
    public class UcliReleaseBuildGuardTests
    {
        [TestCase("UCLI_AGENT", BuildOptions.None, true)]
        [TestCase("FOO;UCLI_AGENT;BAR", BuildOptions.None, true)]
        [TestCase("FOO; UCLI_AGENT ", BuildOptions.None, true)]
        [TestCase("UCLI_AGENT", BuildOptions.Development, false)]
        [TestCase("UCLI_AGENT", BuildOptions.Development | BuildOptions.AllowDebugging, false)]
        [TestCase("FOO;UCLI_AGENT_X;XUCLI_AGENT", BuildOptions.None, false)]
        [TestCase("", BuildOptions.None, false)]
        [TestCase(null, BuildOptions.None, false)]
        public void OnlyAReleaseBuildWithTheAgentDefineIsRefused(string defines, BuildOptions options, bool refused)
        {
            Assert.AreEqual(refused, UcliReleaseBuildGuard.RefusesBuild(defines, options));
        }

        // ---- backstop: what the player scripts actually compiled --------------------------------

        private const string StagedAgent = "C:/Game/Temp/StagingArea/Data/Managed/Ucli.Runtime.dll";
        private const string StagedGame = "C:/Game/Temp/StagingArea/Data/Managed/Assembly-CSharp.dll";

        [TestCase(BuildOptions.None, true)]
        [TestCase(BuildOptions.Development, false)]
        public void OnlyAReleaseBuildThatCompiledTheAgentAssemblyIsRefused(BuildOptions options, bool refused)
        {
            Assert.AreEqual(refused, UcliReleaseBuildGuard.ShipsAgentAssembly(options, new[] { StagedGame, StagedAgent }));
        }

        [Test]
        public void AReleaseBuildWithoutTheAgentAssemblyIsNotRefused()
        {
            var compiled = new[] { StagedGame, "C:/Game/Temp/StagingArea/Data/Managed/Ucli.Runtime.Extras.dll" };

            Assert.IsFalse(UcliReleaseBuildGuard.ShipsAgentAssembly(BuildOptions.None, compiled));
        }

        [Test]
        public void AFileListWithManagedAssembliesIsRecognisedAsTheCompiledScripts()
        {
            Assert.IsTrue(UcliReleaseBuildGuard.ListsCompiledScripts(new[] { "C:/Game/Temp/StagingArea/Data/Managed/Assembly-CSharp.DLL" }));
        }

        [Test]
        public void AnEmptyOrDllFreeFileListIsNotTrustedAsTheCompiledScripts()
        {
            Assert.IsFalse(UcliReleaseBuildGuard.ListsCompiledScripts(new string[0]));
            Assert.IsFalse(UcliReleaseBuildGuard.ListsCompiledScripts(new[] { "C:/Game/Temp/StagingArea/Data/boot.config" }));
        }

        [Test]
        public void TheUnverifiableListWarningSaysTheBackstopCouldNotCheck()
        {
            StringAssert.Contains("could not check", UcliReleaseBuildGuard.UnverifiableScriptsWarning);
        }

        [Test]
        public void TheAgentAssemblyIsFoundInAnyFolderAndLetterCase()
        {
            var compiled = new[] { @"temp\stagingarea\data\managed\ucli.runtime.dll" };

            Assert.IsTrue(UcliReleaseBuildGuard.ShipsAgentAssembly(BuildOptions.None, compiled));
        }

        [Test]
        public void TheCompiledAssemblyRefusalNamesTheDefineSourcesThePreBuildCheckCannotSee()
        {
            StringAssert.Contains("Ucli.Runtime", UcliReleaseBuildGuard.CompiledAgentRefusalMessage);
            StringAssert.Contains("extraScriptingDefines", UcliReleaseBuildGuard.CompiledAgentRefusalMessage);
            StringAssert.Contains("csc.rsp", UcliReleaseBuildGuard.CompiledAgentRefusalMessage);
            StringAssert.Contains("Development Build", UcliReleaseBuildGuard.CompiledAgentRefusalMessage);
        }

        [Test]
        public void TheRefusalSaysWhyAndHowToBuildAnyway()
        {
            StringAssert.Contains("UCLI_AGENT", UcliReleaseBuildGuard.RefusalMessage);
            StringAssert.Contains("Development Build", UcliReleaseBuildGuard.RefusalMessage);
            StringAssert.Contains("ucli dev agent-define off", UcliReleaseBuildGuard.RefusalMessage);
        }
    }
}
