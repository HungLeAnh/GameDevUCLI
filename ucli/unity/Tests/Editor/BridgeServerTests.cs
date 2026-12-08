using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge;
using static Ucli.Tests.AgentWire;

namespace Ucli.Tests
{
    /// <summary>
    /// Real loopback sockets; the request handler is a test lambda instead of the main-thread pump. The ports are a
    /// high range, never the live bridge's 6500-6599 nor the agent tests' 50777-50799.
    /// </summary>
    public class BridgeServerTests
    {
        private const int FirstPort = 50800;
        private const int LastPort = 50899;
        private const int QuietMs = 300;
        private const string Token = "0123456789abcdef0123456789abcdef";

        private BridgeServer _server;

        [SetUp]
        public void CreateServer()
        {
            _server = new BridgeServer();
        }

        [TearDown]
        public void StopServer()
        {
            _server.Stop();
        }

        private int StartServer() => _server.Start(0, FirstPort, LastPort, Token);

        private static string Json(string type, string token = Token, int? timeoutMs = null, JObject parameters = null)
        {
            var envelope = new JObject { ["type"] = type, ["params"] = parameters ?? new JObject() };
            if (token != null) envelope["token"] = token;
            if (timeoutMs != null) envelope["timeout_ms"] = timeoutMs;
            return envelope.ToString();
        }

        private static IPAddress LanAddress() =>
            Dns.GetHostAddresses(Dns.GetHostName())
                .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address));

        // ---- listening ------------------------------------------------------------------------

        [Test]
        public void AConnectingClientReceivesTheBridgeGreeting()
        {
            var port = StartServer();

            using (var client = Connect(port))
                Assert.AreEqual("WELCOME UCLI-BRIDGE 1", ReadHandshake(client.GetStream()));
        }

        [Test]
        public void TheBridgeTakesThePreferredPortWhenItIsFree()
        {
            var preferred = LastPort - 1;

            Assert.AreEqual(preferred, _server.Start(preferred, FirstPort, LastPort, Token));
        }

        [Test]
        public void TheBridgeFallsBackToTheRangeWhenThePreferredPortIsTaken()
        {
            var blocker = new TcpListener(IPAddress.Loopback, 0);
            blocker.Start();
            try
            {
                var taken = ((IPEndPoint)blocker.LocalEndpoint).Port;

                var port = _server.Start(taken, FirstPort, LastPort, Token);

                Assert.That(port, Is.InRange(FirstPort, LastPort));
            }
            finally
            {
                blocker.Stop();
            }
        }

        [Test]
        public void AConnectionToTheMachinesLanAddressIsRefused()
        {
            var lan = LanAddress();
            if (lan == null) Assert.Ignore("this machine has no LAN IPv4 address");
            var port = StartServer();

            using (var client = new TcpClient())
                Assert.Throws<SocketException>(() => client.Connect(lan, port));
        }

        [Test]
        public void StopFreesThePort()
        {
            var port = StartServer();

            _server.Stop();

            var probe = new TcpListener(IPAddress.Loopback, port);
            Assert.DoesNotThrow(() => probe.Start());
            probe.Stop();
        }

        // ---- token ----------------------------------------------------------------------------

        [Test]
        public void ARequestWithTheTokenReachesTheHandler()
        {
            _server.RequestReceived += request => request.Complete(new JObject { ["type"] = request.Type }, "done");
            var port = StartServer();

            var reply = Exchange(port, Json("status"));

            Assert.AreEqual("success", (string)reply["status"]);
            Assert.AreEqual("status", (string)reply["result"]["data"]["type"]);
            Assert.AreEqual("done", (string)reply["result"]["message"]);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("ffffffffffffffffffffffffffffffff")]
        [TestCase("0123456789abcdef0123456789abcde")]
        public void ARequestWithoutTheRightTokenIsRefusedTheConnectionClosedAndNothingRuns(string token)
        {
            var reached = 0;
            _server.RequestReceived += request => { reached++; request.Complete(null); };
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                var reply = Ask(stream, Json("status", token));

                Assert.AreEqual("error", (string)reply["status"]);
                Assert.AreEqual("bad or missing bridge token", (string)reply["error"]);
                Assert.IsTrue(IsClosedByServer(stream));
            }
            Assert.AreEqual(0, reached);
        }

        [Test]
        public void TheRefusalNeverContainsTheToken()
        {
            var port = StartServer();

            var reply = Exchange(port, Json("status", "nope"));

            StringAssert.DoesNotContain(Token, reply.ToString());
        }

        [Test]
        public void ALiteralPingNeedsNoTokenAndTellsNothingButPong()
        {
            var port = StartServer();

            var reply = Exchange(port, "ping");

            Assert.AreEqual("success", (string)reply["status"]);
            Assert.AreEqual(new JObject { ["message"] = "pong" }, reply["result"]);
        }

        [Test]
        public void MorePingsThanTheBudgetBeforeATokenCloseTheConnection()
        {
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                for (var i = 0; i < FramedConversation.MaxPingsBeforeToken; i++)
                    Assert.AreEqual("pong", (string)Ask(stream, "ping")["result"]["message"]);

                var refused = Ask(stream, "ping");

                Assert.AreEqual("error", (string)refused["status"]);
                Assert.IsTrue(IsClosedByServer(stream));
            }
        }

        [Test]
        public void AStrangerThatNeverSendsATokenIsClosedAtTheDeadline()
        {
            _server = new BridgeServer(unauthenticatedDeadlineMs: QuietMs);
            var port = StartServer();

            using (var idle = Connect(port))
                Assert.IsTrue(IsClosedByServer(Greeted(idle)));
        }

        // ---- bad frames -----------------------------------------------------------------------

        [Test]
        public void AnHttpRequestIsClosedWithoutAReplyAndNothingRuns()
        {
            var reached = 0;
            _server.RequestReceived += request => { reached++; request.Complete(null); };
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                var http = Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n");
                stream.Write(http, 0, http.Length);

                Assert.IsTrue(IsClosedByServer(stream));
            }
            Assert.AreEqual(0, reached);
        }

        [Test]
        public void ALengthOverTheRequestCapClosesTheConnection()
        {
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                SendRaw(stream, (ulong)BridgeServer.MaxRequestBytes + 1, new byte[0]);

                Assert.That(() => ReadFrame(stream), Throws.InstanceOf<IOException>());
            }
        }

        [Test]
        public void ALengthOfAllOnesClosesTheConnection()
        {
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                SendRaw(stream, 0xFFFF_FFFF_FFFF_FFFFUL, new byte[0]);

                Assert.That(() => ReadFrame(stream), Throws.InstanceOf<IOException>());
            }
        }

        [Test]
        public void AZeroLengthFrameClosesTheConnection()
        {
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                SendRaw(stream, 0, new byte[0]);

                Assert.That(() => ReadFrame(stream), Throws.InstanceOf<IOException>());
            }
        }

        [Test]
        public void AStrangersFrameOverThePreTokenCapWithoutATokenUpFrontIsRefused()
        {
            var reached = 0;
            _server.RequestReceived += request => { reached++; request.Complete(null); };
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                var junk = new string('x', 4 * FramedConversation.MaxUnauthenticatedFrameBytes);
                SendRaw(stream, (ulong)junk.Length, Encoding.ASCII.GetBytes(junk));

                var reply = JObject.Parse(ReadFrame(stream));

                Assert.AreEqual(BridgeServer.TokenRejected, (string)reply["error"]);
                Assert.IsTrue(IsClosedByServer(stream));
            }
            Assert.AreEqual(0, reached);
        }

        [Test]
        public void ALargeFirstFrameWhoseTokenComesLastIsRefused()
        {
            var reached = 0;
            _server.RequestReceived += request => { reached++; request.Complete(null); };
            var port = StartServer();

            var padded = new JObject
            {
                ["type"] = "exec",
                ["params"] = new JObject { ["code"] = new string('x', FramedConversation.MaxUnauthenticatedFrameBytes) },
                ["token"] = Token,
            };
            var reply = Exchange(port, padded.ToString(Newtonsoft.Json.Formatting.None));

            Assert.AreEqual(BridgeServer.TokenRejected, (string)reply["error"]);
            Assert.AreEqual(0, reached);
        }

        [Test]
        public void ALargeFirstFrameWithTheTokenUpFrontIsServedWhole()
        {
            string code = null;
            _server.RequestReceived += request => { code = (string)request.Params["code"]; request.Complete(null); };
            var port = StartServer();

            var big = new string('x', 3 * FramedConversation.MaxUnauthenticatedFrameBytes);
            var envelope = new JObject { ["token"] = Token, ["type"] = "exec", ["params"] = new JObject { ["code"] = big } };
            var reply = Exchange(port, envelope.ToString(Newtonsoft.Json.Formatting.None));

            Assert.AreEqual("success", (string)reply["status"]);
            Assert.AreEqual(big, code);
        }

        [Test]
        public void AFrameOfExactlyThePreTokenCapIsReadWholeBeforeTheTokenCheck()
        {
            var port = StartServer();
            var cap = FramedConversation.MaxUnauthenticatedFrameBytes;
            var skeleton = new JObject { ["type"] = "status", ["pad"] = "" }.ToString(Newtonsoft.Json.Formatting.None);
            var frame = new JObject { ["type"] = "status", ["pad"] = new string('x', cap - skeleton.Length) }
                .ToString(Newtonsoft.Json.Formatting.None);
            Assert.AreEqual(cap, frame.Length);

            var reply = Exchange(port, frame);

            Assert.AreEqual(BridgeServer.TokenRejected, (string)reply["error"]);
        }

        [Test]
        public void AFrameOfExactlyTheRequestCapIsServed()
        {
            var reached = 0;
            _server.RequestReceived += request => { reached++; request.Complete(null); };
            var port = StartServer();
            var skeleton = new JObject { ["token"] = Token, ["type"] = "status", ["pad"] = "" }.ToString(Newtonsoft.Json.Formatting.None);
            var frame = new JObject { ["token"] = Token, ["type"] = "status", ["pad"] = new string('x', BridgeServer.MaxRequestBytes - skeleton.Length) }
                .ToString(Newtonsoft.Json.Formatting.None);
            Assert.AreEqual(BridgeServer.MaxRequestBytes, frame.Length);

            var reply = Exchange(port, frame);

            Assert.AreEqual("success", (string)reply["status"]);
            Assert.AreEqual(1, reached);
        }

        [Test]
        public void AStrangersStalledPartialFrameIsClosedAtTheDeadline()
        {
            _server = new BridgeServer(unauthenticatedDeadlineMs: QuietMs);
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                SendRaw(stream, 100, new byte[10]);

                Assert.IsTrue(IsClosedByServer(stream));
            }
        }

        [Test]
        public void AStrangerThatDeclaresAHugeFrameAndStallsIsClosedAtTheDeadline()
        {
            _server = new BridgeServer(unauthenticatedDeadlineMs: QuietMs);
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                SendRaw(stream, (ulong)BridgeServer.MaxRequestBytes, Encoding.ASCII.GetBytes(new string('x', 2 * FramedConversation.MaxUnauthenticatedFrameBytes)));

                Assert.IsTrue(IsClosedByServer(stream));
            }
        }

        [Test]
        public void AJsonPingWithoutATokenIsRefusedLikeAnyOtherRequest()
        {
            var reached = 0;
            _server.RequestReceived += request => { reached++; request.Complete(null); };
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                var reply = Ask(stream, "{\"type\":\"ping\"}");

                Assert.AreEqual(BridgeServer.TokenRejected, (string)reply["error"]);
                Assert.IsTrue(IsClosedByServer(stream));
            }
            Assert.AreEqual(0, reached);
        }

        [Test]
        public void AClientThatDisconnectsMidFrameLeavesTheBridgeServing()
        {
            var reached = 0;
            _server.RequestReceived += request => { reached++; request.Complete(null); };
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                Assert.AreEqual("success", (string)Ask(stream, Json("status"))["status"]);
                SendRaw(stream, 100, new byte[10]);
            }

            Assert.AreEqual("success", (string)Exchange(port, Json("status"))["status"]);
            Assert.AreEqual(2, reached);
        }

        [Test]
        public void MalformedJsonFromAStrangerGetsAFixedErrorAndTheConnectionClosed()
        {
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                var reply = Ask(stream, "{not json");

                Assert.AreEqual("bad request", (string)reply["error"]);
                Assert.IsTrue(IsClosedByServer(stream));
            }
        }

        [Test]
        public void ARequestWithoutATypeIsAProtocolError()
        {
            var port = StartServer();

            var reply = Exchange(port, new JObject { ["token"] = Token }.ToString());

            Assert.AreEqual("error", (string)reply["status"]);
            StringAssert.Contains("type", (string)reply["error"]);
        }

        // ---- failures -----------------------------------------------------------------------

        [Test]
        public void AThrowingRequestHandlerBecomesAToolErrorAndTheNextRequestIsServed()
        {
            var calls = 0;
            _server.RequestReceived += request =>
            {
                if (calls++ == 0) throw new InvalidOperationException("kaput");
                request.Complete(new JObject { ["served"] = true });
            };
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                var failed = Ask(stream, Json("test.boom"))["result"];
                var served = Ask(stream, Json("test.boom"))["result"];

                Assert.IsFalse((bool)failed["success"]);
                Assert.AreEqual("test.boom failed: InvalidOperationException: kaput", (string)failed["error"]);
                Assert.IsTrue((bool)served["data"]["served"]);
            }
        }

        [Test]
        public void AThrowingRequestHandlerLeavesOtherConnectionsOpen()
        {
            _server.RequestReceived += request =>
            {
                if (request.Type == "test.boom") throw new InvalidOperationException("kaput");
                request.Complete(null);
            };
            var port = StartServer();

            using (var bystander = Connect(port))
            {
                var bystanderStream = Greeted(bystander);
                Assert.IsTrue((bool)Ask(bystanderStream, Json("test.fine"))["result"]["success"]);

                Exchange(port, Json("test.boom"));

                Assert.IsTrue((bool)Ask(bystanderStream, Json("test.fine"))["result"]["success"]);
            }
        }

        // ---- several clients ------------------------------------------------------------------

        [Test]
        public void TwoClientsAreAnsweredAtTheSameTime()
        {
            var bothArrived = new CountdownEvent(2);
            _server.RequestReceived += request => Task.Run(() =>
            {
                bothArrived.Signal();
                if (bothArrived.Wait(IoTimeoutMs)) request.Complete(new JObject { ["type"] = request.Type });
            });
            var port = StartServer();

            var first = Task.Run(() => Exchange(port, Json("first")));
            var second = Task.Run(() => Exchange(port, Json("second")));

            Assert.IsTrue(Task.WaitAll(new Task[] { first, second }, IoTimeoutMs), "neither client blocks the other");
            Assert.AreEqual("first", (string)first.Result["result"]["data"]["type"]);
            Assert.AreEqual("second", (string)second.Result["result"]["data"]["type"]);
        }

        [Test]
        public void TwoClientsInterleavedAreEachAnsweredInOrder()
        {
            _server.RequestReceived += request => request.Complete(request.Params);
            var port = StartServer();

            using (var first = Connect(port))
            using (var second = Connect(port))
            {
                var firstStream = Greeted(first);
                var secondStream = Greeted(second);
                for (var round = 0; round < 3; round++)
                {
                    SendFrame(firstStream, Json("echo", parameters: new JObject { ["from"] = "first", ["round"] = round }));
                    SendFrame(secondStream, Json("echo", parameters: new JObject { ["from"] = "second", ["round"] = round }));

                    var firstData = JObject.Parse(ReadFrame(firstStream))["result"]["data"];
                    var secondData = JObject.Parse(ReadFrame(secondStream))["result"]["data"];

                    Assert.AreEqual(new JObject { ["from"] = "first", ["round"] = round }, firstData);
                    Assert.AreEqual(new JObject { ["from"] = "second", ["round"] = round }, secondData);
                }
            }
        }

        [Test]
        public void AClientOverTheLimitIsGreetedToldTooManyClientsAndClosed()
        {
            var port = StartServer();
            var admitted = Enumerable.Range(0, BridgeServer.MaxClients).Select(_ => Connect(port)).ToList();
            try
            {
                foreach (var client in admitted) Greeted(client);

                using (var extra = Connect(port))
                {
                    var stream = Greeted(extra);
                    var refusal = JObject.Parse(ReadFrame(stream));

                    Assert.AreEqual("too many clients", (string)refusal["error"]);
                    Assert.IsTrue(IsClosedByServer(stream));
                }
            }
            finally
            {
                foreach (var client in admitted) client.Close();
            }
        }

        [Test]
        public void AFreedSlotAdmitsTheNextClient()
        {
            var port = StartServer();
            var admitted = Enumerable.Range(0, BridgeServer.MaxClients).Select(_ => Connect(port)).ToList();
            foreach (var client in admitted) Greeted(client);
            admitted[0].Close();
            Thread.Sleep(QuietMs);
            try
            {
                Assert.AreEqual("pong", (string)Exchange(port, "ping")["result"]["message"]);
            }
            finally
            {
                foreach (var client in admitted) client.Close();
            }
        }

        // ---- timeouts and stopping ------------------------------------------------------------

        [Test]
        public void ARequestNobodyAnswersTimesOutWithAToolError()
        {
            _server.RequestReceived += request => { };
            var port = StartServer();

            var result = Exchange(port, Json("status", timeoutMs: 100))["result"];

            Assert.IsFalse((bool)result["success"]);
            StringAssert.Contains("timed out", (string)result["error"]);
        }

        [Test]
        public void StopFailsTheRequestInFlightAndItsClientGetsThatReply()
        {
            var received = new ManualResetEventSlim();
            _server.RequestReceived += request => received.Set();
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                var pending = Task.Run(() => Ask(stream, Json("status", timeoutMs: 30000)));
                Assert.IsTrue(received.Wait(IoTimeoutMs));

                _server.Stop();

                Assert.IsTrue(pending.Wait(IoTimeoutMs));
                Assert.AreEqual("the bridge stopped", (string)pending.Result["result"]["error"]);
            }
        }

        [Test]
        public void StopWithAReasonFailsTheRequestInFlightWithThatReason()
        {
            var received = new ManualResetEventSlim();
            _server.RequestReceived += request => received.Set();
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                var pending = Task.Run(() => Ask(stream, Json("status", timeoutMs: 30000)));
                Assert.IsTrue(received.Wait(IoTimeoutMs));

                _server.Stop("the bridge is reloading");

                Assert.IsTrue(pending.Wait(IoTimeoutMs));
                Assert.AreEqual("the bridge is reloading", (string)pending.Result["result"]["error"]);
            }
        }

        [Test]
        public void StopReturnsOnlyOnceTheRequestInFlightHasItsReply()
        {
            var received = new ManualResetEventSlim();
            _server.RequestReceived += request => received.Set();
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                SendFrame(stream, Json("status", timeoutMs: 30000));
                Assert.IsTrue(received.Wait(IoTimeoutMs));

                _server.Stop();

                Assert.IsTrue(stream.DataAvailable, "the reply was written before Stop returned (a domain reload may follow at once)");
                Assert.AreEqual("the bridge stopped", (string)JObject.Parse(ReadFrame(stream))["result"]["error"]);
            }
        }

        [Test]
        public void StopClosesAnIdleClient()
        {
            var port = StartServer();

            using (var client = Connect(port))
            {
                var stream = Greeted(client);

                _server.Stop();

                Assert.IsTrue(IsClosedByServer(stream));
            }
        }

        [Test]
        public void StartWithoutATokenIsRefused()
        {
            Assert.Throws<ArgumentException>(() => _server.Start(0, FirstPort, LastPort, ""));
        }
    }
}
