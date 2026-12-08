using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Ucli.Editor.Bridge;

namespace Ucli.Tests
{
    /// <summary>
    /// The token files (bridge discovery file, agent port file) on macOS / Linux: the state folder 0700 and each file 0600
    /// before a byte of its content (or, for the discovery file, before the rename that publishes it). The chmod calls go
    /// to a recorder here, so these run on any OS.
    /// </summary>
    public class PrivateFilesTests
    {
        private string _folder;
        private readonly List<string> _calls = new List<string>();

        [SetUp]
        public void CreateFolder()
        {
            _folder = Path.Combine(Path.GetTempPath(), "ucli-private-" + Guid.NewGuid().ToString("N"), ".ucli");
            _calls.Clear();
        }

        [TearDown]
        public void DeleteFolder()
        {
            var parent = Path.GetDirectoryName(_folder);
            if (Directory.Exists(parent)) Directory.Delete(parent, true);
        }

        /// <summary>Records "mode path (bytes in the file at that moment)" for each chmod.</summary>
        private PrivateFiles Posix(bool succeeds = true) => new PrivateFiles(true, (path, mode) =>
        {
            var size = File.Exists(path) ? new FileInfo(path).Length.ToString() : "dir";
            _calls.Add($"{Convert.ToString(mode, 8)} {Path.GetFileName(path)} ({size})");
            return succeeds;
        });

        private static BridgeDiscovery State() => new BridgeDiscovery
        {
            Port = 6512, Pid = 4242, Token = "0123456789abcdef0123456789abcdef", UnityVersion = "2022.3.62f3",
            ProjectPath = "D:/Game", StartedAt = "2026-12-04T10:00:00Z",
        };

        [Test]
        public void OnPosixTheDiscoveryFileIsOwnerOnlyBeforeItHoldsTheTokenAndBeforeTheRename()
        {
            var file = new BridgeDiscoveryFile(Path.Combine(_folder, "bridge-abc.json"), Posix());

            file.Write(State());

            CollectionAssert.AreEqual(new[] { "700 .ucli (dir)", "600 bridge-abc.json.tmp (0)" }, _calls);
            StringAssert.Contains("0123456789abcdef0123456789abcdef", File.ReadAllText(file.Path));
        }

        [Test]
        public void OnPosixTheDisabledMarkerIsOwnerOnlyToo()
        {
            var file = new BridgeDiscoveryFile(Path.Combine(_folder, "bridge-abc.json"), Posix());

            file.WriteDisabled(4242);

            CollectionAssert.Contains(_calls, "600 bridge-abc.disabled.tmp (0)");
        }

        [Test]
        public void WhenTheFileCannotBeMadeOwnerOnlyNoTokenIsWrittenAnywhere()
        {
            var file = new BridgeDiscoveryFile(Path.Combine(_folder, "bridge-abc.json"), Posix(succeeds: false));

            Assert.Throws<IOException>(() => file.Write(State()));

            Assert.IsFalse(File.Exists(file.Path));
            Assert.IsFalse(File.Exists(file.Path + ".tmp"));
        }

        [Test]
        public void OnWindowsNothingIsChmodded()
        {
            var file = new BridgeDiscoveryFile(Path.Combine(_folder, "bridge-abc.json"), new PrivateFiles(false, (p, m) => { _calls.Add(p); return true; }));

            file.Write(State());

            CollectionAssert.IsEmpty(_calls);
            Assert.IsTrue(File.Exists(file.Path));
        }

        [Test]
        public void AFolderThatExistedAndIsNotTheUcliFolderKeepsItsMode()
        {
            var shared = Path.Combine(Path.GetDirectoryName(_folder), "shared");
            Directory.CreateDirectory(shared);
            var file = new BridgeDiscoveryFile(Path.Combine(shared, "bridge-abc.json"), Posix());

            file.Write(State());

            CollectionAssert.AreEqual(new[] { "600 bridge-abc.json.tmp (0)" }, _calls);
        }

        [Test]
        public void OnPosixTheAgentPortFileIsOwnerOnlyBeforeItHoldsTheToken()
        {
            var path = Path.Combine(_folder, "agent-abc.json");
            var portFile = new AgentPortFile(() => path, Posix());

            portFile.Write(50777, "feedfacefeedfacefeedfacefeedface");

            CollectionAssert.AreEqual(new[] { "700 .ucli (dir)", "600 agent-abc.json (0)" }, _calls);
            StringAssert.Contains("feedface", File.ReadAllText(path));
        }

        [Test]
        public void WhenTheAgentPortFileCannotBeMadeOwnerOnlyItIsNotLeftBehind()
        {
            var path = Path.Combine(_folder, "agent-abc.json");
            var portFile = new AgentPortFile(() => path, Posix(succeeds: false));

            Assert.Throws<IOException>(() => portFile.Write(50777, "feedfacefeedfacefeedfacefeedface"));

            Assert.IsFalse(File.Exists(path));
        }

        [Test]
        public void TheModesAreOwnerOnly()
        {
            Assert.AreEqual("700", Convert.ToString(PrivateFiles.FolderMode, 8));
            Assert.AreEqual("600", Convert.ToString(PrivateFiles.OwnerOnlyFileMode, 8));
        }
    }
}
