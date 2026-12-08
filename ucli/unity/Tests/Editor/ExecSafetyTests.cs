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

        [TestCase("File //x\n.Delete(\"x\");", "File.Delete")]
        [TestCase("System.IO.File // a\r\n . Delete(\"x\");", "System.IO.File.Delete")]
        [TestCase("var u = \"http://\"; File //\n.Delete(\"x\");", "File.Delete")]
        [TestCase("var u = $\"a//{\"//\"}\"; File //\n.Delete(\"x\");", "File.Delete")]
        public void ALineCommentInsideACallDoesNotHideIt(string code, string pattern)
        {
            Assert.AreEqual(pattern, ExecSafety.FindBlockedPattern(code));
        }

        [TestCase("while(true){} // break;", "while(true)")]
        [TestCase("while(true){} /* break; */", "while(true)")]
        [TestCase("while(true){ var s = \"break;\"; }", "while(true)")]
        [TestCase("while(true){ var s = @\"x\"\"break;\"; }", "while(true)")]
        [TestCase("while(true){ var c = '\"'; var s = \"break;\"; }", "while(true)")]
        [TestCase("for(;;){} // break;", "for(;;)")]
        public void ABreakInACommentOrAStringDoesNotExcuseAnEndlessLoop(string code, string pattern)
        {
            Assert.AreEqual(pattern, ExecSafety.FindBlockedPattern(code));
        }

        [TestCase("new FileInfo(p).Delete(); return 1;", "FileInfo.Delete")]
        [TestCase("var f = new System.IO.FileInfo(p); f.Delete(); return 1;", "FileInfo.Delete")]
        [TestCase("new DirectoryInfo(p).Delete(true); return 1;", "DirectoryInfo.Delete")]
        [TestCase("var x = new Process(); x.Start(); return 1;", "new Process")]
        [TestCase("var x = new System.Diagnostics.Process { }; return x;", "new System.Diagnostics.Process")]
        [TestCase("Process.GetProcessById(1).Kill(); return 1;", "Process.Kill")]
        [TestCase("var p = Process.GetCurrentProcess(); p.Kill(); return 1;", "Process.Kill")]
        [TestCase("while(!false) { } return 1;", "while(true)")]
        [TestCase("while ( ! false ) { x++; }", "while(true)")]
        [TestCase("do { x++; } while(true); return 1;", "while(true)")]
        [TestCase("for (int i = 0; ; i++) { } return 1;", "for(;;)")]
        public void TheBypassesTheReviewFoundAreBlocked(string code, string pattern)
        {
            Assert.AreEqual(pattern, ExecSafety.FindBlockedPattern(code));
        }

        [TestCase("return new FileInfo(p).Length;")]
        [TestCase("var list = new List<int>(); list.Remove(1); return list;")]
        [TestCase("return Process.GetCurrentProcess().Id;")]
        [TestCase("while (!done) { done = true; } return 1;")]
        [TestCase("do { x++; } while (x < 3); return x;")]
        [TestCase("for (int i = 0; i < 3; i++) { } return 1;")]
        [TestCase("var u = \"http://example.com\"; return u;")]
        public void LookalikesOfTheNewPatternsPass(string code)
        {
            Assert.IsNull(ExecSafety.FindBlockedPattern(code));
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
