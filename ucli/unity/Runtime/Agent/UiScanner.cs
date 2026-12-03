using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Ucli
{
    /// <summary>
    /// Enumerates the visible uGUI: clickables (a Selectable, or any pointer down/up/click handler) and texts
    /// (legacy Text, TMP_Text), grouped by sorting canvas, topmost first. Pure over the scene state; nothing is
    /// changed. Occlusion is a raycast at each element's centre through the current EventSystem (skipped without one).
    /// </summary>
    public static class UiScanner
    {
        private const float MinVisibleAlpha = 0.01f;
        private const float MinVisiblePixels = 1f;
        private const int LabelSearchDepth = 3;
        private const string Offscreen = "(offscreen)";
        private const string NoRaycastHit = "(no raycast hit)";

        private static readonly Regex RichTextTag = new Regex("<[^>]*>", RegexOptions.Compiled);
        private static readonly Regex Whitespace = new Regex(@"\s+", RegexOptions.Compiled);

        public static UiScan Scan(UiScanOptions options)
        {
            options = options ?? new UiScanOptions();
            var groups = SortingCanvases();
            var elements = new List<UiElement>();
            for (var index = 0; index < groups.Count; index++) new GroupWalker(groups[index], index, elements).Walk();
            if (!string.IsNullOrWhiteSpace(options.Under)) elements = ElementsUnder(elements, options.Under);
            if (!options.SkipOcclusion) Occlusion.Resolve(elements, groups, options.TopHitAt ?? Occlusion.EventSystemTopHit());
            for (var i = 0; i < elements.Count; i++) elements[i].Id = i + 1;
            return new UiScan(elements, options, Screen.height);
        }

        // ---- sorting canvases -----------------------------------------------------------------

        /// <summary>Enabled root canvases and nested overrideSorting canvases that are not hidden by an ancestor, topmost first.</summary>
        private static List<Canvas> SortingCanvases()
        {
            return Object.FindObjectsOfType<Canvas>()
                .Where(c => c.enabled && (c.isRootCanvas || c.overrideSorting) && Inherited.Of(c.transform).IsVisible)
                .OrderByDescending(c => c.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay)
                .ThenByDescending(c => SortingLayer.GetLayerValueFromID(c.sortingLayerID))
                .ThenByDescending(c => c.sortingOrder)
                .ThenByDescending(c => c.transform.GetSiblingIndex())
                .ToList();
        }

        internal static Canvas SortingCanvasOf(Transform node)
        {
            var canvas = node.GetComponentInParent<Canvas>();
            while (canvas != null && !canvas.isRootCanvas && !canvas.overrideSorting)
                canvas = canvas.transform.parent ? canvas.transform.parent.GetComponentInParent<Canvas>() : null;
            return canvas;
        }

        /// <summary>CanvasGroup alpha / interactable and disabled canvases above a node, outside the walk.</summary>
        private readonly struct Inherited
        {
            public readonly float Alpha;
            public readonly bool Interactable;
            public readonly bool HasDisabledCanvas;

            private Inherited(float alpha, bool interactable, bool hasDisabledCanvas)
            {
                Alpha = alpha;
                Interactable = interactable;
                HasDisabledCanvas = hasDisabledCanvas;
            }

            public bool IsVisible => !HasDisabledCanvas && Alpha >= MinVisibleAlpha;

            public static Inherited Of(Transform node)
            {
                float alpha = 1f;
                var interactable = true;
                bool alphaFixed = false, interactableFixed = false;
                for (var t = node.parent; t != null; t = t.parent)
                {
                    if (t.TryGetComponent<Canvas>(out var canvas) && !canvas.enabled) return new Inherited(alpha, interactable, true);
                    if (!t.TryGetComponent<CanvasGroup>(out var group) || !group.enabled) continue;
                    if (!alphaFixed) alpha *= group.alpha;
                    if (!interactableFixed) interactable &= group.interactable;
                    if (group.ignoreParentGroups) alphaFixed = interactableFixed = true;
                }
                return new Inherited(alpha, interactable, false);
            }
        }

        // ---- the walk -------------------------------------------------------------------------

        private sealed class GroupWalker
        {
            private static readonly List<MonoBehaviour> Behaviours = new List<MonoBehaviour>();

            private readonly Canvas _canvas;
            private readonly int _groupIndex;
            private readonly Camera _camera;
            private readonly List<UiElement> _elements;
            private readonly HashSet<Transform> _usedAsLabel = new HashSet<Transform>();

            public GroupWalker(Canvas canvas, int groupIndex, List<UiElement> elements)
            {
                _canvas = canvas;
                _groupIndex = groupIndex;
                _camera = ScreenGeometry.CameraOf(canvas.rootCanvas);
                _elements = elements;
            }

            public void Walk()
            {
                var inherited = Inherited.Of(_canvas.transform);
                Visit(_canvas.transform, inherited.Alpha, inherited.Interactable, true);
            }

            private void Visit(Transform node, float alpha, bool interactable, bool isGroupRoot)
            {
                if (!node.gameObject.activeSelf) return;
                if (!isGroupRoot && node.TryGetComponent<Canvas>(out var nested) && (!nested.enabled || nested.overrideSorting)) return;
                if (node.TryGetComponent<CanvasGroup>(out var group) && group.enabled)
                {
                    alpha = group.ignoreParentGroups ? group.alpha : alpha * group.alpha;
                    interactable = group.ignoreParentGroups ? group.interactable : interactable && group.interactable;
                }
                if (alpha < MinVisibleAlpha) return;
                Inspect(node, interactable);
                for (var i = 0; i < node.childCount; i++) Visit(node.GetChild(i), alpha, interactable, false);
            }

            private void Inspect(Transform node, bool groupsInteractable)
            {
                if (!(node is RectTransform rect) || !TryScreenCentre(rect, out var centre)) return;
                var clickable = ClickableOn(node);
                if (clickable != null)
                {
                    var selectable = clickable as Selectable;
                    var interactable = groupsInteractable && (selectable == null || selectable.IsInteractable());
                    Add(node, UiElement.Clickable, LabelUnder(node), centre, interactable, node.gameObject);
                    return;
                }
                var text = TextOf(node);
                if (text != null && !_usedAsLabel.Contains(node)) Add(node, UiElement.Text, text, centre, true, null);
            }

            private void Add(Transform node, char kind, string label, Vector2 centre, bool interactable, GameObject handler)
            {
                _elements.Add(new UiElement
                {
                    Kind = kind,
                    Name = node.name,
                    Label = label,
                    Path = UcliScene.PathOf(node),
                    ScreenPos = centre,
                    Interactable = interactable,
                    Handler = handler,
                    Object = node.gameObject,
                    CanvasRoot = _canvas.name,
                    Order = _canvas.sortingOrder,
                    GroupIndex = _groupIndex,
                });
            }

            /// <summary>The first non-empty text at or under the clickable (depth ≤ 3, hierarchy order); it is not listed again.</summary>
            private string LabelUnder(Transform node, int depth = 0)
            {
                if (!node.gameObject.activeSelf) return null;
                var text = TextOf(node);
                if (text != null)
                {
                    _usedAsLabel.Add(node);
                    return text;
                }
                if (depth == LabelSearchDepth) return null;
                for (var i = 0; i < node.childCount; i++)
                {
                    var label = LabelUnder(node.GetChild(i), depth + 1);
                    if (label != null) return label;
                }
                return null;
            }

            private bool TryScreenCentre(RectTransform rect, out Vector2 centre)
            {
                var bounds = ScreenGeometry.ScreenRectOf(rect, _camera);
                centre = bounds.center;
                return bounds.width >= MinVisiblePixels && bounds.height >= MinVisiblePixels;
            }

            private static MonoBehaviour ClickableOn(Transform node)
            {
                node.GetComponents(Behaviours);
                var clickable = Behaviours.FirstOrDefault(b => b is Selectable && b.enabled)
                                ?? Behaviours.FirstOrDefault(IsPointerHandler);
                Behaviours.Clear();
                return clickable;
            }

            private static bool IsPointerHandler(MonoBehaviour behaviour)
            {
                return behaviour != null && behaviour.enabled && !(behaviour is ScrollRect)
                       && (behaviour is IPointerClickHandler || behaviour is IPointerDownHandler || behaviour is IPointerUpHandler);
            }
        }

        /// <summary>Visible text of a legacy Text or TMP_Text on this object: tags stripped, whitespace collapsed; null when empty.</summary>
        internal static string TextOf(Transform node)
        {
            string raw = null;
            if (node.TryGetComponent<Text>(out var legacy) && legacy.enabled) raw = legacy.text;
            else if (node.TryGetComponent<TMP_Text>(out var tmp) && tmp.enabled) raw = tmp.text;
            if (string.IsNullOrEmpty(raw)) return null;
            var clean = Whitespace.Replace(RichTextTag.Replace(raw, ""), " ").Trim();
            return clean.Length == 0 ? null : clean;
        }

        private static List<UiElement> ElementsUnder(List<UiElement> elements, string underPath)
        {
            var root = UcliScene.FindGameObject(underPath).transform;
            return elements.Where(e => e.Object.transform.IsChildOf(root)).ToList();
        }

        // ---- occlusion ------------------------------------------------------------------------

        private static class Occlusion
        {
            private static readonly List<RaycastResult> Hits = new List<RaycastResult>();

            /// <summary>The first raycast hit of the current EventSystem at a point; null when there is no EventSystem.</summary>
            public static System.Func<Vector2, GameObject> EventSystemTopHit()
            {
                var system = EventSystem.current;
                if (system == null) return null;
                var pointer = new PointerEventData(system);
                return point =>
                {
                    pointer.position = point;
                    Hits.Clear();
                    system.RaycastAll(pointer, Hits);
                    var top = Hits.Count > 0 ? Hits[0].gameObject : null;
                    Hits.Clear();
                    return top;
                };
            }

            /// <summary>Sets each element's BlockedBy from what a tap at its centre reaches; does nothing without a raycast.</summary>
            public static void Resolve(List<UiElement> elements, List<Canvas> groups, System.Func<Vector2, GameObject> topHitAt)
            {
                if (topHitAt == null) return;
                var rankOf = groups.Select((canvas, rank) => (canvas, rank)).ToDictionary(p => p.canvas, p => p.rank);
                foreach (var element in elements)
                {
                    if (IsOffscreen(element.ScreenPos)) { element.BlockedBy = Offscreen; continue; }
                    var top = topHitAt(element.ScreenPos);
                    element.BlockedBy = element.Kind == UiElement.Clickable ? ClickBlocker(element, top) : TextCover(element, top, rankOf);
                }
            }

            /// <summary>A tap at the centre must reach the element's own handler.</summary>
            private static string ClickBlocker(UiElement element, GameObject top)
            {
                if (top == null) return NoRaycastHit;
                var reaches = ExecuteEvents.GetEventHandler<IPointerClickHandler>(top) == element.Handler
                              || ExecuteEvents.GetEventHandler<IPointerDownHandler>(top) == element.Handler
                              || ExecuteEvents.GetEventHandler<IPointerUpHandler>(top) == element.Handler;
                return reaches ? null : top.name;
            }

            /// <summary>Texts are rarely raycast targets, so a text is covered only when the top hit is drawn by a higher canvas.</summary>
            private static string TextCover(UiElement element, GameObject top, Dictionary<Canvas, int> rankOf)
            {
                if (top == null) return null;
                var canvas = SortingCanvasOf(top.transform);
                return canvas != null && rankOf.TryGetValue(canvas, out var rank) && rank < element.GroupIndex ? top.name : null;
            }

            private static bool IsOffscreen(Vector2 point)
            {
                return point.x < 0 || point.y < 0 || point.x > Screen.width || point.y > Screen.height;
            }
        }
    }
}
