using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using static Ucli.Tests.AgentWire;

namespace Ucli.Tests
{
    /// <summary>
    /// Real loopback sockets; the request handler is a test lambda instead of the main-thread pump. The ports are
    /// a high range, never 7777-7799, so a live Play-mode agent is not disturbed.
    /// </summary>
    public class AgentServerTests
    {
        private const int FirstPort = 50777;
        private const int LastPort = 50799;
        private const int QuietMs = 300;
        private const int OneMegabyte = 1024 * 1024;

        private AgentServer _server;
        private TcpListener _blocker;

        [SetUp]
        public void CreateServer()
        {
            _server = new AgentServer();
        }

        [TearDown]
        public void StopEverything()
        {
            _server.Stop();
            _blocker?.Stop();
        }

        // ---- helpers --------------------------------------------------------------------------

        private const string ServerToken = "<server token>";

        /// <summary>A JSON request carrying the server's token by default; another token, or none (null).</summary>
        private string Json(string type, string parameters = "{}", int? timeoutMs = null, string token = ServerToken)
        {
            var envelope = new JObject { ["type"] = type, ["params"] = JObject.Parse(parameters) };
            if (timeoutMs != null) envelope["timeout_ms"] = timeoutMs;
            var presented = token == ServerToken ? _server.Token : token;
            if (presented != null) envelope["token"] = presented;
            return envelope.ToString();
        }

        private static bool CanBind(int port)
        {
            var probe = new TcpListener(IPAddress.Loopback, port);
            try
            {
                probe.Start();
                return true;
            }
            catch (SocketException)
            {
                return false;
            }
            finally
            {
                probe.Stop();
            }
        }

        private int OccupyAFreePort()
        {
            _blocker = new TcpListener(IPAddress.Loopback, 0);
            _blocker.Start();
            return ((IPEndPoint)_blocker.LocalEndpoint).Port;
        }

        // ---- listening ------------------------------------------------------------------------

        [Test]
        public void StartReturnsAPortInsideTheRequestedRange()
        {
            var port = _server.Start(FirstPort, LastPort);

            Assert.That(port, Is.InRange(FirstPort, LastPort));
            Assert.IsFalse(CanBind(port));
        }

        [Test]
        public void AConnectingClientReceivesTheAgentHandshakeLine()
        {
            var port = _server.Start(FirstPort, LastPort);

            using (var client = Connect(port))
                Assert.AreEqual("WELCOME UCLI-AGENT 1", ReadHandshake(client.GetStream()));
        }

        [Test]
        public void StartSkipsAPortThatIsAlreadyTaken()
        {
            var taken = OccupyAFreePort();

            var port = _server.Start(taken, taken + 10);

            Assert.That(port, Is.GreaterThan(taken).And.AtMost(taken + 10));
        }

        [Test]
        public void StartFailsWhenEveryPortInTheRangeIsTaken()
        {
            var taken = OccupyAFreePort();

            var error = Assert.Throws<IOException>(() => _server.Start(taken, taken));
            StringAssert.Contains(taken.ToString(), error.Message);
        }

        [Test]
        public void StopFreesThePort()
        {
            var port = _server.Start(FirstPort, LastPort);

            _server.Stop();

            Assert.IsTrue(CanBind(port));
        }

        [Test]
        public void AServerStoppedBeforeItStartedRefusesToStart()
        {
            _server.Stop();

            Assert.Throws<ObjectDisposedException>(() => _server.Start(FirstPort, LastPort));
        }

        // ---- token ----------------------------------------------------------------------------

        [Test]
        public void StartCreatesA128BitHexToken()
        {
            _server.Start(FirstPort, LastPort);

            StringAssert.IsMatch("^[0-9a-f]{32}$", _server.Token);
        }

        [Test]
        public void EachServerHasItsOwnToken()
        {
            var other = new AgentServer();
            try
            {
                _server.Start(FirstPort, LastPort);
                other.Start(FirstPort, LastPort);

                Assert.AreNotEqual(_server.Token, other.Token);
            }
            finally
            {
                other.Stop();
            }
        }

        [Test]
        public void ARequestWithTheTokenReachesTheHandler()
        {
            _server.RequestReceived += request => request.Complete(new JObject { ["echo"] = request.Type + ":" + request.Params["x"] });
            var port = _server.Start(FirstPort, LastPort);

            var reply = Exchange(port, Json("echo", "{\"x\":5}"));

            Assert.AreEqual("success", (string)reply["status"]);
            Assert.IsTrue((bool)reply["result"]["success"]);
            Assert.AreEqual("echo:5", (string)reply["result"]["data"]["echo"]);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("00000000000000000000000000000000")]
        public void ARequestWithoutTheRightTokenIsRefusedAndTheConnectionClosed(string token)
        {
            var reached = 0;
            _server.RequestReceived += request => { reached++; request.Complete(null); };
            var port = _server.Start(FirstPort, LastPort);

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                var reply = Ask(stream, Json("set", token: token));

                Assert.AreEqual("error", (string)reply["status"]);
                Assert.AreEqual("bad or missing agent token", (string)reply["error"]);
                Assert.IsTrue(IsClosedByServer(stream));
            }
            Assert.AreEqual(0, reached);
        }

        [Test]
        public void ATokenThatIsNotAStringIsRefused()
        {
            var port = _server.Start(FirstPort, LastPort);

            var reply = Exchange(port, "{\"type\":\"get\",\"params\":{},\"token\":{\"a\":1}}");

            Assert.AreEqual("bad or missing agent token", (string)reply["error"]);
        }

        [Test]
        public void ALiteralPingNeedsNoToken()
        {
            var port = _server.Start(FirstPort, LastPort);

            var reply = Exchange(port, "ping");

            Assert.AreEqual("success", (string)reply["status"]);
            Assert.AreEqual("pong", (string)reply["result"]["message"]);
        }

        // ---- replies --------------------------------------------------------------------------

        [Test]
        public void AFailedRequestRepliesWithSuccessFalseAndTheError()
        {
            _server.RequestReceived += request => request.Fail("no such thing");
            var port = _server.Start(FirstPort, LastPort);

            var result = Exchange(port, Json("get"))["result"];

            Assert.IsFalse((bool)result["success"]);
            Assert.AreEqual("no such thing", (string)result["error"]);
        }

        [Test]
        public void ARequestNobodyCompletesTimesOutWithAnError()
        {
            _server.RequestReceived += request => { };
            var port = _server.Start(FirstPort, LastPort);

            var result = Exchange(port, Json("ui", timeoutMs: 100))["result"];

            Assert.IsFalse((bool)result["success"]);
            StringAssert.Contains("timed out", (string)result["error"]);
        }

        [Test]
        public void ARequestWithoutAHandlerFailsAtOnce()
        {
            var port = _server.Start(FirstPort, LastPort);

            var result = Exchange(port, Json("ui"))["result"];

            StringAssert.Contains("no request handler", (string)result["error"]);
        }

        [Test]
        public void MalformedJsonFromAnUnauthenticatedClientGetsAFixedErrorAndTheConnectionClosed()
        {
            var port = _server.Start(FirstPort, LastPort);

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                var reply = Ask(stream, "{not json");

                Assert.AreEqual("error", (string)reply["status"]);
                Assert.AreEqual("bad request", (string)reply["error"]);
                Assert.IsTrue(IsClosedByServer(stream));
            }
        }

        [Test]
        public void MalformedJsonFromAnAuthenticatedClientGetsTheDetailAndTheConnectionStaysOpen()
        {
            _server.RequestReceived += request => request.Complete(null);
            var port = _server.Start(FirstPort, LastPort);

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                Ask(stream, Json("get"));
                var reply = Ask(stream, "{not json");

                StringAssert.Contains("JSON", (string)reply["error"]);
                Assert.AreEqual("pong", (string)Ask(stream, "ping")["result"]["message"]);
            }
        }

        // ---- the slot cannot be held by a stranger -------------------------------------------

        [Test]
        public void AnUnauthenticatedClientThatStaysIdleIsClosedAtTheDeadlineAndTheNextClientIsServed()
        {
            _server = new AgentServer(unauthenticatedDeadlineMs: QuietMs);
            var port = _server.Start(FirstPort, LastPort);

            using (var idle = Connect(port))
            {
                var stream = Greeted(idle);

                Assert.IsTrue(IsClosedByServer(stream), "closed without ever sending a token");
            }
            Assert.AreEqual("pong", (string)Exchange(port, "ping")["result"]["message"]);
        }

        [Test]
        public void AnUnauthenticatedClientThatKeepsPingingIsClosedAtTheDeadlineAndTheNextClientIsServed()
        {
            _server = new AgentServer(unauthenticatedDeadlineMs: QuietMs);
            var port = _server.Start(FirstPort, LastPort);

            using (var stranger = Connect(port))
            {
                var stream = Greeted(stranger);
                Assert.AreEqual("pong", (string)Ask(stream, "ping")["result"]["message"]);
                Thread.Sleep(QuietMs + 100);

                Assert.IsTrue(IsClosedByServer(stream));
            }
            Assert.AreEqual("pong", (string)Exchange(port, "ping")["result"]["message"]);
        }

        [Test]
        public void MorePingsThanTheBudgetBeforeATokenCloseTheConnection()
        {
            var port = _server.Start(FirstPort, LastPort);

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                for (var i = 0; i < AgentServer.MaxPingsBeforeToken; i++)
                    Assert.AreEqual("pong", (string)Ask(stream, "ping")["result"]["message"]);

                var refused = Ask(stream, "ping");

                Assert.AreEqual("error", (string)refused["status"]);
                Assert.IsTrue(IsClosedByServer(stream));
            }
        }

        [Test]
        public void AnAuthenticatedClientIsNotClosedByTheDeadlineAndMayPingFreely()
        {
            _server = new AgentServer(unauthenticatedDeadlineMs: QuietMs);
            _server.RequestReceived += request => request.Complete(null);
            var port = _server.Start(FirstPort, LastPort);

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                Assert.AreEqual("success", (string)Ask(stream, Json("get"))["status"]);
                Thread.Sleep(QuietMs + 200);

                for (var i = 0; i < AgentServer.MaxPingsBeforeToken + 2; i++)
                    Assert.AreEqual("pong", (string)Ask(stream, "ping")["result"]["message"]);
            }
        }

        [Test]
        public void ACompletionAfterTheTimeoutSendsNoSecondReplyAndTheNextRequestGetsItsOwn()
        {
            AgentRequest late = null;
            _server.RequestReceived += request =>
            {
                if (request.Type == "slow") late = request;
                else request.Complete(new JObject { ["op"] = request.Type });
            };
            var port = _server.Start(FirstPort, LastPort);

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                var expired = Ask(stream, Json("slow", timeoutMs: 100));
                late.Complete(new JObject { ["op"] = "slow" });
                var next = Ask(stream, Json("fast"));

                StringAssert.Contains("timed out", (string)expired["result"]["error"]);
                Assert.AreEqual("fast", (string)next["result"]["data"]["op"]);
                Assert.IsFalse(client.Client.Poll(QuietMs * 1000, SelectMode.SelectRead), "no stray reply follows");
            }
        }

        // ---- framing --------------------------------------------------------------------------

        [Test]
        public void AFrameOverOneMegabyteClosesTheConnection()
        {
            var port = _server.Start(FirstPort, LastPort);

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                SendRaw(stream, OneMegabyte + 1, new byte[0]);
                Assert.Throws<EndOfStreamException>(() => ReadFrame(stream));
            }
        }

        [Test]
        public void AFrameOfExactlyOneMegabyteIsReadAndAnswered()
        {
            var port = _server.Start(FirstPort, LastPort);
            var payload = "{" + new string(' ', OneMegabyte - 2) + "}";

            var reply = Exchange(port, payload);

            Assert.AreEqual("bad or missing agent token", (string)reply["error"]);
        }

        [Test]
        public void AZeroLengthFrameClosesTheConnection()
        {
            var port = _server.Start(FirstPort, LastPort);

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                SendRaw(stream, 0, new byte[0]);
                Assert.Throws<EndOfStreamException>(() => ReadFrame(stream));
            }
        }

        [Test]
        public void AClientThatDisconnectsMidFrameDoesNotStopTheServer()
        {
            var port = _server.Start(FirstPort, LastPort);

            using (var client = Connect(port))
                SendRaw(Greeted(client), 100, new byte[10]);

            Assert.AreEqual("pong", (string)Exchange(port, "ping")["result"]["message"]);
        }

        // ---- clients and stopping -------------------------------------------------------------

        [Test]
        public void TheNextClientIsServedAfterThePreviousOneDisconnects()
        {
            var port = _server.Start(FirstPort, LastPort);

            Exchange(port, "ping");

            Assert.AreEqual("pong", (string)Exchange(port, "ping")["result"]["message"]);
        }

        [Test]
        public void ASecondClientIsGreetedOnlyAfterTheFirstDisconnects()
        {
            var port = _server.Start(FirstPort, LastPort);

            using (var first = Connect(port))
            using (var second = Connect(port))
            {
                Greeted(first);

                Assert.IsFalse(second.Client.Poll(QuietMs * 1000, SelectMode.SelectRead), "no greeting while the first is connected");
                first.Close();
                Assert.AreEqual("WELCOME UCLI-AGENT 1", ReadHandshake(second.GetStream()));
            }
        }

        [Test]
        public void StopFailsTheRequestInFlightAndTheClientGetsThatReply()
        {
            var received = new ManualResetEventSlim();
            _server.RequestReceived += request => received.Set();
            var port = _server.Start(FirstPort, LastPort);

            using (var client = Connect(port))
            {
                var stream = Greeted(client);
                var pending = Task.Run(() => Ask(stream, Json("wait_ui", timeoutMs: 30000)));
                Assert.IsTrue(received.Wait(IoTimeoutMs), "the request reached the handler");

                _server.Stop();

                Assert.IsTrue(pending.Wait(IoTimeoutMs), "the client got a reply");
                Assert.AreEqual("the agent stopped", (string)pending.Result["result"]["error"]);
                Assert.IsTrue(IsClosedByServer(stream));
            }
        }

        [Test]
        public void StopClosesAnIdleClient()
        {
            var port = _server.Start(FirstPort, LastPort);

            using (var client = Connect(port))
            {
                var stream = Greeted(client);

                _server.Stop();

                Assert.IsTrue(IsClosedByServer(stream));
            }
        }
    }
}
