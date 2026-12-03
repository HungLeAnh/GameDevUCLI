using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Ucli
{
    /// <summary>
    /// The agent without the MonoBehaviour: owns the <see cref="AgentServer"/> and the port file, queues requests
    /// from the server thread and runs them when <see cref="Pump"/> is called on the main thread. <see cref="Start"/>
    /// does all socket, crypto and file work on a pool thread.
    /// </summary>
    internal sealed class AgentHost
    {
        private const int EditorFirstPort = 7777;
        private const int EditorLastPort = 7799;
        private const int PlayerPort = 7777;

        private readonly object _gate = new object();
        private readonly ConcurrentQueue<AgentRequest> _requests = new ConcurrentQueue<AgentRequest>();
        private readonly List<(IEnumerator routine, AgentRequest request)> _running = new List<(IEnumerator, AgentRequest)>();
        private readonly AgentState _state = new AgentState();
        private readonly AgentServer _server = new AgentServer();
        private readonly int _firstPort;
        private readonly int _lastPort;
        private readonly AgentPortFile _portFile;
        private readonly bool _logsToken;
        private int _port;
        private bool _isShutDown;

        /// <param name="logsToken">Also log the token line to the console (logcat on a device: the client's last fallback).</param>
        internal AgentHost(int firstPort, int lastPort, AgentPortFile portFile, bool logsToken)
        {
            _firstPort = firstPort;
            _lastPort = lastPort;
            _portFile = portFile;
            _logsToken = logsToken;
            _server.RequestReceived += _requests.Enqueue;
        }

        public static AgentHost ForEditor(string dataPath) =>
            new AgentHost(EditorFirstPort, EditorLastPort, AgentPortFile.ForProject(dataPath), false);

        /// <param name="filesFolder">Where the port file goes (see <see cref="PlayerFilesFolder"/>); called on the listener thread.</param>
        public static AgentHost ForPlayer(Func<string> filesFolder) =>
            new AgentHost(PlayerPort, PlayerPort, AgentPortFile.ForDevice(filesFolder), true);

        /// <summary>The port the agent listens on; 0 before it listens and after Shutdown.</summary>
        public int Port
        {
            get { lock (_gate) return _port; }
        }

        public string Token => _server.Token;

        /// <summary>The one line a device build logs so the client can find the token in logcat.</summary>
        public static string TokenLogLine(int port, string token) => $"UCLI-AGENT token={token} port={port}";

        /// <summary>Listens and announces on a pool thread; the task never faults.</summary>
        public Task Start() => Task.Run(Listen);

        private void Listen()
        {
            int port;
            try
            {
                port = _server.Start(_firstPort, _lastPort);
            }
            catch (ObjectDisposedException)
            {
                return; // shut down before the listener was up; nothing to announce
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ucli] agent not listening: {ex.Message}");
                return;
            }
            lock (_gate)
            {
                if (_isShutDown) return;
                _port = port;
            }
            Announce(port, _server.Token);
        }

        private void Announce(int port, string token)
        {
            if (_logsToken) Debug.Log(TokenLogLine(port, token));
            try
            {
                _portFile?.Write(port, token);
            }
            catch (Exception ex)
            {
                // ex.Message, not _portFile.Path: resolving the path may be what failed, and it must not throw again here
                Debug.LogWarning($"[ucli] agent listens on {port} but wrote no port file: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Stops the listener and deletes the port file. Idempotent.</summary>
        public void Shutdown()
        {
            lock (_gate)
            {
                _isShutDown = true;
                _port = 0;
            }
            _server.Stop();
            try
            {
                _portFile?.Delete();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ucli] agent could not delete its port file: {ex.Message}");
            }
        }

        // ---- main thread ------------------------------------------------------------------------

        /// <summary>One frame of the agent: the tap recorder, then the request pump.</summary>
        public void Tick(float realtimeSinceStartup)
        {
            _state.Recorder.Tick(realtimeSinceStartup);
            Pump();
        }

        /// <summary>Runs queued requests, then steps the ops still waiting (settle, polling). Main thread only.</summary>
        public void Pump()
        {
            while (_requests.TryDequeue(out var request)) Run(request);
            for (var i = _running.Count - 1; i >= 0; i--)
            {
                var (routine, request) = _running[i];
                if (routine.Current is CustomYieldInstruction wait && wait.keepWaiting) continue;
                if (!Step(routine, request)) _running.RemoveAt(i);
            }
        }

        private void Run(AgentRequest request)
        {
            if (request.IsDone) return; // expired while queued (e.g. the Editor was paused): never act late
            IEnumerator routine;
            try
            {
                routine = AgentOps.Handle(request, _state);
            }
            catch (Exception ex)
            {
                request.Fail(AgentOps.Describe(ex));
                return;
            }
            if (routine != null) _running.Add((routine, request));
        }

        /// <summary>
        /// Advances an op's coroutine by one step; false once it is finished. An exception fails the request
        /// instead of reaching the player loop. These coroutines are stepped here, not by StartCoroutine, so they
        /// also advance while the player loop is frozen (see UcliAgent.PumpFromEditor); they may only yield
        /// CustomYieldInstructions such as WaitForSecondsRealtime.
        /// </summary>
        private static bool Step(IEnumerator routine, AgentRequest request)
        {
            try
            {
                if (routine.MoveNext()) return true;
            }
            catch (Exception ex)
            {
                request.Fail(AgentOps.Describe(ex));
                return false;
            }
            if (!request.IsDone) request.Fail($"op '{request.Type}' ended without a reply");
            return false;
        }
    }
}
