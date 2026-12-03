using System;
using System.IO;
using System.Net;
using Stopwatch = System.Diagnostics.Stopwatch;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli
{
    /// <summary>
    /// The agent's TCP endpoint on 127.0.0.1 only. Same wire as the MCP bridge: an ASCII greeting line, then
    /// 8-byte big-endian length + UTF-8 JSON frames both ways. One client at a time, served on a background
    /// thread; each JSON request is raised through <see cref="RequestReceived"/> and its reply awaited for the
    /// client's `timeout_ms`. A literal `ping` frame is answered here, without the main thread, and needs no token
    /// (it tells no more than the greeting does). Every JSON request must carry <see cref="Token"/>: on Android
    /// any installed app can reach 127.0.0.1, so a request without it is refused and its connection closed. A
    /// connection that has not yet presented a valid token must do so within <c>unauthenticatedDeadlineMs</c> of
    /// being accepted and may ping only <see cref="MaxPingsBeforeToken"/> times, so a stranger cannot hold the one slot.
    /// </summary>
    internal sealed class AgentServer
    {
        public const string Greeting = "WELCOME UCLI-AGENT 1";
        public const int MaxRequestBytes = 1024 * 1024; // requests are small; replies are not capped
        public const int DefaultTimeoutMs = 30000;
        public const string TokenRejected = "bad or missing agent token";
        public const string BadRequest = "bad request";
        public const string TooManyPings = "too many pings before a token";
        public const int DefaultUnauthenticatedDeadlineMs = 5000;
        public const int MaxPingsBeforeToken = 3;
        public const string StoppedMessage = "the agent stopped";
        private const int MaxTimeoutMs = 60 * 60 * 1000;
        private const int IdleClientTimeoutMs = 120000;
        private const int SendTimeoutMs = 30000; // a client that stops reading cannot hold the one client slot
        private const int Backlog = 4;
        private const int HeaderBytes = 8;

        private readonly object _gate = new object();
        private TcpListener _listener;
        private TcpClient _client;
        private AgentRequest _inFlight;
        private bool _stopped;
        private readonly int _unauthenticatedDeadlineMs;

        public AgentServer(int unauthenticatedDeadlineMs = DefaultUnauthenticatedDeadlineMs)
        {
            _unauthenticatedDeadlineMs = unauthenticatedDeadlineMs;
        }

        /// <summary>What one connection has proven so far; the deadline clock starts when it is served.</summary>
        private sealed class Visitor
        {
            public bool IsAuthenticated;
            public int PingsLeft = MaxPingsBeforeToken;
            public readonly Stopwatch SinceAccepted = Stopwatch.StartNew();
        }

        public event Action<AgentRequest> RequestReceived;

        /// <summary>The secret JSON requests must carry; created by <see cref="Start"/> (null before).</summary>
        public string Token { get; private set; }

        /// <summary>
        /// Creates the token, binds the first free port of [preferredPort, lastPort] and starts accepting. Returns
        /// the port. Call it off the main thread: it does crypto and socket work.
        /// </summary>
        public int Start(int preferredPort, int lastPort)
        {
            TcpListener listener;
            lock (_gate)
            {
                if (_stopped) throw new ObjectDisposedException(nameof(AgentServer), "the agent server was stopped");
                if (_listener != null) throw new InvalidOperationException("the agent server is already started");
                Token = AgentToken.New();
                _listener = listener = BindFirstFree(preferredPort, lastPort);
            }
            new Thread(() => AcceptLoop(listener)) { IsBackground = true, Name = "ucli-agent" }.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        /// <summary>
        /// Closes the listener and fails the request in flight; its client still gets that reply, then the
        /// connection closes. An idle client is closed at once. Idempotent.
        /// </summary>
        public void Stop()
        {
            TcpListener listener;
            TcpClient idleClient;
            AgentRequest inFlight;
            lock (_gate)
            {
                if (_stopped) return;
                _stopped = true;
                listener = _listener;
                inFlight = _inFlight;
                idleClient = inFlight == null ? _client : null;
            }
            listener?.Stop();
            inFlight?.Fail(StoppedMessage);
            idleClient?.Close();
        }

        private bool IsStopped
        {
            get { lock (_gate) return _stopped; }
        }

        private static TcpListener BindFirstFree(int firstPort, int lastPort)
        {
            for (var port = firstPort; port <= lastPort; port++)
            {
                var candidate = new TcpListener(IPAddress.Loopback, port);
                try
                {
                    candidate.Start(Backlog);
                    return candidate;
                }
                catch (SocketException)
                {
                    candidate.Stop(); // taken: try the next port
                }
            }
            throw new IOException($"no free port on 127.0.0.1 in {firstPort}-{lastPort}");
        }

        // ---- connections ----------------------------------------------------------------------

        private void AcceptLoop(TcpListener listener)
        {
            while (true)
            {
                TcpClient client;
                try
                {
                    client = listener.AcceptTcpClient();
                }
                catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException || ex is InvalidOperationException)
                {
                    if (!IsStopped) Debug.LogWarning($"[ucli] agent stopped accepting: {ex.Message}");
                    return;
                }
                Serve(client);
            }
        }

        private void Serve(TcpClient client)
        {
            lock (_gate)
            {
                if (_stopped) { client.Close(); return; }
                _client = client;
            }
            try
            {
                client.NoDelay = true;
                client.ReceiveTimeout = IdleClientTimeoutMs;
                client.SendTimeout = SendTimeoutMs;
                Converse(client.GetStream());
            }
            catch (InvalidDataException ex)
            {
                Debug.LogWarning($"[ucli] agent dropped a client: {ex.Message}");
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is SocketException)
            {
                // The client went away, idled out, stopped reading, or the server stopped: the next client is served.
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ucli] agent connection failed: {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                lock (_gate) _client = null;
                client.Close();
            }
        }

        /// <summary>Greets, then answers frame after frame until the client leaves, is refused, or the server stops.</summary>
        private void Converse(NetworkStream stream)
        {
            WriteAll(stream, Encoding.ASCII.GetBytes(Greeting + "\n"));
            var visitor = new Visitor();
            while (!IsStopped)
            {
                var payload = ReadFrame(stream, visitor.IsAuthenticated ? null : visitor.SinceAccepted, _unauthenticatedDeadlineMs);
                if (payload == null) return;
                var wasAuthenticated = visitor.IsAuthenticated;
                var reply = Answer(payload, visitor, out var isRefused);
                WriteFrame(stream, Encoding.UTF8.GetBytes(reply));
                if (isRefused) return;
                if (visitor.IsAuthenticated && !wasAuthenticated) stream.ReadTimeout = IdleClientTimeoutMs;
            }
        }

        // ---- requests -------------------------------------------------------------------------

        /// <summary>The reply to one frame; `isRefused` when the request lacked the token (the connection then closes).</summary>
        private string Answer(byte[] payload, Visitor visitor, out bool isRefused)
        {
            isRefused = false;
            var text = Encoding.UTF8.GetString(payload);
            if (text == "ping")
            {
                if (visitor.IsAuthenticated || visitor.PingsLeft-- > 0) return AgentRequest.Pong();
                isRefused = true;
                return AgentRequest.ProtocolError(TooManyPings);
            }
            JObject envelope;
            try
            {
                envelope = JObject.Parse(text);
            }
            catch (JsonException ex)
            {
                // A stranger learns nothing of the parser and loses the connection; a client with a token gets the detail.
                if (visitor.IsAuthenticated) return AgentRequest.ProtocolError($"invalid JSON request: {ex.Message}");
                isRefused = true;
                return AgentRequest.ProtocolError(BadRequest);
            }
            if (!AgentToken.Matches(Token, (envelope["token"] as JValue)?.Value as string))
            {
                isRefused = true;
                return AgentRequest.ProtocolError(TokenRejected);
            }
            visitor.IsAuthenticated = true;
            var type = envelope["type"];
            if (type == null || type.Type != JTokenType.String) return AgentRequest.ProtocolError("the request has no \"type\"");
            return Dispatch(new AgentRequest((string)type, envelope["params"] as JObject), TimeoutOf(envelope));
        }

        private string Dispatch(AgentRequest request, int timeoutMs)
        {
            lock (_gate)
            {
                if (_stopped) request.Fail(StoppedMessage);
                else _inFlight = request;
            }
            if (request.IsDone) return request.Reply.Result;
            var handler = RequestReceived;
            if (handler == null) request.Fail("the agent has no request handler");
            else handler(request);
            if (!request.Reply.Wait(timeoutMs)) request.Expire(timeoutMs);
            lock (_gate) _inFlight = null;
            return request.Reply.Result;
        }

        private static int TimeoutOf(JObject envelope)
        {
            var token = envelope["timeout_ms"];
            var requested = token != null && (token.Type == JTokenType.Integer || token.Type == JTokenType.Float)
                ? token.Value<double>()
                : DefaultTimeoutMs;
            return (int)Math.Max(1, Math.Min(MaxTimeoutMs, requested));
        }

        // ---- framing --------------------------------------------------------------------------

        /// <summary>The next request frame's payload, or null when the client closed the connection between frames.</summary>
        private static byte[] ReadFrame(NetworkStream stream, Stopwatch deadlineClock, int deadlineMs)
        {
            var header = ReadExactly(stream, HeaderBytes, true, deadlineClock, deadlineMs);
            if (header == null) return null;
            ulong length = 0;
            foreach (var part in header) length = (length << 8) | part;
            if (length == 0 || length > MaxRequestBytes)
                throw new InvalidDataException($"request frame of {length} bytes refused (allowed 1 byte to {MaxRequestBytes / (1024 * 1024)} MB)");
            return ReadExactly(stream, (int)length, false, deadlineClock, deadlineMs);
        }

        /// <summary>With a <paramref name="deadlineClock"/>, every read waits only for what is left of the deadline.</summary>
        private static byte[] ReadExactly(NetworkStream stream, int count, bool endAllowedBeforeFirstByte, Stopwatch deadlineClock, int deadlineMs)
        {
            var buffer = new byte[count];
            var read = 0;
            while (read < count)
            {
                if (deadlineClock != null)
                {
                    var remainingMs = deadlineMs - (int)deadlineClock.ElapsedMilliseconds;
                    if (remainingMs <= 0) throw new IOException("no valid token before the deadline");
                    stream.ReadTimeout = remainingMs;
                }
                var got = stream.Read(buffer, read, count - read);
                if (got == 0)
                {
                    if (read == 0 && endAllowedBeforeFirstByte) return null;
                    throw new EndOfStreamException($"connection closed mid-frame ({read}/{count} bytes)");
                }
                read += got;
            }
            return buffer;
        }

        private static void WriteFrame(Stream stream, byte[] payload)
        {
            var frame = new byte[HeaderBytes + payload.Length];
            var length = (ulong)payload.Length;
            for (var i = 0; i < HeaderBytes; i++) frame[i] = (byte)(length >> (8 * (HeaderBytes - 1 - i)));
            Buffer.BlockCopy(payload, 0, frame, HeaderBytes, payload.Length);
            WriteAll(stream, frame);
        }

        private static void WriteAll(Stream stream, byte[] bytes)
        {
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }
    }
}
