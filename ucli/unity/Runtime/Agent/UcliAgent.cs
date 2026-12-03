using System;
using System.Collections;
using UnityEngine;

namespace Ucli
{
    /// <summary>
    /// The in-game agent: a hidden DontDestroyOnLoad object that owns an <see cref="AgentHost"/> and pumps its
    /// requests on the main thread. Exists in the Editor's Play mode and in Development players built with
    /// UCLI_AGENT (the assembly is compiled nowhere else; a non-Development player refuses to start it). Boot stays
    /// trivial for the startup window: the listener, token, port probe and port file all happen on a pool thread.
    /// No exception from the agent reaches the player loop. Requests are pumped from Update and, in the Editor,
    /// from every editor update as well (see PumpFromEditor).
    /// </summary>
    [AddComponentMenu("")]
    public sealed class UcliAgent : MonoBehaviour
    {
        private const float FpsSmoothing = 0.1f;

        private static UcliAgent _instance;
        private static volatile AgentHost _activeHost;

        private readonly LogOnce _frameErrors = new LogOnce();
        private AgentHost _host;

        /// <summary>The port the agent listens on; 0 while it is not listening.</summary>
        public static int Port => _activeHost?.Port ?? 0;

        /// <summary>Frames per second, smoothed over unscaled time; sampled every frame.</summary>
        internal static float Fps { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (_instance) return;
            if (!MayRun(Application.isEditor, Debug.isDebugBuild))
            {
                Debug.LogWarning("[ucli] agent not started: UCLI_AGENT is defined but this is not a Development build");
                return;
            }
            try
            {
                var host = new GameObject(nameof(UcliAgent)) { hideFlags = HideFlags.HideInHierarchy };
                DontDestroyOnLoad(host);
                _instance = host.AddComponent<UcliAgent>();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ucli] agent not started: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>The agent opens a network endpoint into the game: only in the Editor and in Development players.</summary>
        internal static bool MayRun(bool isEditor, bool isDebugBuild) => isEditor || isDebugBuild;

        // ---- lifecycle: OnEnable/OnDisable also cover a domain reload during Play mode ---------

        private void OnEnable()
        {
            Application.quitting += Shutdown;
            // dataPath is a cached string. A player's files folder is only named here; on Android it is resolved through
            // JNI later, on the listener thread.
            _host = Application.isEditor
                ? AgentHost.ForEditor(Application.dataPath)
                : AgentHost.ForPlayer(PlayerFilesFolder.Resolver());
            _activeHost = _host;
            _host.Start();
        }

        private void OnDisable()
        {
            Application.quitting -= Shutdown;
            Shutdown();
        }

        /// <summary>Stops the listener and deletes the port file. Idempotent (quitting and OnDisable both call it).</summary>
        private void Shutdown()
        {
            if (_host == null) return;
            _host.Shutdown();
            if (_activeHost == _host) _activeHost = null;
            _host = null;
        }

        // ---- main-thread pump ------------------------------------------------------------------

        private void Update()
        {
            try
            {
                SampleFps(Time.unscaledDeltaTime);
                _host?.Tick(Time.realtimeSinceStartup);
            }
            catch (Exception ex)
            {
                _frameErrors.Warn($"[ucli] agent update failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Runs `action` at the end of the next rendered frame (what ScreenCapture needs). Never runs while the
        /// player loop is frozen; the caller must time out. False when the agent is not running.
        /// </summary>
        internal static bool RunAtEndOfFrame(Action action)
        {
            if (!_instance) return false;
            _instance.StartCoroutine(AtEndOfFrame(action));
            return true;
        }

        private static IEnumerator AtEndOfFrame(Action action)
        {
            yield return new WaitForEndOfFrame();
            action();
        }

        /// <summary>
        /// The Editor calls this every editor update: a game with Run In Background off freezes its player loop
        /// while the Editor is unfocused, and the agent must keep answering then. Does nothing outside Play mode.
        /// </summary>
        internal static void PumpFromEditor()
        {
            if (_instance) _instance.PumpGuarded();
        }

        private void PumpGuarded()
        {
            try
            {
                _host?.Pump();
            }
            catch (Exception ex)
            {
                _frameErrors.Warn($"[ucli] agent pump failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        private static void SampleFps(float unscaledDelta)
        {
            if (unscaledDelta <= 0f) return;
            var current = 1f / unscaledDelta;
            Fps = Fps <= 0f ? current : Mathf.Lerp(Fps, current, FpsSmoothing);
        }
    }
}
