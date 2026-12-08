using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `cam screenshot|shot|screenshot-multiview`: a camera drawn into a RenderTexture and read back. The picture depends on
    /// the GPU and the Game view, so these have no golden.
    /// </summary>
    internal static class CameraShots
    {
        public const string DefaultFolder = "Assets/Screenshots";
        public const int FallbackWidth = 1920;
        public const int FallbackHeight = 1080;
        public const int MaxSide = 8192;
        public const int MaxSuperSize = 8;
        public const int MultiviewTileSide = 480;
        private const int GridColumns = 3;

        /// <summary>`fileName`, `superSize` (resolution multiplier), `includeImage`, `outputFolder` -> a PNG of the main camera.</summary>
        public static UcliToolResult Screenshot(JObject p)
        {
            var camera = MainCamera();
            if (camera == null) return UcliToolResult.Fail("No camera found in the scene.");
            var superSize = Mathf.Clamp(ParamReader.IntOf(p, "superSize") ?? 1, 1, MaxSuperSize);
            var width = Mathf.Clamp((Screen.width > 0 ? Screen.width : FallbackWidth) * superSize, 1, MaxSide);
            var height = Mathf.Clamp((Screen.height > 0 ? Screen.height : FallbackHeight) * superSize, 1, MaxSide);

            Texture2D image = null;
            try
            {
                image = Render(camera, width, height);
                var png = image.EncodeToPNG();
                var path = Save(png, ParamReader.TextOf(p, "fileName"), ParamReader.TextOf(p, "outputFolder"), out var full);
                var data = new JObject
                {
                    ["path"] = path,
                    ["fullPath"] = full,
                    ["superSize"] = superSize,
                    ["isAsync"] = false,
                    ["camera"] = camera.name,
                    ["captureSource"] = "game_view",
                };
                if (ParamReader.FlagOf(p, "includeImage") == true)
                {
                    data["imageBase64"] = Convert.ToBase64String(png);
                    data["imageWidth"] = width;
                    data["imageHeight"] = height;
                }
                return UcliToolResult.Ok(data, $"Screenshot captured to '{path}' (camera: {camera.name}).");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Error capturing screenshot: {ex.Message}");
            }
            finally
            {
                if (image != null) UnityEngine.Object.DestroyImmediate(image);
            }
        }

        /// <summary>
        /// Six views (front, back, left, right, top, bird's-eye) of the scene's renderers from a temporary camera, joined into one
        /// contact sheet that comes back inline. Nothing is saved.
        /// </summary>
        public static UcliToolResult Multiview(JObject p)
        {
            var bounds = new Bounds();
            var found = false;
            foreach (var renderer in TargetResolver.AllObjects(false).SelectMany(go => go.GetComponents<Renderer>()))
            {
                if (!renderer.gameObject.activeInHierarchy) continue;
                if (!found) bounds = renderer.bounds;
                else bounds.Encapsulate(renderer.bounds);
                found = true;
            }
            if (!found) return UcliToolResult.Fail("No renderers found in the scene. Cannot determine scene bounds for batch capture.");

            var center = bounds.center;
            var radius = Mathf.Max(bounds.extents.magnitude * 2.5f, 5f);
            var views = new[]
            {
                new KeyValuePair<string, Vector3>("front", center + new Vector3(0, 0, -radius)),
                new KeyValuePair<string, Vector3>("back", center + new Vector3(0, 0, radius)),
                new KeyValuePair<string, Vector3>("left", center + new Vector3(-radius, 0, 0)),
                new KeyValuePair<string, Vector3>("right", center + new Vector3(radius, 0, 0)),
                new KeyValuePair<string, Vector3>("top", center + new Vector3(0, radius, 0)),
                new KeyValuePair<string, Vector3>("bird_eye", center + new Vector3(radius * 0.7f, radius * 0.7f, -radius * 0.7f)),
            };

            var temp = new GameObject("__ucli_multiview_camera") { hideFlags = HideFlags.HideAndDontSave };
            var tiles = new List<Texture2D>();
            Texture2D sheet = null;
            try
            {
                var camera = temp.AddComponent<Camera>();
                camera.fieldOfView = 60f;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = radius * 4f;
                camera.clearFlags = CameraClearFlags.Skybox;
                var side = Mathf.Clamp(ParamReader.IntOf(p, "maxResolution") ?? MultiviewTileSide, 16, MaxSide / GridColumns);

                var shots = new JArray();
                foreach (var view in views)
                {
                    camera.transform.position = view.Value;
                    camera.transform.LookAt(center);
                    tiles.Add(Render(camera, side, side));
                    shots.Add(new JObject { ["angle"] = view.Key, ["position"] = new JArray(view.Value.x, view.Value.y, view.Value.z) });
                }

                sheet = Compose(tiles, side, GridColumns);
                return UcliToolResult.Ok(new JObject
                {
                    ["sceneCenter"] = new JArray(center.x, center.y, center.z),
                    ["sceneRadius"] = radius,
                    ["outputFolder"] = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Application.dataPath), DefaultFolder)).Replace('\\', '/'),
                    ["imageBase64"] = Convert.ToBase64String(sheet.EncodeToPNG()),
                    ["imageWidth"] = sheet.width,
                    ["imageHeight"] = sheet.height,
                    ["shots"] = shots,
                }, $"Captured {shots.Count} multi-angle screenshots as contact sheet ({sheet.width}x{sheet.height}). " +
                   $"Scene bounds center: ({center.x:F1}, {center.y:F1}, {center.z:F1}), radius: {radius:F1}.");
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Error capturing batch screenshots: {ex.Message}");
            }
            finally
            {
                foreach (var tile in tiles) UnityEngine.Object.DestroyImmediate(tile);
                if (sheet != null) UnityEngine.Object.DestroyImmediate(sheet);
                UnityEngine.Object.DestroyImmediate(temp);
            }
        }

        /// <summary>The picture a camera sees at this size (the camera's own target texture is put back afterwards).</summary>
        internal static Texture2D Render(Camera camera, int width, int height)
        {
            var texture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            try
            {
                camera.targetTexture = texture;
                camera.Render();
                RenderTexture.active = texture;
                var image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                return image;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                texture.Release();
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>The tiles side by side, <paramref name="columns"/> to a row, first tile top left.</summary>
        internal static Texture2D Compose(IList<Texture2D> tiles, int side, int columns)
        {
            var rows = (tiles.Count + columns - 1) / columns;
            var sheet = new Texture2D(columns * side, rows * side, TextureFormat.RGB24, false);
            for (var i = 0; i < tiles.Count; i++)
            {
                var x = (i % columns) * side;
                var y = (rows - 1 - i / columns) * side;
                sheet.SetPixels(x, y, side, side, tiles[i].GetPixels());
            }
            sheet.Apply();
            return sheet;
        }

        private static Camera MainCamera()
        {
            var main = Camera.main;
            if (main != null) return main;
            return TargetResolver.AllObjects(false).Select(go => go.GetComponent<Camera>()).FirstOrDefault(camera => camera != null);
        }

        /// <summary>Writes the PNG under the project (default Assets/Screenshots) and imports it when it is inside Assets/.</summary>
        private static string Save(byte[] png, string fileName, string folder, out string full)
        {
            fileName = string.IsNullOrWhiteSpace(fileName) ? $"screenshot-{DateTime.Now:yyyyMMdd-HHmmss}.png" : Path.GetFileName(fileName.Trim());
            if (!fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) fileName += ".png";
            var projectRoot = Path.GetDirectoryName(Application.dataPath);
            var directory = Path.GetFullPath(Path.Combine(projectRoot, string.IsNullOrEmpty(folder) ? DefaultFolder : folder));
            Directory.CreateDirectory(directory);
            full = Path.Combine(directory, fileName).Replace('\\', '/');
            File.WriteAllBytes(full, png);

            var root = projectRoot.Replace('\\', '/').TrimEnd('/') + "/";
            var relative = full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full.Substring(root.Length) : full;
            if (relative.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) AssetDatabase.ImportAsset(relative, ImportAssetOptions.ForceSynchronousImport);
            return relative;
        }
    }
}
