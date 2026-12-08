using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge;
using Ucli.Editor.Bridge.Tools;
using static Ucli.Tests.AgentWire;

namespace Ucli.Tests
{
    /// <summary>
    /// The host on real loopback sockets, with a test tool table, a test SessionState prefix and a discovery file in a
    /// temp folder; no SynchronizationContext, so the test pumps the main thread itself. Ports 50900-50949.
    /// </summary>
    public class BridgeHostTests
    {
        private const int FirstPort = 50900;
        private const int LastPort = 50949;
        private const string SessionPrefix = "Ucli.Tests.BridgeHost.";

        private string _folder;
        private BridgeToolTable _table;
        private BridgeSessionState _session;
        private BridgeDiscoveryFile _discoveryFile;
        private bool _isEnabled;
        private BridgeMainThread _mainThread;
        private BridgeHost _host;

        [SetUp]
        public void CreateHost()
        {
            _folder = Path.Combine(Path.GetTempPath(), "ucli-bridge-host-" + Guid.NewGuid().ToString("N"));
            _table = new BridgeToolTable();
            _session = new BridgeSessionState(SessionPrefix);
            _session.Clear();
            _discoveryFile = new BridgeDiscoveryFile(Path.Combine(_folder, "bridge-test.json"));
            _isEnabled = true;
            _mainThread = new BridgeMainThread(null);
            _host = NewHost(_discoveryFile);
        }

        [TearDown]
        public void ShutDownHost()
        {
            _host.Shutdown();
            _session.Clear();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        private BridgeHost NewHost(BridgeDiscoveryFile discoveryFile) =>
            new BridgeHost(_table, _session, discoveryFile, () => _isEnabled, FirstPort, LastPort, _mainThread);

        private int StartHost()
        {
            Assert.IsTrue(_host.Start().Wait(IoTimeoutMs), "the bridge listens");
            return _host.Port;
        }

        private string Request(string type, JObject parameters = null, int? timeoutMs = null)
        {
            var envelope = new JObject
            {
                ["type"] = type,
                ["params"] = parameters ?? new JObject(),
                ["token"] = _session.LoadOrCreateToken(),
            };
            if (timeoutMs != null) envelope["timeout_ms"] = timeoutMs;
            return envelope.ToString();
        }

        /// <summary>Sends from a pool thread and pumps the main thread (this one) until the reply arrives.</summary>
        private JObject AskPumping(int port, string payload)
        {
            var reply = Task.Run(() => Exchange(port, payload));
            var clock = Stopwatch.StartNew();
            while (!reply.IsCompleted && clock.ElapsedMilliseconds < IoTimeoutMs)
            {
                _mainThread.DrainFromUpdate();
                Thread.Sleep(5);
            }
            Assert.IsTrue(reply.IsCompleted, "a reply within the timeout");
            return reply.Result;
        }

        // ---- requests -------------------------------------------------------------------------

        [Test]
        public void AnUnknownTypeIsRefusedWithoutWaitingForTheMainThread()
        {
            var port = StartHost();

            var result = Exchange(port, Request("no.such-tool"))["result"];

            Assert.IsFalse((bool)result["success"]);
            Assert.AreEqual("unknown tool no.such-tool", (string)result["error"]);
        }

        [Test]
        public void AKnownTypeRunsOnTheMainThreadWithItsParams()
        {
            var mainThread = Thread.CurrentThread.ManagedThreadId;
            var ranOn = -1;
            _table.Register("test.echo", parameters =>
            {
                ranOn = Thread.CurrentThread.ManagedThreadId;
                return UcliToolResult.Ok(parameters, "echoed");
            }, "value");
            var port = StartHost();

            var result = AskPumping(port, Request("test.echo", new JObject { ["value"] = 42 }))["result"];

            Assert.IsTrue((bool)result["success"]);
            Assert.AreEqual(42, (int)result["data"]["value"]);
            Assert.AreEqual("echoed", (string)result["message"]);
            Assert.AreEqual(mainThread, ranOn);
        }

        [Test]
        public void AHandlerThatThrowsBecomesAToolFailureNamingTheType()
        {
            _table.Register("test.boom", _ => throw new InvalidOperationException("kaput"));
            var port = StartHost();

            var result = AskPumping(port, Request("test.boom"))["result"];

            Assert.IsFalse((bool)result["success"]);
            Assert.AreEqual("test.boom failed: InvalidOperationException: kaput", (string)result["error"]);
        }

        [Test]
        public void AfterAHandlerThrowsTheBridgeKeepsServing()
        {
            _table.Register("test.boom", _ => throw new InvalidOperationException("kaput"));
            _table.Register("test.fine", _ => UcliToolResult.Ok(null, "fine"));
            var port = StartHost();
            AskPumping(port, Request("test.boom"));

            var result = AskPumping(port, Request("test.fine"))["result"];

            Assert.AreEqual("fine", (string)result["message"]);
        }

        [Test]
        public void StatusAnswersTheEditorStateSnapshot()
        {
            EditorTools.Register(_table);
            var port = StartHost();

            var result = AskPumping(port, Request("status"))["result"];

            Assert.IsTrue((bool)result["success"]);
            var data = (JObject)result["data"];
            Assert.AreEqual("unity-mcp/editor_state@2", (string)data["schema_version"]);
            CollectionAssert.AreEqual(
                new[] { "schema_version", "observed_at_unix_ms", "sequence", "unity", "editor", "activity", "compilation", "assets", "tests", "transport", "settings" },
                ((JObject)data).Properties().Select(property => property.Name));
            Assert.AreEqual("idle", (string)data["activity"]["phase"]);
            Assert.IsFalse((bool)data["editor"]["play_mode"]["is_playing"]);
        }

        // ---- discovery ------------------------------------------------------------------------

        [Test]
        public void StartWritesTheDiscoveryFileWithPortPidAndToken()
        {
            var port = StartHost();

            var discovery = JObject.Parse(File.ReadAllText(_discoveryFile.Path));

            Assert.AreEqual(port, (int)discovery["port"]);
            Assert.AreEqual(Process.GetCurrentProcess().Id, (int)discovery["pid"]);
            Assert.AreEqual(_session.LoadOrCreateToken(), (string)discovery["token"]);
            Assert.IsFalse((bool)discovery["reloading"]);
        }

        [Test]
        public void ShutdownRemovesTheDiscoveryFileAndClosesThePort()
        {
            var port = StartHost();

            _host.Shutdown();

            Assert.IsFalse(File.Exists(_discoveryFile.Path));
            Assert.AreEqual(0, _host.Port);
            Assert.Throws<System.Net.Sockets.SocketException>(() => Connect(port).Dispose());
        }

        [Test]
        public void TheListeningPortIsRememberedForTheNextStartInThisSession()
        {
            var port = StartHost();
            _mainThread.DrainFromUpdate();
            _host.Shutdown();

            var again = NewHost(_discoveryFile);
            try
            {
                Assert.AreEqual(port, _session.LastPort);
                Assert.IsTrue(again.Start().Wait(IoTimeoutMs));
                Assert.AreEqual(port, again.Port);
            }
            finally
            {
                again.Shutdown();
            }
        }

        // ---- domain reloads -------------------------------------------------------------------

        [Test]
        public void BeforeAReloadTheDiscoveryFileSaysReloadingAndThePortCloses()
        {
            var port = StartHost();

            _host.OnBeforeAssemblyReload();

            var discovery = JObject.Parse(File.ReadAllText(_discoveryFile.Path));
            Assert.IsTrue((bool)discovery["reloading"]);
            Assert.AreEqual(port, (int)discovery["port"]);
            Assert.Throws<System.Net.Sockets.SocketException>(() => Connect(port).Dispose());
        }

        [Test]
        public void ARequestWaitingForTheMainThreadAtAReloadFailsWithTheBridgeIsReloadingAndNeverRuns()
        {
            var ran = false;
            _table.Register("test.mutate", _ => { ran = true; return UcliToolResult.Ok(null); });
            var port = StartHost();
            var request = Request("test.mutate"); // SessionState: main thread only
            var reply = Task.Run(() => Exchange(port, request));
            Thread.Sleep(300); // the request reaches the queue; the main thread (this test) does not drain it

            _host.OnBeforeAssemblyReload();
            _mainThread.DrainFromUpdate();

            Assert.IsTrue(reply.Wait(IoTimeoutMs));
            Assert.IsFalse((bool)reply.Result["result"]["success"]);
            Assert.AreEqual("the bridge is reloading", (string)reply.Result["result"]["error"]);
            Assert.IsFalse(ran);
        }

        [Test]
        public void ARequestWhoseHandlerIsRunningWhenAReloadBeginsIsReportedAsMayHaveRun()
        {
            _table.Register("test.reloads", _ =>
            {
                _host.OnBeforeAssemblyReload(); // a reload that begins inside the handler
                return UcliToolResult.Ok(null);
            });
            var port = StartHost();

            var result = AskPumping(port, Request("test.reloads"))["result"];

            Assert.IsFalse((bool)result["success"]);
            Assert.AreEqual("the bridge began a domain reload while the request was running; it may have run",
                (string)result["error"]);
        }

        [Test]
        public void ARequestThatTimesOutWhileItsHandlerRunsIsReportedAsMayHaveRun()
        {
            _table.Register("test.slow", _ =>
            {
                Thread.Sleep(800);
                return UcliToolResult.Ok(null);
            });
            var port = StartHost();

            var result = AskPumping(port, Request("test.slow", timeoutMs: 200))["result"];

            Assert.IsFalse((bool)result["success"]);
            Assert.AreEqual("timed out after 200 ms while the request was running on the Editor's main thread; it may have run",
                (string)result["error"]);
        }

        [Test]
        public void ARequestThatTimesOutWhileQueuedSaysSoAndNeverRuns()
        {
            var ran = false;
            _table.Register("test.mutate", _ => { ran = true; return UcliToolResult.Ok(null); });
            var port = StartHost();
            var request = Request("test.mutate", timeoutMs: 200); // SessionState: main thread only
            var reply = Task.Run(() => Exchange(port, request));

            Assert.IsTrue(reply.Wait(IoTimeoutMs)); // the main thread (this test) does not drain meanwhile
            _mainThread.DrainFromUpdate();

            Assert.IsFalse((bool)reply.Result["result"]["success"]);
            Assert.AreEqual("timed out after 200 ms waiting for the Editor's main thread (is a modal dialog open?)",
                (string)reply.Result["result"]["error"]);
            Assert.IsFalse(ran);
        }

        [Test]
        public void AfterAReloadTheBridgeIsBackOnTheSamePortWithTheSameTokenAndReady()
        {
            var port = StartHost();
            _mainThread.DrainFromUpdate();
            var token = _session.LoadOrCreateToken();
            _host.OnBeforeAssemblyReload();

            // A reload rebuilds every object: a new host and discovery file over the same SessionState.
            _host = NewHost(new BridgeDiscoveryFile(_discoveryFile.Path));
            StartHost();

            var discovery = JObject.Parse(File.ReadAllText(_discoveryFile.Path));
            Assert.AreEqual(port, _host.Port);
            Assert.AreEqual(port, (int)discovery["port"]);
            Assert.AreEqual(token, (string)discovery["token"]);
            Assert.IsFalse((bool)discovery["reloading"]);
            Assert.AreEqual("success", (string)AskPumping(port, Request("no.such-tool"))["status"]);
        }

        // ---- the per-user switch --------------------------------------------------------------

        [Test]
        public void WithTheBridgeOffNoPortOpensAndOnlyTheDisabledMarkerIsWritten()
        {
            _isEnabled = false;

            _host.Start().Wait(IoTimeoutMs);

            Assert.AreEqual(0, _host.Port);
            Assert.IsFalse(File.Exists(_discoveryFile.Path));
            var marker = JObject.Parse(File.ReadAllText(_discoveryFile.DisabledMarkerPath));
            Assert.AreEqual(Process.GetCurrentProcess().Id, (int)marker["pid"]);
            StringAssert.DoesNotContain("token", marker.ToString());
        }

        [Test]
        public void WithTheBridgeOffNothingListensInThePortRange()
        {
            _isEnabled = false;

            _host.Start().Wait(IoTimeoutMs);

            for (var port = FirstPort; port <= LastPort; port++)
            {
                var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
                probe.Start();
                probe.Stop();
            }
        }

        // ---- where the bridge runs -----------------------------------------------------------

        [Test]
        public void AnAssetImportWorkerGetsNoBridgeAndLeavesTheDiscoveryFileAlone()
        {
            var editorHost = BridgeHost.CreateForEditor(isAssetImportWorker: true, _discoveryFile);

            Assert.IsNull(editorHost);
            Assert.IsFalse(File.Exists(_discoveryFile.Path), "no discovery file");
            Assert.IsFalse(File.Exists(_discoveryFile.DisabledMarkerPath), "no disabled marker");
        }
    }
}
