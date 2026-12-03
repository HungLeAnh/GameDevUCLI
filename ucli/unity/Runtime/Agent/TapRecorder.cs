using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Ucli
{
    /// <summary>
    /// Records the player's real taps as a ucli script: `click "<label>"`, preceded by `wait-ui "<label>"` when
    /// more than <see cref="WaitGapSeconds"/> passed since the previous tap. A tap is resolved when the pointer goes
    /// down (before the game's own click handler can change the UI) and recorded when it goes up. Ticked from the
    /// player loop only: real taps need focus anyway. Reads the legacy Input class; other input backends are unsupported.
    /// </summary>
    internal sealed class TapRecorder
    {
        internal const float WaitGapSeconds = 1.5f;

        private readonly StringBuilder _script = new StringBuilder();
        private float _lastEventTime;
        private string _pressedTarget;
        private bool _inputFailed;

        public bool IsRecording { get; private set; }

        public static bool IsInputSupported
        {
            get
            {
#if ENABLE_LEGACY_INPUT_MANAGER
                return true;
#else
                return false;
#endif
            }
        }

        public void Start(float now)
        {
            _script.Clear();
            _lastEventTime = now;
            _pressedTarget = null;
            _inputFailed = false;
            IsRecording = true;
        }

        /// <summary>Ends recording; returns the script, one command per line ("" when nothing was tapped).</summary>
        public string Stop()
        {
            IsRecording = false;
            _pressedTarget = null;
            return _script.ToString();
        }

        /// <summary>Reads this frame's pointer edges. Never throws: a failing input backend stops reading and logs once.</summary>
        public void Tick(float now)
        {
            if (!IsRecording || _inputFailed) return;
#if ENABLE_LEGACY_INPUT_MANAGER
            try
            {
                ReadLegacyInput(now);
            }
            catch (Exception ex)
            {
                _inputFailed = true;
                Debug.LogWarning($"[ucli] rec: cannot read input, taps are no longer recorded: {ex.Message}");
            }
#endif
        }

#if ENABLE_LEGACY_INPUT_MANAGER
        private void ReadLegacyInput(float now)
        {
            if (Input.touchCount > 0)
            {
                foreach (var touch in Input.touches)
                {
                    if (touch.phase == TouchPhase.Began) OnPress(touch.position);
                    else if (touch.phase == TouchPhase.Ended) OnRelease(now);
                }
                return;
            }
            if (Input.GetMouseButtonDown(0)) OnPress(Input.mousePosition);
            if (Input.GetMouseButtonUp(0)) OnRelease(now);
        }
#endif

        private void OnPress(Vector2 position)
        {
            _pressedTarget = TargetAt(position);
        }

        private void OnRelease(float now)
        {
            if (_pressedTarget == null) return;
            RecordClick(_pressedTarget, now);
            _pressedTarget = null;
        }

        /// <summary>Appends `click <target>` (target already quoted), after a `wait-ui` when the gap since the last event was long.</summary>
        internal void RecordClick(string target, float now)
        {
            if (!IsRecording) return;
            if (now - _lastEventTime > WaitGapSeconds) _script.Append("wait-ui ").Append(target).Append('\n');
            _script.Append("click ").Append(target).Append('\n');
            _lastEventTime = now;
        }

        // ---- resolving a tap to a command argument ---------------------------------------------

        /// <summary>The quoted label, name or path of the clickable a tap at this position would reach; null when none.</summary>
        private static string TargetAt(Vector2 position)
        {
            var handler = HandlerAt(position);
            if (!handler) return null;
            var scan = UiScanner.Scan(new UiScanOptions { SkipOcclusion = true });
            var element = scan.Elements.FirstOrDefault(e => e.Kind == UiElement.Clickable && e.Handler == handler);
            return element == null ? null : TargetFor(scan, element);
        }

        private static GameObject HandlerAt(Vector2 position)
        {
            var system = EventSystem.current;
            if (system == null) return null;
            var hits = new List<RaycastResult>();
            system.RaycastAll(new PointerEventData(system) { position = position }, hits);
            if (hits.Count == 0) return null;
            var top = hits[0].gameObject;
            return ExecuteEvents.GetEventHandler<IPointerClickHandler>(top)
                   ?? ExecuteEvents.GetEventHandler<IPointerDownHandler>(top)
                   ?? ExecuteEvents.GetEventHandler<IPointerUpHandler>(top);
        }

        /// <summary>The first of label, name, path that matches only this element in the scan, quoted for a ucli line.</summary>
        internal static string TargetFor(UiScan scan, UiElement element)
        {
            foreach (var candidate in new[] { element.Label, element.Name })
                if (!string.IsNullOrEmpty(candidate) && IsOnlyMatch(scan, candidate, element)) return Quote(candidate);
            return Quote(element.Path);
        }

        private static bool IsOnlyMatch(UiScan scan, string query, UiElement element)
        {
            var matches = scan.Match(query, e => e.Kind == UiElement.Clickable);
            return matches.Count == 1 && matches[0] == element;
        }

        /// <summary>Quotes one token the way ucli's line splitter reads it: "..." normally, '...' when the text holds a double quote.</summary>
        internal static string Quote(string text)
        {
            if (text.IndexOf('"') < 0) return "\"" + text + "\"";
            if (text.IndexOf('\'') < 0) return "'" + text + "'";
            return "\"" + text.Replace("\"", "\\\"") + "\"";
        }
    }
}
