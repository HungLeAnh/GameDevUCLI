using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Ucli
{
    public sealed class UiScanOptions
    {
        /// <summary>Also list elements that are blocked at their centre, flagged `blocked by X`.</summary>
        public bool All;

        /// <summary>Render only text elements.</summary>
        public bool TextOnly;

        /// <summary>Only elements under this GameObject (UcliPath `G:` syntax without the prefix).</summary>
        public string Under;

        /// <summary>Skip the per-element raycasts (callers that only need what is on screen, not what is reachable).</summary>
        internal bool SkipOcclusion;

        /// <summary>
        /// What a tap at a screen point reaches first; null = the current EventSystem's raycast (no occlusion check
        /// without one). Tests inject it: EditMode has no working EventSystem raycast.
        /// </summary>
        internal Func<Vector2, GameObject> TopHitAt;
    }

    /// <summary>One visible clickable or text. `#Id` is valid until the next scan.</summary>
    public sealed class UiElement
    {
        public const char Clickable = 'b';
        public const char Text = 't';

        public int Id;
        public char Kind;
        public string Name;
        /// <summary>The text of a text element, or the first text within 3 levels under a clickable; null when none.</summary>
        public string Label;
        public string Path;
        /// <summary>Centre in Unity screen space (origin bottom-left).</summary>
        public Vector2 ScreenPos;
        public bool Interactable;
        /// <summary>What a tap at the centre would reach instead; null when the element itself gets it.</summary>
        public string BlockedBy;
        /// <summary>The object pointer events are sent to (clickables only).</summary>
        public GameObject Handler;
        /// <summary>The sorting canvas the element is drawn by: a root canvas, or a nested one with overrideSorting.</summary>
        public string CanvasRoot;
        public int Order;
        /// <summary>The element's own object (text or clickable).</summary>
        public GameObject Object;

        /// <summary>Position of the element's sorting canvas in the scan, topmost first.</summary>
        internal int GroupIndex;
    }

    /// <summary>The result of one UI enumeration: elements topmost canvas first, ids assigned in that order.</summary>
    public sealed class UiScan
    {
        private const int MaxRenderedLabel = 60;
        private const string EmptyScreen = "(no visible UI)";

        private static readonly Func<UiElement, string, bool>[] MatchLevels =
        {
            (e, q) => e.Label == q,
            (e, q) => e.Name == q,
            (e, q) => e.Path == q || e.Path.EndsWith("/" + q.TrimStart('/'), StringComparison.Ordinal),
            (e, q) => Contains(e.Label, q) || Contains(e.Name, q),
        };

        private readonly UiScanOptions _options;
        private readonly int _screenHeight;

        internal UiScan(List<UiElement> elements, UiScanOptions options, int screenHeight)
        {
            Elements = elements;
            _options = options;
            _screenHeight = screenHeight;
        }

        public IReadOnlyList<UiElement> Elements { get; }

        public UiElement ById(int id) => Elements.FirstOrDefault(e => e.Id == id);

        /// <summary>
        /// `#id`; else the first non-empty level of: exact label, exact name, path suffix (whole segments),
        /// case-insensitive fragment of label or name. Several hits at that level are all returned (ambiguous).
        /// </summary>
        public IReadOnlyList<UiElement> Match(string query, Func<UiElement, bool> filter = null)
        {
            var wanted = (query ?? "").Trim();
            var pool = filter == null ? Elements : Elements.Where(filter).ToList();
            if (wanted.Length == 0) return new List<UiElement>();
            if (wanted.StartsWith("#") && int.TryParse(wanted.Substring(1), out var id))
                return pool.Where(e => e.Id == id).ToList();
            foreach (var level in MatchLevels)
            {
                var hits = pool.Where(e => level(e, wanted)).ToList();
                if (hits.Count > 0) return hits;
            }
            return new List<UiElement>();
        }

        /// <summary>Canvas headers, then one line per element; blocked ones only with All. Coordinates have a top-left origin.</summary>
        public string Render()
        {
            var shown = Elements.Where(IsRendered).ToList();
            if (shown.Count == 0) return EmptyScreen;
            var text = new StringBuilder();
            var group = -1;
            foreach (var element in shown)
            {
                if (element.GroupIndex != group)
                {
                    group = element.GroupIndex;
                    text.Append("== ").Append(element.CanvasRoot).Append(" (order ").Append(element.Order).Append(")\n");
                }
                text.Append(RenderLine(element)).Append('\n');
            }
            return text.ToString().TrimEnd('\n');
        }

        /// <summary>`#12 [b] Btn_Claim "CLAIM" (540,1600) off blocked by X` / `#14 [t] "Season 1"`.</summary>
        public string RenderLine(UiElement element)
        {
            var line = new StringBuilder($"#{element.Id} [{element.Kind}]");
            var isClickable = element.Kind == UiElement.Clickable;
            if (isClickable) line.Append(' ').Append(element.Name);
            if (element.Label != null) line.Append(" \"").Append(Clip(element.Label)).Append('"');
            if (isClickable)
                line.Append($" ({Mathf.RoundToInt(element.ScreenPos.x)},{Mathf.RoundToInt(_screenHeight - element.ScreenPos.y)})");
            if (isClickable && !element.Interactable) line.Append(" off");
            if (element.BlockedBy != null) line.Append(" blocked by ").Append(element.BlockedBy);
            return line.ToString();
        }

        private bool IsRendered(UiElement element)
        {
            if (_options.TextOnly && element.Kind != UiElement.Text) return false;
            return _options.All || element.BlockedBy == null;
        }

        private static bool Contains(string text, string fragment)
        {
            return text != null && text.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string Clip(string label)
        {
            return label.Length <= MaxRenderedLabel ? label : label.Substring(0, MaxRenderedLabel - 1) + "…";
        }
    }
}
