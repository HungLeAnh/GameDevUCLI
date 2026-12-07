using System;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `uitk render-ui`: draws a UIDocument (a scene object's, or a UXML file on a temporary object) into a RenderTexture
    /// and saves it as a PNG. Needs the Editor not to be playing; the capture depends on the GPU, so it has no golden.
    /// </summary>
    internal static class UiRenderer
    {
        public const string DefaultFolder = "Screenshots";
        public const int DefaultWidth = 1920;
        public const int DefaultHeight = 1080;
        private const int MaxSide = 8192;

        /// <summary>`target` or `path`, optional `width`, `height`, `include_image`, `file_name`, `output_folder`.</summary>
        public static UcliToolResult Render(JObject p)
        {
            var target = ParamReader.TextOf(p, "target");
            var uxml = ParamReader.TextOf(p, "path");
            if (string.IsNullOrEmpty(target) && string.IsNullOrEmpty(uxml))
            {
                return UcliToolResult.Fail("Either 'target' (GameObject with UIDocument) or 'path' (UXML asset path) is required.");
            }
            if (Application.isPlaying) return UcliToolResult.Fail("render_ui needs the Editor out of Play mode.");
            var width = Mathf.Clamp(ParamReader.IntOf(p, "width") ?? DefaultWidth, 1, MaxSide);
            var height = Mathf.Clamp(ParamReader.IntOf(p, "height") ?? DefaultHeight, 1, MaxSide);

            GameObject temp = null;
            PanelSettings tempPanel = null;
            RenderTexture texture = null;
            Texture2D readback = null;
            try
            {
                UIDocument document;
                if (!string.IsNullOrEmpty(target))
                {
                    var go = TargetResolver.FindTarget(target, null);
                    if (go == null) return UcliToolResult.Fail($"Could not find target GameObject: {target}");
                    document = go.GetComponent<UIDocument>();
                    if (document == null) return UcliToolResult.Fail($"GameObject '{go.name}' has no UIDocument component.");
                }
                else
                {
                    if (!AssetPaths.TryNormalize(uxml, out uxml)) return UcliToolResult.Fail("Invalid UXML path.");
                    var tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(uxml);
                    if (tree == null) return UcliToolResult.Fail($"Could not load VisualTreeAsset at: {uxml}");
                    temp = new GameObject("__ucli_render_ui") { hideFlags = HideFlags.HideAndDontSave };
                    document = temp.AddComponent<UIDocument>();
                    document.visualTreeAsset = tree;
                }
                if (document.panelSettings == null)
                {
                    tempPanel = ScriptableObject.CreateInstance<PanelSettings>();
                    tempPanel.hideFlags = HideFlags.HideAndDontSave;
                    document.panelSettings = tempPanel;
                }

                var panelSettings = document.panelSettings;
                var previousTarget = panelSettings.targetTexture;
                texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
                panelSettings.targetTexture = texture;
                try
                {
                    Repaint();
                    var saved = RenderTexture.active;
                    RenderTexture.active = texture;
                    readback = new Texture2D(width, height, TextureFormat.RGBA32, false);
                    readback.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    readback.Apply();
                    RenderTexture.active = saved;
                }
                finally
                {
                    panelSettings.targetTexture = previousTarget;
                }

                var hasContent = HasContent(readback);
                var png = readback.EncodeToPNG();
                var fileName = ParamReader.TextOf(p, "file_name");
                fileName = string.IsNullOrWhiteSpace(fileName) ? $"ui-render-{DateTime.Now:yyyyMMdd-HHmmss}.png" : fileName.Trim();
                if (!fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) fileName += ".png";
                var folder = ParamReader.TextOf(p, "output_folder");
                var projectRoot = Path.GetDirectoryName(Application.dataPath);
                var directory = Path.GetFullPath(Path.Combine(projectRoot, string.IsNullOrEmpty(folder) ? DefaultFolder : folder));
                Directory.CreateDirectory(directory);
                var full = Path.Combine(directory, fileName).Replace('\\', '/');
                File.WriteAllBytes(full, png);

                var normalisedRoot = projectRoot.Replace('\\', '/').TrimEnd('/') + "/";
                var relative = full.StartsWith(normalisedRoot, StringComparison.OrdinalIgnoreCase) ? full.Substring(normalisedRoot.Length) : full;
                if (relative.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) AssetDatabase.ImportAsset(relative, ImportAssetOptions.ForceSynchronousImport);
                var data = new JObject { ["path"] = relative, ["fullPath"] = full, ["width"] = width, ["height"] = height, ["hasContent"] = hasContent };
                if (!string.IsNullOrEmpty(target)) data["gameObject"] = target;
                if (!string.IsNullOrEmpty(uxml)) data["sourceAsset"] = uxml;
                if (ParamReader.FlagOf(p, "include_image") == true) data["imageBase64"] = Convert.ToBase64String(png);
                return UcliToolResult.Ok(data, $"UI render saved to '{relative}'.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Error rendering UI: {ex.Message}");
            }
            finally
            {
                if (texture != null) { texture.Release(); UnityEngine.Object.DestroyImmediate(texture); }
                if (readback != null) UnityEngine.Object.DestroyImmediate(readback);
                if (temp != null) UnityEngine.Object.DestroyImmediate(temp);
                if (tempPanel != null) UnityEngine.Object.DestroyImmediate(tempPanel);
            }
        }

        private static void Repaint()
        {
            var utility = typeof(UIDocument).Assembly.GetType("UnityEngine.UIElements.UIElementsRuntimeUtility");
            var method = utility?.GetMethod("RepaintOffscreenPanels", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            method?.Invoke(null, null);
        }

        private static bool HasContent(Texture2D image)
        {
            var pixels = image.GetPixels32();
            if (pixels.Length == 0) return false;
            var first = pixels[0];
            for (var i = 1; i < pixels.Length; i++)
            {
                if (pixels[i].r != first.r || pixels[i].g != first.g || pixels[i].b != first.b || pixels[i].a != first.a) return true;
            }
            return false;
        }
    }
}
