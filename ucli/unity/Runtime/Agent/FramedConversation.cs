using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Ucli
{
    /// <summary>
    /// One client connection of a ucli peer (the in-game agent or the Editor bridge), from greeting to close: an ASCII
    /// greeting line, then 8-byte big-endian length + UTF-8 JSON frames both ways. A literal `ping` is answered here
    /// and needs no token. Every JSON request must carry the peer's token in `"token"`: this class holds the one
    /// token check of both peers. A request without the right token is refused and its connection closed, and so is
    /// a connection that has not presented the token within <c>unauthenticatedDeadlineMs</c> of being accepted or
    /// that pings more than <see cref="MaxPingsBeforeToken"/> times before it: a stranger cannot hold a connection.
    /// Strangers learn nothing: no parser detail, no token detail. Authenticated requests go to <c>dispatch</c>,
    /// whose return value is the reply frame.
    /// </summary>
    internal sealed class FramedConversation
    {
        public const string BadRequest = "bad request";
        public const string TooManyPings = "too many pings before a token";
        public const int MaxPingsBeforeToken = 3;
        public const int DefaultTimeoutMs = 30000;
        public const int IdleClientTimeoutMs = 120000;
        private const int MaxTimeoutMs = 60 * 60 * 1000;
        private const int HeaderBytes = 8;

        private readonly string _greeting;
        private readonly int _maxRequestBytes;
        private readonly Func<string> _expectedToken;
        private readonly string _tokenRejected;
        private readonly Func<string, JObject, int, string> _dispatch;
        private readonly int _unauthenticatedDeadlineMs;

        /// <param name="expectedToken">The peer's current token (read per request: the agent creates it on Start).</param>
        /// <param name="tokenRejected">The error a request without the right token gets.</param>
        /// <param name="dispatch">(type, params, timeout_ms) of an authenticated request -> its reply JSON.</param>
        public FramedConversation(string greeting, int maxRequestBytes, Func<string> expectedToken, string tokenRejected,
            Func<string, JObject, int, string> dispatch, int unauthenticatedDeadlineMs)
        {
            _greeting = greeting;
            _maxRequestBytes = maxRequestBytes;
            _expectedToken = expectedToken;
            _tokenRejected = tokenRejected;
            _dispatch = dispatch;
            _unauthenticatedDeadlineMs = unauthenticatedDeadlineMs;
        }

        /// <summary>What one connection has proven so far; the deadline clock starts when it is served.</summary>
        private sealed class Visitor
        {
            public bool IsAuthenticated;
            public int PingsLeft = MaxPingsBeforeToken;
            public readonly Stopwatch SinceAccepted = Stopwatch.StartNew();
        }

        /// <summary>
        /// Greets, then answers frame after frame until the client leaves, is refused, or <paramref name="isStopped"/>.
        /// Throws <see cref="InvalidDataException"/> for a frame over the size cap and IOException when a stranger
        /// misses the deadline; the caller closes the connection either way.
        /// </summary>
        public void Run(NetworkStream stream, Func<bool> isStopped)
        {
            WriteAll(stream, Encoding.ASCII.GetBytes(_greeting + "\n"));
            var visitor = new Visitor();
            while (!isStopped())
            {
                var payload = ReadFrame(stream, visitor.IsAuthenticated ? null : visitor.SinceAccepted);
                if (payload == null) return;
                var wasAuthenticated = visitor.IsAuthenticated;
                var reply = Answer(payload, visitor, out var isRefused);
                WriteFrame(stream, reply);
                if (isRefused) return;
                if (visitor.IsAuthenticated && !wasAuthenticated) stream.ReadTimeout = IdleClientTimeoutMs;
            }
        }

        /// <summary>Greets, sends one protocol error and returns: the caller closes the connection (e.g. too many clients).</summary>
        public void Refuse(NetworkStream stream, string error)
        {
            WriteAll(stream, Encoding.ASCII.GetBytes(_greeting + "\n"));
            WriteFrame(stream, AgentRequest.ProtocolError(error));
        }

        private static void WriteFrame(Stream stream, string reply)
        {
            var payload = Encoding.UTF8.GetBytes(reply);
            var frame = new byte[HeaderBytes + payload.Length];
            var length = (ulong)payload.Length;
            for (var i = 0; i < HeaderBytes; i++) frame[i] = (byte)(length >> (8 * (HeaderBytes - 1 - i)));
            Buffer.BlockCopy(payload, 0, frame, HeaderBytes, payload.Length);
            WriteAll(stream, frame);
        }

        // ---- requests -------------------------------------------------------------------------

        /// <summary>The reply to one frame; `isRefused` when the connection must close after it.</summary>
        private string Answer(byte[] payload, Visitor visitor, out bool isRefused)
        {
            isRefused = false;
            var text = Encoding.UTF8.GetString(payload);
            if (text == "ping") return AnswerPing(visitor, out isRefused);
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
            if (!AgentToken.Matches(_expectedToken(), (envelope["token"] as JValue)?.Value as string))
            {
                isRefused = true;
                return AgentRequest.ProtocolError(_tokenRejected);
            }
            visitor.IsAuthenticated = true;
            var type = envelope["type"];
            if (type == null || type.Type != JTokenType.String) return AgentRequest.ProtocolError("the request has no \"type\"");
            return _dispatch((string)type, envelope["params"] as JObject, TimeoutOf(envelope));
        }

        private static string AnswerPing(Visitor visitor, out bool isRefused)
        {
            isRefused = false;
            if (visitor.IsAuthenticated || visitor.PingsLeft-- > 0) return AgentRequest.Pong();
            isRefused = true;
            return AgentRequest.ProtocolError(TooManyPings);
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
        private byte[] ReadFrame(NetworkStream stream, Stopwatch deadlineClock)
        {
            var header = ReadExactly(stream, HeaderBytes, true, deadlineClock);
            if (header == null) return null;
            ulong length = 0;
            foreach (var part in header) length = (length << 8) | part;
            if (length == 0 || length > (ulong)_maxRequestBytes)
                throw new InvalidDataException($"request frame of {length} bytes refused (allowed 1 byte to {_maxRequestBytes / (1024 * 1024)} MB)");
            return ReadExactly(stream, (int)length, false, deadlineClock);
        }

        /// <summary>With a <paramref name="deadlineClock"/>, every read waits only for what is left of the deadline.</summary>
        private byte[] ReadExactly(NetworkStream stream, int count, bool endAllowedBeforeFirstByte, Stopwatch deadlineClock)
        {
            var buffer = new byte[count];
            var read = 0;
            while (read < count)
            {
                if (deadlineClock != null)
                {
                    var remainingMs = _unauthenticatedDeadlineMs - (int)deadlineClock.ElapsedMilliseconds;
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

        private static void WriteAll(Stream stream, byte[] bytes)
        {
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }
    }
}
