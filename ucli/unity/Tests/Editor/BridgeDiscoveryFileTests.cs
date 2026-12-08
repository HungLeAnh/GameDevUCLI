using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge;

namespace Ucli.Tests
{
    public class BridgeDiscoveryFileTests
    {
        private string _folder;
        private BridgeDiscoveryFile _file;

        [SetUp]
        public void CreateFile()
        {
            _folder = Path.Combine(Path.GetTempPath(), "ucli-discovery-" + Guid.NewGuid().ToString("N"));
            _file = new BridgeDiscoveryFile(Path.Combine(_folder, "bridge-abc.json"));
        }

        [TearDown]
        public void DeleteFolder()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        private static BridgeDiscovery State(int port = 6512) => new BridgeDiscovery
        {
            Port = port,
            Pid = 4242,
            Token = "0123456789abcdef0123456789abcdef",
            UnityVersion = "2022.3.62f3",
            ProjectPath = "D:/Game",
            StartedAt = "2026-12-04T10:00:00Z",
        };

        /// <summary>The file as written: dates stay the strings they are (JObject.Parse would turn them into DateTime).</summary>
        private JObject Written()
        {
            using (var reader = new JsonTextReader(new StringReader(File.ReadAllText(_file.Path))) { DateParseHandling = DateParseHandling.None })
                return JObject.Load(reader);
        }

        [Test]
        public void TheFileIsNamedAfterTheProjectHashInTheStateFolder()
        {
            var path = BridgeDiscoveryFile.PathFor("D:/Game/Assets");

            Assert.AreEqual(AgentPortFile.StateFolder(), Path.GetDirectoryName(path));
            Assert.AreEqual($"bridge-{AgentPortFile.ProjectHash("D:/Game/Assets")}.json", Path.GetFileName(path));
        }

        [Test]
        public void WriteCreatesTheFolderAndRecordsEveryField()
        {
            _file.Write(State());

            var written = Written();
            Assert.AreEqual(6512, (int)written["port"]);
            Assert.AreEqual(4242, (int)written["pid"]);
            Assert.AreEqual("0123456789abcdef0123456789abcdef", (string)written["token"]);
            Assert.IsFalse((bool)written["reloading"]);
            Assert.AreEqual("2022.3.62f3", (string)written["unity_version"]);
            Assert.AreEqual("D:/Game", (string)written["project_path"]);
            Assert.AreEqual("2026-12-04T10:00:00Z", (string)written["started_at"]);
        }

        [Test]
        public void ASecondWriteReplacesTheFirstWithoutLeavingATempFile()
        {
            _file.Write(State(6512));

            _file.Write(State(6513));

            Assert.AreEqual(6513, (int)Written()["port"]);
            Assert.AreEqual(1, Directory.GetFiles(_folder).Length);
        }

        [Test]
        public void MarkReloadingKeepsPortAndTokenAndSetsReloading()
        {
            _file.Write(State());

            _file.MarkReloading();

            var written = Written();
            Assert.IsTrue((bool)written["reloading"]);
            Assert.AreEqual(6512, (int)written["port"]);
            Assert.AreEqual("0123456789abcdef0123456789abcdef", (string)written["token"]);
        }

        [Test]
        public void MarkReloadingBeforeAnyWriteWritesNothing()
        {
            _file.MarkReloading();

            Assert.IsFalse(File.Exists(_file.Path));
        }

        [Test]
        public void WriteDisabledRemovesTheDiscoveryFileAndLeavesOnlyThePid()
        {
            _file.Write(State());

            _file.WriteDisabled(4242);

            Assert.IsFalse(File.Exists(_file.Path));
            Assert.AreEqual(new JObject { ["pid"] = 4242 }, JObject.Parse(File.ReadAllText(_file.DisabledMarkerPath)));
        }

        [Test]
        public void WriteRemovesAnEarlierDisabledMarker()
        {
            _file.WriteDisabled(4242);

            _file.Write(State());

            Assert.IsFalse(File.Exists(_file.DisabledMarkerPath));
            Assert.IsTrue(File.Exists(_file.Path));
        }

        [Test]
        public void DeleteRemovesTheFileAndTheMarker()
        {
            _file.Write(State());
            File.WriteAllText(_file.DisabledMarkerPath, "{}");

            _file.Delete();

            Assert.IsFalse(File.Exists(_file.Path));
            Assert.IsFalse(File.Exists(_file.DisabledMarkerPath));
        }

        [Test]
        public void DeleteWhenNothingWasWrittenDoesNotThrow()
        {
            Assert.DoesNotThrow(() => _file.Delete());
        }
    }
}
