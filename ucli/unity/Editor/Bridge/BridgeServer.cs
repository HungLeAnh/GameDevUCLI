using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Ucli.Editor.Bridge
{
    /// <summary>
    /// ucli's Editor bridge endpoint, on 127.0.0.1 only. The wire is <see cref="FramedConversation"/>'s (greeting,
    /// frames, `ping`, the token rule, the deadline for strangers). Up to <see cref="MaxClients"/> connections, one
    /// thread each; a connection over the limit is greeted, told <see cref="TooManyClients"/> and closed. Each
    /// authenticated request is raised through <see cref="RequestReceived"/> and its reply awaited for the client's
    /// `timeout_ms`; a handler that throws answers a tool error and the connection keeps serving. Every connection's
    /// failures stay on its own thread. Knows nothing about tools: the host answers the requests.
    /// </summary>
    internal sealed class BridgeServer
    {
        public const string Greeting = "WELCOME UCLI-BRIDGE 1";
        public const int MaxRequestBytes = 16 * 1024 * 1024; // script bodies; replies go up to the client's 64 MB
        public const int MaxClients = 8;
        public const string TokenRejected = "bad or missing bridge token";
        public const string TooManyClients = "too many clients";
        public const string StoppedMessage = "the bridge stopped";
        public const int DefaultUnauthenticatedDeadlineMs = 5000;
        private const int SendTimeoutMs = 30000; // a client that stops reading cannot hold its thread forever
        private const int ReplyDeliveryWaitMs = 2000; // Stop's wait for the replies it failed to be written
        private const int Backlog = 16;

        private readonly object _gate = new object();
        private readonly HashSet<TcpClient> _clients = new HashSet<TcpClient>();
        private readonly Dictionary<TcpClient, BridgeRequest> _inFlight = new Dictionary<TcpClient, BridgeRequest>();
        private readonly int _unauthenticatedDeadlineMs;
        private TcpListener _listener;
        private string _token;
        private bool _stopped;
        private string _stopReason = StoppedMessage;

        public BridgeServer(int unauthenticatedDeadlineMs = DefaultUnauthenticatedDeadlineMs)
        {
            _unauthenticatedDeadlineMs = unauthenticatedDeadlineMs;
        }

        public event Action<BridgeRequest> RequestReceived;

        /// <summary>
        /// Binds <paramref name="preferredPort"/> when it is free (0: none), else the first free port of
        /// [firstPort, lastPort], and starts accepting. Returns the port. Call it off the main thread.
        /// </summary>
        public int Start(int preferredPort, int firstPort, int lastPort, string token)
        {
            if (string.IsNullOrEmpty(token)) throw new ArgumentException("the bridge needs a token", nameof(token));
            TcpListener listener;
            lock (_gate)
            {
                if (_stopped) throw new ObjectDisposedException(nameof(BridgeServer), "the bridge server was stopped");
                if (_listener != null) throw new InvalidOperationException("the bridge server is already started");
                _token = token;
                _listener = listener = TryBind(preferredPort) ?? BindFirstFree(firstPort, lastPort);
            }
            new Thread(() => AcceptLoop(listener)) { IsBackground = true, Name = "ucli-bridge" }.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        /// <summary>
        /// Closes the listener, fails every request in flight with <paramref name="reason"/> and closes every idle
        /// client. Returns once the failed requests' clients have their reply (bounded by a short wait): a domain
        /// reload that follows at once must not cut those replies off. Idempotent.
        /// </summary>
        public void Stop(string reason = StoppedMessage)
        {
            TcpListener listener;
            List<KeyValuePair<TcpClient, BridgeRequest>> inFlight;
            List<TcpClient> idleClients;
            lock (_gate)
            {
                if (_stopped) return;
                _stopped = true;
                _stopReason = reason;
                listener = _listener;
                inFlight = _inFlight.ToList();
                idleClients = _clients.Where(client => !_inFlight.ContainsKey(client)).ToList();
            }
            listener?.Stop();
            foreach (var pair in inFlight) pair.Value.Fail(reason);
            foreach (var client in idleClients) client.Close();
            AwaitDeparture(inFlight.Select(pair => pair.Key).ToList());
        }

        /// <summary>Waits until each of <paramref name="clients"/> has left (its last reply written), at most a moment.</summary>
        private void AwaitDeparture(List<TcpClient> clients)
        {
            var clock = Stopwatch.StartNew();
            lock (_gate)
            {
                while (clients.Any(_clients.Contains))
                {
                    var remainingMs = ReplyDeliveryWaitMs - (int)clock.ElapsedMilliseconds;
                    if (remainingMs <= 0) return;
                    Monitor.Wait(_gate, remainingMs);
                }
            }
        }

        private bool IsStopped
        {
            get { lock (_gate) return _stopped; }
        }

        private static TcpListener TryBind(int port)
        {
            if (port <= 0) return null;
            var candidate = new TcpListener(IPAddress.Loopback, port);
            try
            {
                candidate.Start(Backlog);
                return candidate;
            }
            catch (SocketException)
            {
                candidate.Stop();
                return null;
            }
        }

        private static TcpListener BindFirstFree(int firstPort, int lastPort)
        {
            for (var port = firstPort; port <= lastPort; port++)
            {
                var bound = TryBind(port);
                if (bound != null) return bound;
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
                    if (!IsStopped) Debug.LogWarning($"[ucli] bridge stopped accepting: {ex.Message}");
                    return;
                }
                Admit(client);
            }
        }

        private void Admit(TcpClient client)
        {
            bool isAdmitted;
            lock (_gate)
            {
                isAdmitted = !_stopped && _clients.Count < MaxClients;
                if (isAdmitted) _clients.Add(client);
            }
            if (isAdmitted) new Thread(() => Serve(client)) { IsBackground = true, Name = "ucli-bridge-client" }.Start();
            else new Thread(() => Refuse(client)) { IsBackground = true, Name = "ucli-bridge-refuse" }.Start();
        }

        private void Refuse(TcpClient client)
        {
            try
            {
                client.SendTimeout = SendTimeoutMs;
                ConversationWith(client).Refuse(client.GetStream(), TooManyClients);
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is SocketException)
            {
                // it left first
            }
            finally
            {
                client.Close();
            }
        }

        private void Serve(TcpClient client)
        {
            try
            {
                client.NoDelay = true;
                client.ReceiveTimeout = FramedConversation.IdleClientTimeoutMs;
                client.SendTimeout = SendTimeoutMs;
                ConversationWith(client).Run(client.GetStream(), () => IsStopped);
            }
            catch (InvalidDataException ex)
            {
                Debug.LogWarning($"[ucli] bridge dropped a client: {ex.Message}");
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is SocketException)
            {
                // The client went away, idled out, missed the token deadline, stopped reading, or the bridge stopped.
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ucli] bridge connection failed: {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                client.Close();
                lock (_gate)
                {
                    _clients.Remove(client);
                    Monitor.PulseAll(_gate);
                }
            }
        }

        // ---- requests -------------------------------------------------------------------------

        private FramedConversation ConversationWith(TcpClient client) =>
            new FramedConversation(Greeting, MaxRequestBytes, () => _token, TokenRejected,
                (type, parameters, timeoutMs) => Dispatch(client, new BridgeRequest(type, parameters), timeoutMs),
                _unauthenticatedDeadlineMs);

        private string Dispatch(TcpClient client, BridgeRequest request, int timeoutMs)
        {
            lock (_gate)
            {
                if (_stopped) request.Fail(_stopReason);
                else _inFlight[client] = request;
            }
            if (!request.IsDone) Raise(request, timeoutMs);
            lock (_gate) _inFlight.Remove(client);
            return request.Reply.Result;
        }

        private void Raise(BridgeRequest request, int timeoutMs)
        {
            var handler = RequestReceived;
            if (handler == null) request.Fail("the bridge has no request handler");
            else RaiseIsolated(handler, request);
            if (!request.Reply.Wait(timeoutMs)) request.Expire(timeoutMs);
        }

        private static void RaiseIsolated(Action<BridgeRequest> handler, BridgeRequest request)
        {
            try
            {
                handler(request);
            }
            catch (Exception ex)
            {
                request.FailWithException(ex);
            }
        }
    }
}
