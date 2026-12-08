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
    /// Before the token is accepted at most <see cref="MaxUnauthenticatedFrameBytes"/> of a frame are read: a larger
    /// first frame is read on only when its first 64 KB hold the right `"token"` at the top level (clients put it
    /// first), and a frame's buffer grows with the bytes that actually arrive, never to its declared length up front.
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
        public const int MaxUnauthenticatedFrameBytes = 64 * 1024;
        private const int MaxTimeoutMs = 60 * 60 * 1000;
        private const int HeaderBytes = 8;
        private const int ChunkBytes = 64 * 1024;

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
                var payload = ReadFrame(stream, visitor, out var tokenMissing);
                if (tokenMissing)
                {
                    WriteFrame(stream, AgentRequest.ProtocolError(_tokenRejected));
                    return;
                }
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

        /// <summary>`timeout_ms` kept within [1 ms, 1 h]; the default when it is missing or not a finite number.</summary>
        internal static int TimeoutOf(JObject envelope)
        {
            var token = envelope["timeout_ms"];
            var requested = token != null && (token.Type == JTokenType.Integer || token.Type == JTokenType.Float)
                ? token.Value<double>()
                : DefaultTimeoutMs;
            if (double.IsNaN(requested) || double.IsInfinity(requested)) requested = DefaultTimeoutMs;
            return (int)Math.Max(1, Math.Min(MaxTimeoutMs, requested));
        }

        // ---- framing --------------------------------------------------------------------------

        /// <summary>
        /// The next request frame's payload, or null when the client closed the connection between frames.
        /// <paramref name="tokenMissing"/>: a stranger's frame over <see cref="MaxUnauthenticatedFrameBytes"/> whose first
        /// 64 KB do not carry the right token. The rest of it is read into a fixed scratch buffer and dropped (still under
        /// the deadline), so the refusal reaches a client that is still writing instead of a connection reset.
        /// </summary>
        private byte[] ReadFrame(NetworkStream stream, Visitor visitor, out bool tokenMissing)
        {
            tokenMissing = false;
            var deadlineClock = visitor.IsAuthenticated ? null : visitor.SinceAccepted;
            var header = ReadExactly(stream, HeaderBytes, true, deadlineClock);
            if (header == null) return null;
            ulong length = 0;
            foreach (var part in header) length = (length << 8) | part;
            if (length == 0 || length > (ulong)_maxRequestBytes)
                throw new InvalidDataException($"request frame of {length} bytes refused (allowed 1 byte to {_maxRequestBytes / (1024 * 1024)} MB)");
            if (visitor.IsAuthenticated || length <= MaxUnauthenticatedFrameBytes)
                return ReadExactly(stream, (int)length, false, deadlineClock);

            var head = ReadExactly(stream, MaxUnauthenticatedFrameBytes, false, deadlineClock);
            if (!CarriesTokenUpFront(head))
            {
                Discard(stream, length - (ulong)head.Length, deadlineClock);
                tokenMissing = true;
                return null;
            }
            visitor.IsAuthenticated = true; // the whole envelope's token is checked again once it is read
            stream.ReadTimeout = IdleClientTimeoutMs;
            return ReadExactly(stream, (int)length, false, null, head);
        }

        /// <summary>True when the JSON object starting in <paramref name="head"/> has the right top-level `"token"` in it.</summary>
        private bool CarriesTokenUpFront(byte[] head)
        {
            try
            {
                using (var reader = new JsonTextReader(new StringReader(Encoding.UTF8.GetString(head))) { DateParseHandling = DateParseHandling.None })
                {
                    if (!reader.Read() || reader.TokenType != JsonToken.StartObject) return false;
                    while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
                    {
                        if ((string)reader.Value == "token")
                            return reader.Read() && reader.TokenType == JsonToken.String && AgentToken.Matches(_expectedToken(), (string)reader.Value);
                        reader.Skip();
                    }
                    return false;
                }
            }
            catch (JsonException)
            {
                return false; // the head ended (or broke) before a token
            }
        }

        /// <summary>
        /// With a <paramref name="deadlineClock"/>, every read waits only for what is left of the deadline. The buffer
        /// starts at <see cref="ChunkBytes"/> (or the bytes already read, <paramref name="start"/>) and doubles as data
        /// arrives, so a declared length alone allocates nothing.
        /// </summary>
        private byte[] ReadExactly(NetworkStream stream, int count, bool endAllowedBeforeFirstByte, Stopwatch deadlineClock,
            byte[] start = null)
        {
            var read = start?.Length ?? 0;
            var buffer = new byte[Math.Min(count, Math.Max(read, ChunkBytes))];
            if (start != null) Buffer.BlockCopy(start, 0, buffer, 0, read);
            while (read < count)
            {
                if (read == buffer.Length) Array.Resize(ref buffer, (int)Math.Min(count, 2L * buffer.Length));
                if (deadlineClock != null)
                {
                    var remainingMs = _unauthenticatedDeadlineMs - (int)deadlineClock.ElapsedMilliseconds;
                    if (remainingMs <= 0) throw new IOException("no valid token before the deadline");
                    stream.ReadTimeout = remainingMs;
                }
                var got = stream.Read(buffer, read, buffer.Length - read);
                if (got == 0)
                {
                    if (read == 0 && endAllowedBeforeFirstByte) return null;
                    throw new EndOfStreamException($"connection closed mid-frame ({read}/{count} bytes)");
                }
                read += got;
            }
            return buffer;
        }

        private void Discard(NetworkStream stream, ulong count, Stopwatch deadlineClock)
        {
            var scratch = new byte[ChunkBytes];
            while (count > 0)
            {
                var remainingMs = _unauthenticatedDeadlineMs - (int)deadlineClock.ElapsedMilliseconds;
                if (remainingMs <= 0) throw new IOException("no valid token before the deadline");
                stream.ReadTimeout = remainingMs;
                var got = stream.Read(scratch, 0, (int)Math.Min((ulong)scratch.Length, count));
                if (got == 0) throw new EndOfStreamException("connection closed mid-frame");
                count -= (ulong)got;
            }
        }

        private static void WriteAll(Stream stream, byte[] bytes)
        {
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }
    }
}
