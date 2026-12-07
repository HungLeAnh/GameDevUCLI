using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>
    /// exec's blocked-pattern check (plan decision 13): file deletion, process control, the registry, network sockets,
    /// endless loops without a break, and quitting the Editor or the player. The check is textual: a comment or a string
    /// literal naming a blocked call is blocked too (decided, not an accident), and `--unsafe` is the only way past it.
    /// </summary>
    public class ExecSafetyTests
    {
        [TestCase("System.IO.File.Delete(\"x\"); return 1;", "System.IO.File.Delete")]
        [TestCase("File.Delete(\"x\"); return 1;", "File.Delete")]
        [TestCase("System.IO.Directory.Delete(\"x\", true); return 1;", "System.IO.Directory.Delete")]
        [TestCase("Directory.Delete(\"x\"); return 1;", "Directory.Delete")]
        [TestCase("FileUtil.DeleteFileOrDirectory(\"Assets/x\"); return 1;", "FileUtil.DeleteFileOrDirectory")]
        [TestCase("return AssetDatabase.DeleteAsset(\"Assets/x.mat\");", "AssetDatabase.DeleteAsset")]
        [TestCase("return AssetDatabase.MoveAssetToTrash(\"Assets/x.mat\");", "AssetDatabase.MoveAssetToTrash")]
        [TestCase("return System.Diagnostics.Process.Start(\"cmd\");", "System.Diagnostics.Process.Start")]
        [TestCase("return Process.Start(\"cmd\");", "Process.Start")]
        [TestCase("var info = new ProcessStartInfo(\"cmd\"); return info;", "ProcessStartInfo")]
        [TestCase("return Microsoft.Win32.Registry.CurrentUser;", "Microsoft.Win32.Registry")]
        [TestCase("return Registry.LocalMachine;", "Registry")]
        [TestCase("RegistryKey key = null; return key;", "RegistryKey")]
        [TestCase("return new System.Net.Sockets.TcpClient();", "System.Net.Sockets")]
        [TestCase("return new TcpClient(\"h\", 1);", "TcpClient")]
        [TestCase("return new TcpListener(1);", "TcpListener")]
        [TestCase("return new UdpClient();", "UdpClient")]
        [TestCase("return new Socket(default, default, default);", "Socket")]
        [TestCase("while(true) { } return 1;", "while(true)")]
        [TestCase("while (true) { x++; }", "while(true)")]
        [TestCase("for(;;) { } return 1;", "for(;;)")]
        [TestCase("for ( ; ; ) { }", "for(;;)")]
        [TestCase("System.Environment.Exit(0); return 1;", "Environment.Exit")]
        [TestCase("Application.Quit(); return 1;", "Application.Quit")]
        [TestCase("EditorApplication.Exit(0); return 1;", "EditorApplication.Exit")]
        public void ABlockedCallIsFoundAndNamed(string code, string pattern)
        {
            Assert.AreEqual(pattern, ExecSafety.FindBlockedPattern(code));
        }

        [TestCase("return 6 * 7;")]
        [TestCase("return System.IO.File.ReadAllText(\"Assets/x.txt\");")]
        [TestCase("return SeatRegistry.Count;")]
        [TestCase("return MyProcess.StartTime;")]
        [TestCase("return Socketed;")]
        [TestCase("while (true) { if (i++ > 3) break; } return i;")]
        [TestCase("for (;;) { break; } return 1;")]
        [TestCase("return UnityEngine.Application.isPlaying;")]
        public void OrdinaryCodeAndLookalikeNamesPass(string code)
        {
            Assert.IsNull(ExecSafety.FindBlockedPattern(code));
        }

        [TestCase("// File.Delete is not called here\nreturn 1;", "File.Delete")]
        [TestCase("/* Process.Start */ return 1;", "Process.Start")]
        [TestCase("return \"EditorApplication.Exit\";", "EditorApplication.Exit")]
        public void ACommentOrAStringNamingABlockedCallIsBlockedBecauseTheCheckIsTextual(string code, string pattern)
        {
            Assert.AreEqual(pattern, ExecSafety.FindBlockedPattern(code));
        }

        [TestCase("File . Delete(\"x\");", "File.Delete")]
        [TestCase("File/**/.Delete(\"x\");", "File.Delete")]
        [TestCase("@File.Delete(\"x\");", "File.Delete")]
        [TestCase("\\u0046ile.Delete(\"x\");", "File.Delete")]
        [TestCase("System .IO\n.File.Delete(\"x\");", "System.IO.File.Delete")]
        public void SpacingCommentsVerbatimPrefixesAndUnicodeEscapesDoNotHideABlockedCall(string code, string pattern)
        {
            Assert.AreEqual(pattern, ExecSafety.FindBlockedPattern(code));
        }

        [Test]
        public void TheRefusalNamesThePatternAndTheSwitchThatSkipsTheCheck()
        {
            Assert.AreEqual(
                "Blocked pattern detected: Code contains blocked pattern: 'System.IO.File.Delete'. Disable safety checks with safety_checks=false if this is intentional.",
                ExecSafety.Refusal("System.IO.File.Delete"));
        }

        [Test]
        public void EmptyCodeHasNoBlockedPattern()
        {
            Assert.IsNull(ExecSafety.FindBlockedPattern(""));
            Assert.IsNull(ExecSafety.FindBlockedPattern(null));
        }
    }
}
