using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

namespace Ucli
{
    /// <summary>
    /// The agent's TCP endpoint on 127.0.0.1 only. The wire (greeting, frames, `ping`, the token rule and the
    /// deadline for strangers) is <see cref="FramedConversation"/>'s, shared with ucli's Editor bridge. One client at
    /// a time, served on a background thread; each JSON request is raised through <see cref="RequestReceived"/> and
    /// its reply awaited for the client's `timeout_ms`. Every JSON request must carry <see cref="Token"/>: on Android
    /// any installed app can reach 127.0.0.1. A connection that has not yet presented a valid token must do so within
    /// <c>unauthenticatedDeadlineMs</c> of being accepted and may ping only <see cref="MaxPingsBeforeToken"/> times,
    /// so a stranger cannot hold the one slot.
    /// </summary>
    internal sealed class AgentServer
    {
        public const string Greeting = "WELCOME UCLI-AGENT 1";
        public const int MaxRequestBytes = 1024 * 1024; // requests are small; replies are not capped
        public const string TokenRejected = "bad or missing agent token";
        public const string BadRequest = FramedConversation.BadRequest;
        public const string TooManyPings = FramedConversation.TooManyPings;
        public const int DefaultUnauthenticatedDeadlineMs = 5000;
        public const int MaxPingsBeforeToken = FramedConversation.MaxPingsBeforeToken;
        public const string StoppedMessage = "the agent stopped";
        private const int SendTimeoutMs = 30000; // a client that stops reading cannot hold the one client slot
        private const int Backlog = 4;

        private readonly object _gate = new object();
        private TcpListener _listener;
        private TcpClient _client;
        private AgentRequest _inFlight;
        private bool _stopped;
        private readonly FramedConversation _conversation;

        public AgentServer(int unauthenticatedDeadlineMs = DefaultUnauthenticatedDeadlineMs)
        {
            _conversation = new FramedConversation(Greeting, MaxRequestBytes, () => Token, TokenRejected,
                (type, parameters, timeoutMs) => Dispatch(new AgentRequest(type, parameters), timeoutMs),
                unauthenticatedDeadlineMs);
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
                client.ReceiveTimeout = FramedConversation.IdleClientTimeoutMs;
                client.SendTimeout = SendTimeoutMs;
                _conversation.Run(client.GetStream(), () => IsStopped);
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
    }
}
