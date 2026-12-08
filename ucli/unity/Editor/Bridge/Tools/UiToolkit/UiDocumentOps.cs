using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>`uitk attach-ui-document|detach-ui-document|get-visual-tree|modify-visual-element`: UIDocument components on scene objects.</summary>
    internal static class UiDocumentOps
    {
        public const int DefaultMaxDepth = 10;

        /// <summary>`target`, `source_asset` (UXML), optional `panel_settings`, `sort_order` -> the document attached to the object.</summary>
        public static UcliToolResult Attach(JObject p)
        {
            if (!TryTarget(p, out var go, out var failure)) return failure;
            var source = ParamReader.TextOf(p, "source_asset");
            if (string.IsNullOrEmpty(source)) return UcliToolResult.Fail("Required parameter 'source_asset' is missing or empty.");
            if (!AssetPaths.TryNormalize(source, out source)) return UcliToolResult.Fail("Invalid source_asset path.");
            var tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(source);
            if (tree == null) return UcliToolResult.Fail($"Could not load VisualTreeAsset at: {source}");

            PanelSettings panel;
            var panelPath = ParamReader.TextOf(p, "panel_settings");
            if (!string.IsNullOrEmpty(panelPath))
            {
                panel = AssetPaths.TryNormalize(panelPath, out panelPath) ? AssetDatabase.LoadAssetAtPath<PanelSettings>(panelPath) : null;
                if (panel == null) return UcliToolResult.Fail($"Could not load PanelSettings at: {panelPath}");
            }
            else
            {
                panel = PanelSettingsOps.FirstOrDefault();
                if (panel == null) return UcliToolResult.Fail("Failed to create default PanelSettings.");
            }

            // GetComponent answers a fake-null for a missing component in the Editor, so `??` would not add one.
            var document = go.GetComponent<UIDocument>();
            if (document == null) document = Undo.AddComponent<UIDocument>(go);
            else Undo.RecordObject(document, "Attach UIDocument");
            document.visualTreeAsset = tree;
            document.panelSettings = panel;
            var sortOrder = ParamReader.IntOf(p, "sort_order") ?? 0;
            document.sortingOrder = sortOrder;
            EditorUtility.SetDirty(go);
            return UcliToolResult.Ok(new JObject
            {
                ["gameObject"] = go.name,
                ["sourceAsset"] = source,
                ["panelSettings"] = AssetDatabase.GetAssetPath(panel),
                ["sortOrder"] = sortOrder,
            }, $"Attached UIDocument to {go.name}");
        }

        /// <summary>`target` -> the UIDocument component removed.</summary>
        public static UcliToolResult Detach(JObject p)
        {
            if (!TryDocument(p, out var go, out var document, out var failure)) return failure;
            var source = document.visualTreeAsset != null ? AssetDatabase.GetAssetPath(document.visualTreeAsset) : null;
            Undo.DestroyObjectImmediate(document);
            EditorUtility.SetDirty(go);
            return UcliToolResult.Ok(new JObject
            {
                ["gameObject"] = go.name,
                ["removedSourceAsset"] = source == null ? JValue.CreateNull() : new JValue(source),
            }, $"Removed UIDocument from {go.name}");
        }

        /// <summary>`target`, optional `max_depth` -> `{gameObject, sourceAsset, tree}` of the document's visual elements.</summary>
        public static UcliToolResult VisualTree(JObject p)
        {
            if (!TryDocument(p, out var go, out var document, out var failure)) return failure;
            var maxDepth = ParamReader.IntOf(p, "max_depth") ?? DefaultMaxDepth;
            var source = document.visualTreeAsset != null ? new JValue(AssetDatabase.GetAssetPath(document.visualTreeAsset)) : JValue.CreateNull();
            var root = document.rootVisualElement;
            if (root == null)
            {
                return UcliToolResult.Ok(new JObject { ["gameObject"] = go.name, ["sourceAsset"] = source, ["tree"] = JValue.CreateNull() },
                    $"UIDocument on {go.name} has no visual tree (not yet built).");
            }
            return UcliToolResult.Ok(new JObject { ["gameObject"] = go.name, ["sourceAsset"] = source, ["tree"] = Describe(root, 0, maxDepth) },
                $"Visual tree for UIDocument on {go.name}");
        }

        /// <summary>`target`, `element_name` and any of `text`, `add_classes`, `remove_classes`, `toggle_classes`, `style`, `enabled`, `visible`, `tooltip`.</summary>
        public static UcliToolResult Modify(JObject p)
        {
            if (string.IsNullOrEmpty(ParamReader.TextOf(p, "target"))) return UcliToolResult.Fail("Required parameter 'target' is missing or empty.");
            var elementName = ParamReader.TextOf(p, "element_name");
            if (string.IsNullOrEmpty(elementName)) return UcliToolResult.Fail("'element_name' parameter is required.");
            if (!TryDocument(p, out var go, out var document, out var failure)) return failure;
            var root = document.rootVisualElement;
            if (root == null) return UcliToolResult.Fail($"UIDocument on {go.name} has no visual tree (not yet built).");
            var element = root.Q(elementName);
            if (element == null) return UcliToolResult.Fail($"Visual element with name '{elementName}' not found in the visual tree.");

            var done = new List<string>();
            var text = ParamReader.TextOf(p, "text");
            if (text != null)
            {
                if (!(element is TextElement label)) return UcliToolResult.Fail($"Element '{elementName}' ({element.GetType().Name}) does not support text content.");
                label.text = text;
                done.Add($"text='{text}'");
            }
            foreach (var name in Classes(p, "add_classes").Where(name => !element.ClassListContains(name)))
            {
                element.AddToClassList(name);
                done.Add($"+class '{name}'");
            }
            foreach (var name in Classes(p, "remove_classes").Where(name => element.ClassListContains(name)))
            {
                element.RemoveFromClassList(name);
                done.Add($"-class '{name}'");
            }
            foreach (var name in Classes(p, "toggle_classes"))
            {
                element.ToggleInClassList(name);
                done.Add($"~class '{name}'");
            }
            var style = ParamReader.Structured(p, "style") ?? ParamReader.Structured(p, "inline_style");
            if (style is JObject styleMap) UiInlineStyles.Apply(element, styleMap, done);
            var enabled = ParamReader.FlagOf(p, "enabled");
            if (enabled.HasValue)
            {
                element.SetEnabled(enabled.Value);
                done.Add($"enabled={enabled.Value}");
            }
            var visible = ParamReader.TextOf(p, "visible");
            if (visible != null)
            {
                var show = visible.Equals("true", StringComparison.OrdinalIgnoreCase) || visible == "1";
                element.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                done.Add($"visible={show}");
            }
            var tooltip = ParamReader.TextOf(p, "tooltip");
            if (tooltip != null)
            {
                element.tooltip = tooltip;
                done.Add($"tooltip='{tooltip}'");
            }

            var applied = done.Where(entry => !entry.StartsWith(UiInlineStyles.SkippedPrefix)).ToList();
            var skipped = done.Where(entry => entry.StartsWith(UiInlineStyles.SkippedPrefix)).ToList();
            if (applied.Count == 0)
            {
                return UcliToolResult.Fail(skipped.Count > 0
                    ? $"No modifications applied. Skipped unsupported styles: {string.Join(", ", skipped)}"
                    : "No modifications specified. Provide at least one of: text, add_classes, remove_classes, toggle_classes, style, enabled, visible, tooltip.");
            }
            var data = new JObject
            {
                ["gameObject"] = go.name,
                ["elementName"] = elementName,
                ["elementType"] = element.GetType().Name,
                ["modifications"] = new JArray(applied),
                ["currentClasses"] = new JArray(element.GetClasses()),
            };
            if (skipped.Count > 0) data["skipped"] = new JArray(skipped);
            return UcliToolResult.Ok(data, $"Modified element '{elementName}' on {go.name}: {string.Join(", ", applied)}");
        }

        private static JObject Describe(VisualElement element, int depth, int maxDepth)
        {
            var node = new JObject
            {
                ["type"] = element.GetType().Name,
                ["name"] = element.name ?? "",
                ["classes"] = new JArray(element.GetClasses()),
            };
            var resolved = element.resolvedStyle;
            // Only the values that say something: a set size, a visible colour.
            var shown = new (string key, bool set, JToken value)[]
            {
                ("width", resolved.width > 0, resolved.width),
                ("height", resolved.height > 0, resolved.height),
                ("color", resolved.color != Color.clear, "#" + ColorUtility.ToHtmlStringRGBA(resolved.color)),
                ("backgroundColor", resolved.backgroundColor != Color.clear, "#" + ColorUtility.ToHtmlStringRGBA(resolved.backgroundColor)),
                ("fontSize", resolved.fontSize > 0, resolved.fontSize),
            };
            var style = new JObject();
            foreach (var (key, set, value) in shown)
            {
                if (set) style[key] = value;
            }
            if (style.Count > 0) node["resolvedStyle"] = style;
            if (element is TextElement label && !string.IsNullOrEmpty(label.text)) node["text"] = label.text;
            if (depth < maxDepth && element.childCount > 0)
            {
                var children = new JArray();
                foreach (var child in element.Children()) children.Add(Describe(child, depth + 1, maxDepth));
                node["children"] = children;
            }
            else if (element.childCount > 0)
            {
                node["childCount"] = element.childCount;
                node["truncated"] = true;
            }
            return node;
        }

        private static IEnumerable<string> Classes(JObject p, string key) =>
            ParamReader.Structured(p, key) is JArray list ? list.Select(entry => entry.ToString()) : Enumerable.Empty<string>();

        private static bool TryTarget(JObject p, out GameObject go, out UcliToolResult failure)
        {
            go = null;
            failure = null;
            var target = ParamReader.TextOf(p, "target");
            if (string.IsNullOrEmpty(target))
            {
                failure = UcliToolResult.Fail("Required parameter 'target' is missing or empty.");
                return false;
            }
            go = TargetResolver.FindTarget(target, null);
            if (go != null) return true;
            failure = UcliToolResult.Fail($"Could not find target GameObject: {target}");
            return false;
        }

        private static bool TryDocument(JObject p, out GameObject go, out UIDocument document, out UcliToolResult failure)
        {
            document = null;
            if (!TryTarget(p, out go, out failure)) return false;
            document = go.GetComponent<UIDocument>();
            if (document != null) return true;
            failure = UcliToolResult.Fail($"GameObject '{go.name}' has no UIDocument component.");
            return false;
        }
    }
}
