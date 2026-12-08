using System;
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
    /// thread through one FIFO queue (<see cref="BridgeMainThread"/>). A type the tool table does not know is refused on
    /// the connection's thread, without touching the main thread. Before a domain reload the discovery file says
    /// `reloading`, the listener stops and requests still queued fail with <see cref="ReloadingMessage"/> (they never
    /// ran, so the client sends them again after the reload); a request whose handler is running gets
    /// <see cref="ReloadedWhileRunningMessage"/> instead. The reloaded domain starts again on the same port with the same
    /// token and clears the flag. Quitting removes the file.
    /// </summary>
    [InitializeOnLoad]
    internal sealed class BridgeHost
    {
        public const int FirstPort = 6500;
        public const int LastPort = 6599;
        public const string UnknownToolPrefix = "unknown tool ";
        public const string ReloadingMessage = "the bridge is reloading";
        public const string ReloadedWhileRunningMessage =
            "the bridge began a domain reload while the request was running; it may have run";

        private static BridgeHost _editorHost;

        private readonly object _gate = new object();
        private readonly BridgeToolTable _table;
        private readonly BridgeSessionState _session;
        private readonly BridgeDiscoveryFile _discoveryFile;
        private readonly Func<bool> _isEnabled;
        private readonly int _firstPort;
        private readonly int _lastPort;
        private readonly BridgeMainThread _mainThread;
        private BridgeServer _server;
        private int _port;
        private BridgeRequest _running; // main thread only: the request whose handler is on the stack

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
            var table = BuildToolTable();
            var mainThread = new BridgeMainThread(SynchronizationContext.Current);
            mainThread.Init();
            var host = new BridgeHost(table, new BridgeSessionState(), discoveryFile, () => BridgeSettings.IsEnabled,
                FirstPort, LastPort, mainThread);
            AssemblyReloadEvents.beforeAssemblyReload += host.OnBeforeAssemblyReload;
            EditorApplication.quitting += host.Shutdown;
            host.Start();
            return host;
        }

        /// <summary>Every wire type the Editor's bridge serves.</summary>
        internal static BridgeToolTable BuildToolTable()
        {
            var table = new BridgeToolTable();
            EditorTools.Register(table);
            SceneTools.Register(table);
            GameObjectTools.Register(table);
            AssetTools.Register(table);
            ScriptTools.Register(table);
            PrefabTools.Register(table);
            MaterialTools.Register(table);
            ShaderTools.Register(table);
            TextureTools.Register(table);
            ScriptableObjectTools.Register(table);
            UiToolkitTools.Register(table);
            PackageTools.Register(table);
            BuildTools.Register(table);
            AnimationCameraTools.Register(table);
            GraphicsTools.Register(table);
            ProfilerTools.Register(table);
            VfxTools.Register(table);
            ProBuilderTools.Register(table);
            PhysicsTools.Register(table);
            GenTools.Register(table);
            UcliOwnTools.Register(table);
            ExecTools.Register(table);
            RefreshTools.Register(table);
            TestTools.Register(table);
            BatchTool.Register(table);
            BridgeManifest.Register(table);
            return table;
        }

        internal BridgeHost(BridgeToolTable table, BridgeSessionState session, BridgeDiscoveryFile discoveryFile,
            Func<bool> isEnabled, int firstPort, int lastPort, BridgeMainThread mainThread)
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

        /// <summary>
        /// Main thread, just before a domain reload: the discovery file says `reloading` first (so a client that finds
        /// the port closed waits instead of reporting "not running"), then the request running now (a reload that
        /// begins inside a handler) and every request still queued are failed, and the listener stops. Port and token
        /// stay in SessionState for the next domain.
        /// </summary>
        internal void OnBeforeAssemblyReload()
        {
            TryDiscovery(file => file.MarkReloading(), "mark the discovery file reloading");
            _running?.Fail(ReloadedWhileRunningMessage);
            Stop(ReloadingMessage);
        }

        private void Stop(string reason = BridgeServer.StoppedMessage)
        {
            BridgeServer server;
            lock (_gate)
            {
                server = _server;
                _server = null;
                _port = 0;
            }
            server?.Stop(reason);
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
            _mainThread.Post(() => _session.RememberPort(announcement.Port));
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
            _mainThread.Post(() => Run(request));
        }

        private void Run(BridgeRequest request)
        {
            if (!request.TryStart()) return; // expired or failed by a reload while queued: never act late
            _table.TryGet(request.Type, out var entry);
            _running = request;
            try
            {
                var result = entry.Handler(request.Params);
                if (result == null) request.Fail($"{request.Type} returned no result");
                else request.Answer(result);
            }
            catch (Exception ex)
            {
                request.FailWithException(ex);
            }
            finally
            {
                _running = null;
            }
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
