using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Ucli.Editor.Bridge.Tools;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Ucli.Editor.Bridge
{
    /// <summary>
    /// The Editor's bridge (not in asset import workers): unless the user turned it off, listens on a pool thread (port and token kept in
    /// SessionState across domain reloads), announces itself in the discovery file, and runs every request on the main
    /// thread through one FIFO queue. Requests are posted through the SynchronizationContext captured at load with an
    /// <see cref="EditorApplication.QueuePlayerLoopUpdate"/> nudge (so they run while the Editor is unfocused), and the
    /// same queue is drained from <see cref="EditorApplication.update"/> as a fallback. A type the tool table does not
    /// know is refused on the connection's thread, without touching the main thread.
    /// </summary>
    [InitializeOnLoad]
    internal sealed class BridgeHost
    {
        public const int FirstPort = 6500;
        public const int LastPort = 6599;
        public const string UnknownToolPrefix = "unknown tool ";

        private static BridgeHost _editorHost;

        private readonly object _gate = new object();
        private readonly ConcurrentQueue<BridgeRequest> _queue = new ConcurrentQueue<BridgeRequest>();
        private readonly ConcurrentQueue<Action> _mainThreadWork = new ConcurrentQueue<Action>();
        private readonly BridgeToolTable _table;
        private readonly BridgeSessionState _session;
        private readonly BridgeDiscoveryFile _discoveryFile;
        private readonly Func<bool> _isEnabled;
        private readonly int _firstPort;
        private readonly int _lastPort;
        private readonly SynchronizationContext _mainThread;
        private BridgeServer _server;
        private int _port;

        static BridgeHost()
        {
            _editorHost = CreateForEditor(AssetDatabase.IsAssetImportWorkerProcess(),
                BridgeDiscoveryFile.ForProject(Application.dataPath));
        }

        /// <summary>
        /// The Editor's bridge, started and hooked to the Editor's update, reload and quit events. None in an asset
        /// import worker: those processes load the Editor assemblies too, and a bridge there would overwrite the
        /// Editor's discovery file with the worker's pid and port.
        /// </summary>
        internal static BridgeHost CreateForEditor(bool isAssetImportWorker, BridgeDiscoveryFile discoveryFile)
        {
            if (isAssetImportWorker) return null;
            var table = new BridgeToolTable();
            EditorTools.Register(table);
            var host = new BridgeHost(table, new BridgeSessionState(), discoveryFile, () => BridgeSettings.IsEnabled,
                FirstPort, LastPort, SynchronizationContext.Current);
            EditorApplication.update += host.Pump;
            AssemblyReloadEvents.beforeAssemblyReload += host.OnBeforeAssemblyReload;
            EditorApplication.quitting += host.Shutdown;
            host.Start();
            return host;
        }

        internal BridgeHost(BridgeToolTable table, BridgeSessionState session, BridgeDiscoveryFile discoveryFile,
            Func<bool> isEnabled, int firstPort, int lastPort, SynchronizationContext mainThread)
        {
            _table = table;
            _session = session;
            _discoveryFile = discoveryFile;
            _isEnabled = isEnabled;
            _firstPort = firstPort;
            _lastPort = lastPort;
            _mainThread = mainThread;
        }

        /// <summary>The port the bridge listens on; 0 while it does not.</summary>
        public int Port
        {
            get { lock (_gate) return _port; }
        }

        /// <summary>Re-reads the per-user setting: stops or starts the Editor's bridge to match it.</summary>
        public static void ApplySettings()
        {
            if (_editorHost == null) return;
            _editorHost.Stop();
            _editorHost.Start();
        }

        /// <summary>
        /// Main thread. Off: writes only the disabled marker. On: reads token and last port here (SessionState), then
        /// binds and writes the discovery file on a pool thread. The task never faults.
        /// </summary>
        public Task Start()
        {
            if (!_isEnabled())
            {
                _discoveryFile.WriteDisabled(CurrentPid());
                return Task.CompletedTask;
            }
            var server = new BridgeServer();
            server.RequestReceived += OnRequestReceived;
            lock (_gate) _server = server;
            var announcement = Announcement(_session.LoadOrCreateToken());
            var preferredPort = _session.LastPort ?? 0;
            return Task.Run(() => Listen(server, preferredPort, announcement));
        }

        /// <summary>Stops listening and removes the discovery file and the disabled marker. Idempotent.</summary>
        public void Shutdown()
        {
            Stop();
            TryDiscovery(file => file.Delete(), "delete the discovery file");
        }

        /// <summary>Main thread: runs the work handed over by other threads, then every queued request in arrival order.</summary>
        public void Pump()
        {
            while (_mainThreadWork.TryDequeue(out var work)) work();
            while (_queue.TryDequeue(out var request)) Run(request);
        }

        private void Stop()
        {
            BridgeServer server;
            lock (_gate)
            {
                server = _server;
                _server = null;
                _port = 0;
            }
            server?.Stop();
        }

        private void OnBeforeAssemblyReload()
        {
            TryDiscovery(file => file.MarkReloading(), "mark the discovery file reloading");
            Stop();
        }

        private void Listen(BridgeServer server, int preferredPort, BridgeDiscovery announcement)
        {
            try
            {
                announcement.Port = server.Start(preferredPort, _firstPort, _lastPort, announcement.Token);
            }
            catch (ObjectDisposedException)
            {
                return; // stopped before it listened
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ucli] bridge not listening: {ex.Message}");
                return;
            }
            lock (_gate)
            {
                if (_server != server) return;
                _port = announcement.Port;
            }
            TryDiscovery(file => file.Write(announcement), "write the discovery file");
            _mainThreadWork.Enqueue(() => _session.RememberPort(announcement.Port));
            NudgeMainThread();
        }

        private static BridgeDiscovery Announcement(string token) => new BridgeDiscovery
        {
            Pid = CurrentPid(),
            Token = token,
            Reloading = false,
            UnityVersion = Application.unityVersion,
            ProjectPath = Path.GetDirectoryName(Application.dataPath)?.Replace('\\', '/'),
            StartedAt = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        };

        // ---- requests -------------------------------------------------------------------------

        /// <summary>Connection thread: unknown types are refused here; the rest wait for the main thread.</summary>
        private void OnRequestReceived(BridgeRequest request)
        {
            if (!_table.TryGet(request.Type, out _))
            {
                request.Fail(UnknownToolPrefix + request.Type);
                return;
            }
            _queue.Enqueue(request);
            NudgeMainThread();
        }

        private void Run(BridgeRequest request)
        {
            if (request.IsDone) return; // expired while queued: never act late
            _table.TryGet(request.Type, out var entry);
            try
            {
                var result = entry.Handler(request.Params);
                if (result == null) request.Fail($"{request.Type} returned no result");
                else request.Answer(result);
            }
            catch (Exception ex)
            {
                request.Fail($"{request.Type} failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Asks the main thread to pump now; without a SynchronizationContext the update pump does it.</summary>
        private void NudgeMainThread()
        {
            try
            {
                EditorApplication.QueuePlayerLoopUpdate();
            }
            catch (Exception)
            {
                // a nudge only: the update pump still drains the queue
            }
            _mainThread?.Post(_ => Pump(), null);
        }

        private void TryDiscovery(Action<BridgeDiscoveryFile> change, string what)
        {
            try
            {
                change(_discoveryFile);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ucli] bridge could not {what}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private static int CurrentPid()
        {
            using (var process = Process.GetCurrentProcess()) return process.Id;
        }
    }
}
