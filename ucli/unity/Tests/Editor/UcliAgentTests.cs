using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static Ucli.Tests.AgentWire;

namespace Ucli.Tests
{
    /// <summary>
    /// The agent's lifecycle without a MonoBehaviour: <see cref="AgentHost"/> listens, announces its port and token
    /// in a port file, answers requests when pumped, and cleans up on Shutdown. Ports are a high range, never 7777-7799.
    /// </summary>
    public class UcliAgentTests
    {
        private const int FirstPort = 50800;
        private const int LastPort = 50820;

        private string _folder;
        private string _portFilePath;
        private AgentHost _host;

        [SetUp]
        public void CreateFolder()
        {
            _folder = Path.Combine(Path.GetTempPath(), "ucli-agent-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _portFilePath = Path.Combine(_folder, "agent.json");
        }

        [TearDown]
        public void ShutDownAndClean()
        {
            _host?.Shutdown();
            Directory.Delete(_folder, true);
        }

        private AgentHost NewHost()
        {
            return _host = new AgentHost(FirstPort, LastPort, new AgentPortFile(() => _portFilePath), false);
        }

        private static void Listening(AgentHost host)
        {
            Assert.IsTrue(host.Start().Wait(IoTimeoutMs), "the listener came up");
        }

        // ---- port file ------------------------------------------------------------------------

        [Test]
        public void ThePortFileNamesThePortAndTokenOnceTheListenerIsUp()
        {
            var host = NewHost();

            Listening(host);

            var announced = JObject.Parse(File.ReadAllText(_portFilePath));
            Assert.That(host.Port, Is.InRange(FirstPort, LastPort));
            Assert.AreEqual(host.Port, (int)announced["port"]);
            Assert.AreEqual(host.Token, (string)announced["token"]);
            StringAssert.IsMatch("^[0-9a-f]{32}$", host.Token);
        }

        [Test]
        public void ShutdownDeletesThePortFileAndZeroesThePort()
        {
            var host = NewHost();
            Listening(host);

            host.Shutdown();

            Assert.IsFalse(File.Exists(_portFilePath));
            Assert.AreEqual(0, host.Port);
        }

        [Test]
        public void ShutdownTwiceIsHarmless()
        {
            var host = NewHost();
            Listening(host);

            host.Shutdown();

            Assert.DoesNotThrow(host.Shutdown);
        }

        [Test]
        public void AHostShutDownBeforeItsListenerIsUpAnnouncesNothing()
        {
            var host = NewHost();
            var listening = host.Start();

            host.Shutdown();

            Assert.IsTrue(listening.Wait(IoTimeoutMs));
            Assert.AreEqual(0, host.Port);
            Assert.IsFalse(File.Exists(_portFilePath));
        }

        // ---- device file location -------------------------------------------------------------

        [Test]
        public void TheDeviceFileLivesInTheFolderItsResolverNames()
        {
            var portFile = AgentPortFile.ForDevice(() => "/data/user/0/com.example.game/files");

            Assert.AreEqual(Path.Combine("/data/user/0/com.example.game/files", "ucli-agent.json"), portFile.Path);
        }

        [Test]
        public void APlayerHostLeavesItsFilesFolderUnresolvedWhenCreated()
        {
            var resolutions = 0;

            AgentHost.ForPlayer(() => { resolutions++; return _folder; });

            Assert.AreEqual(0, resolutions, "created on the main thread, so no JNI or disk work may happen yet");
        }

        [Test]
        public void TheDeviceFolderIsResolvedOnceOnTheListenerThreadAndHoldsTheToken()
        {
            var callerThread = Thread.CurrentThread.ManagedThreadId;
            var resolverThreads = new List<int>();
            var host = _host = new AgentHost(FirstPort, LastPort,
                AgentPortFile.ForDevice(() => { resolverThreads.Add(Thread.CurrentThread.ManagedThreadId); return _folder; }), true);

            Listening(host);

            Assert.AreEqual(1, resolverThreads.Count);
            Assert.AreNotEqual(callerThread, resolverThreads[0]);
            var announced = JObject.Parse(File.ReadAllText(Path.Combine(_folder, AgentPortFile.DeviceFileName)));
            Assert.AreEqual(host.Token, (string)announced["token"]);
        }

        [Test]
        public void AFolderThatCannotBeResolvedLeavesTheAgentListeningWithoutAFile()
        {
            var host = _host = new AgentHost(FirstPort, LastPort,
                AgentPortFile.ForDevice(() => throw new InvalidOperationException("no JVM")), true);

            var listening = host.Start();

            Assert.IsTrue(listening.Wait(IoTimeoutMs), "the listener came up");
            Assert.That(host.Port, Is.InRange(FirstPort, LastPort), "still reachable; the token is in logcat");
            CollectionAssert.IsEmpty(Directory.GetFiles(_folder));
        }

        [Test]
        public void ANonAndroidPlayerKeepsItsFileInThePersistentDataPath()
        {
            Assert.AreEqual(Application.persistentDataPath, PlayerFilesFolder.Resolver()());
        }

        [Test]
        public void TheTokenLogLineIsTheOneTheClientParses()
        {
            Assert.AreEqual("UCLI-AGENT token=0123456789abcdef0123456789abcdef port=7777",
                AgentHost.TokenLogLine(7777, "0123456789abcdef0123456789abcdef"));
        }

        // ---- pump -----------------------------------------------------------------------------

        [Test]
        public void ARequestIsAnsweredWhenTheHostIsPumped()
        {
            var host = NewHost();
            Listening(host);
            var request = new JObject { ["type"] = "ui", ["params"] = new JObject(), ["token"] = host.Token }.ToString();

            var reply = Task.Run(() => Exchange(host.Port, request));
            var deadline = DateTime.UtcNow.AddMilliseconds(IoTimeoutMs);
            while (!reply.IsCompleted && DateTime.UtcNow < deadline) host.Pump();

            Assert.IsTrue(reply.IsCompleted, "answered while pumping");
            Assert.IsTrue((bool)reply.Result["result"]["success"]);
        }

        // ---- gates and guards -----------------------------------------------------------------

        [TestCase(true, false, true)]
        [TestCase(true, true, true)]
        [TestCase(false, true, true)]
        [TestCase(false, false, false)]
        public void APlayerAgentStartsOnlyInADevelopmentBuild(bool isEditor, bool isDebugBuild, bool starts)
        {
            Assert.AreEqual(starts, UcliAgent.MayRun(isEditor, isDebugBuild));
        }

        [Test]
        public void LogOnceWarnsOncePerDistinctMessage()
        {
            var once = new LogOnce();

            once.Warn("[ucli] boom");
            once.Warn("[ucli] boom");
            once.Warn("[ucli] other");

            LogAssert.Expect(LogType.Warning, "[ucli] boom");
            LogAssert.Expect(LogType.Warning, "[ucli] other");
            LogAssert.NoUnexpectedReceived();
        }
    }
}
