#if UNITY_VFX_GRAPH
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.VFX;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `vfx vfx-*`: VFX Graph assets and the VisualEffect component (exposed parameters, events, playback). Compiled only
    /// when the project has com.unity.visualeffectgraph (asmdef versionDefines -> UNITY_VFX_GRAPH).
    /// </summary>
    internal static class VfxGraphOps
    {
        private const string PackageName = "com.unity.visualeffectgraph";
        private const string DefaultFolder = "Assets/VFX";
        private const string DefaultTemplate = "empty";

        // ---- assets ----

        /// <summary>`assetName`, `folderPath` (Assets/VFX), `template` (empty), `overwrite` -> a new .vfx copied from a template.</summary>
        public static UcliToolResult CreateAsset(JObject p)
        {
            var assetName = ParamReader.TextOf(p, "assetName");
            var folder = ParamReader.TextOf(p, "folderPath") ?? DefaultFolder;
            var template = ParamReader.TextOf(p, "template") ?? DefaultTemplate;
            if (string.IsNullOrEmpty(assetName)) return UcliToolResult.Fail("assetName is required");
            if (PackageInfo.FindForAssetPath("Packages/" + PackageName) == null) return UcliToolResult.Fail(VfxTools.NeedsPackage);

            if (!AssetPaths.TryNormalize(folder, out folder) || !folder.StartsWith("Assets", StringComparison.Ordinal)) return UcliToolResult.Fail("Invalid folderPath: VFX assets must live under Assets/.");
            AssetPaths.EnsureFolder(folder);
            var assetPath = $"{folder.TrimEnd('/')}/{assetName}.vfx";
            if (AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(assetPath) != null)
            {
                if (!VfxValues.Bool(VfxTargets.Get(p, "overwrite"))) return UcliToolResult.Fail($"Asset already exists at {assetPath}. Set overwrite=true to replace.");
                AssetDatabase.DeleteAsset(assetPath);
            }
            var templateAssetPath = ToAssetPath(FindTemplate(template));
            if (string.IsNullOrEmpty(templateAssetPath)) return UcliToolResult.Fail("VFX template not found. Add a .vfx template asset or install VFX Graph templates.");
            if (!AssetDatabase.CopyAsset(templateAssetPath, assetPath)) return UcliToolResult.Fail($"Failed to copy VFX template from {templateAssetPath}");
            AssetDatabase.Refresh();
            var created = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(assetPath);
            if (created == null) return UcliToolResult.Fail("Failed to create VFX asset. Try using a template from list_templates.");
            return UcliToolResult.Ok(new JObject { ["assetPath"] = assetPath, ["assetName"] = created.name, ["template"] = template }, $"Created VFX asset: {assetPath}");
        }

        /// <summary>`target`, `assetPath` (under Assets/, `.vfx` implied; a bare name is searched for) -> the asset set on the VisualEffect.</summary>
        public static UcliToolResult AssignAsset(JObject p)
        {
            if (!TryFind(p, "VisualEffect component not found", out var effect, out var failure)) return failure;
            var path = ParamReader.TextOf(p, "assetPath");
            if (string.IsNullOrEmpty(path)) return UcliToolResult.Fail("assetPath is required");
            if (path.Contains("\\") || path.Contains("..") || Path.IsPathRooted(path)) return UcliToolResult.Fail("Invalid assetPath: traversal and absolute paths are not allowed");
            if (path.StartsWith("Packages/")) return UcliToolResult.Fail("Invalid assetPath: VFX assets must live under Assets/.");
            if (!path.StartsWith("Assets/")) path = "Assets/" + path;
            if (!path.EndsWith(".vfx")) path += ".vfx";

            var asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(path);
            if (asset == null)
            {
                var byName = AssetDatabase.FindAssets($"t:VisualEffectAsset {Path.GetFileNameWithoutExtension(path)}");
                if (byName.Length > 0)
                {
                    path = AssetDatabase.GUIDToAssetPath(byName[0]);
                    asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(path);
                }
            }
            if (asset == null) return UcliToolResult.Fail($"VFX asset not found: {path}");
            Undo.RecordObject(effect, "Assign VFX Asset");
            effect.visualEffectAsset = asset;
            EditorUtility.SetDirty(effect);
            return UcliToolResult.Ok(new JObject { ["gameObject"] = effect.gameObject.name, ["assetName"] = asset.name, ["assetPath"] = path },
                $"Assigned VFX asset '{asset.name}' to {effect.gameObject.name}");
        }

        /// <summary>The templates the package ships and every VFX asset of the project: `{count, templates:[{name, path, source}]}`.</summary>
        public static UcliToolResult ListTemplates(JObject p)
        {
            var templates = new JArray();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var package = PackageInfo.FindForAssetPath("Packages/" + PackageName);
            var packageRoot = package?.resolvedPath.Replace('\\', '/');
            foreach (var root in TemplateRoots(package, true))
            {
                if (!Directory.Exists(root)) continue;
                foreach (var file in VfxFiles(root))
                {
                    var absolute = file.Replace('\\', '/');
                    var isPackage = packageRoot != null && absolute.StartsWith(packageRoot, StringComparison.Ordinal);
                    var path = isPackage ? "Packages/" + package.name + absolute.Substring(packageRoot.Length) : ToAssetPath(absolute) ?? absolute;
                    if (seen.Add(path)) templates.Add(new JObject { ["name"] = Path.GetFileNameWithoutExtension(file), ["path"] = path, ["source"] = isPackage ? "package" : "project" });
                }
            }
            foreach (var guid in AssetDatabase.FindAssets("t:VisualEffectAsset"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid).Replace('\\', '/');
                if (seen.Add(path)) templates.Add(new JObject { ["name"] = Path.GetFileNameWithoutExtension(path), ["path"] = path, ["source"] = "project" });
            }
            return UcliToolResult.Ok(new JObject { ["count"] = templates.Count, ["templates"] = templates });
        }

        /// <summary>`folder` (under Assets/), `search` -> `{count, assets:[{name, path, guid}]}`.</summary>
        public static UcliToolResult ListAssets(JObject p)
        {
            var folder = ParamReader.TextOf(p, "folder");
            var search = ParamReader.TextOf(p, "search");
            var filter = string.IsNullOrEmpty(search) ? "t:VisualEffectAsset" : "t:VisualEffectAsset " + search;
            string[] guids;
            if (string.IsNullOrEmpty(folder))
            {
                guids = AssetDatabase.FindAssets(filter);
            }
            else
            {
                if (folder.Contains("\\") || folder.Contains("..") || Path.IsPathRooted(folder)) return UcliToolResult.Fail("Invalid folder: traversal and absolute paths are not allowed");
                if (folder.StartsWith("Packages/")) return UcliToolResult.Fail("Invalid folder: VFX assets must live under Assets/.");
                if (!folder.StartsWith("Assets/")) folder = "Assets/" + folder;
                guids = AssetDatabase.FindAssets(filter, new[] { folder });
            }
            var assets = new JArray();
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var asset = AssetDatabase.LoadAssetAtPath<VisualEffectAsset>(path);
                if (asset != null) assets.Add(new JObject { ["name"] = asset.name, ["path"] = path, ["guid"] = guid });
            }
            return UcliToolResult.Ok(new JObject { ["count"] = assets.Count, ["assets"] = assets });
        }

        // ---- state ----

        /// <summary>`target` -> asset, live particle count, culled, paused, play rate and seed.</summary>
        public static UcliToolResult GetInfo(JObject p)
        {
            if (!TryFind(p, out var effect, out var failure)) return failure;
            return UcliToolResult.Ok(new JObject
            {
                ["gameObject"] = effect.gameObject.name,
                ["assetName"] = effect.visualEffectAsset != null ? effect.visualEffectAsset.name : "None",
                ["aliveParticleCount"] = effect.aliveParticleCount,
                ["culled"] = effect.culled,
                ["pause"] = effect.pause,
                ["playRate"] = effect.playRate,
                ["startSeed"] = effect.startSeed,
            });
        }

        // ---- exposed parameters ----

        public static UcliToolResult SetFloat(JObject p) => SetScalar<float>(p, (effect, name, value) => effect.SetFloat(name, value));

        public static UcliToolResult SetInt(JObject p) => SetScalar<int>(p, (effect, name, value) => effect.SetInt(name, value));

        public static UcliToolResult SetBool(JObject p) => SetScalar<bool>(p, (effect, name, value) => effect.SetBool(name, value));

        public static UcliToolResult SetVector2(JObject p) => SetVector(p, 2);

        public static UcliToolResult SetVector3(JObject p) => SetVector(p, 3);

        public static UcliToolResult SetVector4(JObject p) => SetVector(p, 4);

        /// <summary>`parameter`, `value` (`[r,g,b,a]` or a color) -> an exposed color, written as a Vector4.</summary>
        public static UcliToolResult SetColor(JObject p)
        {
            if (!TryParameter(p, out var effect, out var name, out var failure)) return failure;
            var color = VfxValues.ColorOf(VfxTargets.Get(p, "value"));
            Undo.RecordObject(effect, $"Set VFX Color {name}");
            effect.SetVector4(name, new Vector4(color.r, color.g, color.b, color.a));
            EditorUtility.SetDirty(effect);
            return UcliToolResult.Ok(null, $"Set color {name}");
        }

        /// <summary>`parameter`, `gradient` -> an exposed gradient.</summary>
        public static UcliToolResult SetGradient(JObject p)
        {
            if (!TryParameter(p, out var effect, out var name, out var failure)) return failure;
            Undo.RecordObject(effect, $"Set VFX Gradient {name}");
            effect.SetGradient(name, VfxValues.GradientOf(VfxTargets.Get(p, "gradient")));
            EditorUtility.SetDirty(effect);
            return UcliToolResult.Ok(null, $"Set gradient {name}");
        }

        /// <summary>`parameter`, `texturePath` -> an exposed texture.</summary>
        public static UcliToolResult SetTexture(JObject p)
        {
            if (!TryFind(p, out var effect, out var failure)) return failure;
            var name = ParamReader.TextOf(p, "parameter");
            var path = ParamReader.TextOf(p, "texturePath");
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path)) return UcliToolResult.Fail("Parameter and texturePath required");
            var texture = VfxAssets.Find<Texture>(path);
            if (texture == null) return UcliToolResult.Fail($"Texture not found: {path}");
            Undo.RecordObject(effect, $"Set VFX Texture {name}");
            effect.SetTexture(name, texture);
            EditorUtility.SetDirty(effect);
            return UcliToolResult.Ok(null, $"Set texture {name} = {texture.name}");
        }

        /// <summary>`parameter`, `meshPath` -> an exposed mesh.</summary>
        public static UcliToolResult SetMesh(JObject p)
        {
            if (!TryFind(p, out var effect, out var failure)) return failure;
            var name = ParamReader.TextOf(p, "parameter");
            var path = ParamReader.TextOf(p, "meshPath");
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(path)) return UcliToolResult.Fail("Parameter and meshPath required");
            var mesh = VfxAssets.Find<Mesh>(path);
            if (mesh == null) return UcliToolResult.Fail($"Mesh not found: {path}");
            Undo.RecordObject(effect, $"Set VFX Mesh {name}");
            effect.SetMesh(name, mesh);
            EditorUtility.SetDirty(effect);
            return UcliToolResult.Ok(null, $"Set mesh {name} = {mesh.name}");
        }

        /// <summary>`parameter`, `curve` -> an exposed animation curve.</summary>
        public static UcliToolResult SetCurve(JObject p)
        {
            if (!TryParameter(p, out var effect, out var name, out var failure)) return failure;
            Undo.RecordObject(effect, $"Set VFX Curve {name}");
            effect.SetAnimationCurve(name, VfxValues.CurveOf(VfxTargets.Get(p, "curve"), 1f));
            EditorUtility.SetDirty(effect);
            return UcliToolResult.Ok(null, $"Set curve {name}");
        }

        /// <summary>`eventName`, with optional position, velocity, color (rgb), size, lifetime as the event's attributes.</summary>
        public static UcliToolResult SendEvent(JObject p)
        {
            if (!TryFind(p, out var effect, out var failure)) return failure;
            var eventName = ParamReader.TextOf(p, "eventName");
            if (string.IsNullOrEmpty(eventName)) return UcliToolResult.Fail("Event name required");
            var attributes = effect.CreateVFXEventAttribute();
            var position = VfxTargets.Get(p, "position");
            if (position != null) attributes.SetVector3("position", VfxValues.Vector3Of(position));
            var velocity = VfxTargets.Get(p, "velocity");
            if (velocity != null) attributes.SetVector3("velocity", VfxValues.Vector3Of(velocity));
            var color = VfxTargets.Get(p, "color");
            if (color != null)
            {
                var value = VfxValues.ColorOf(color);
                attributes.SetVector3("color", new Vector3(value.r, value.g, value.b));
            }
            var size = VfxTargets.Get(p, "size");
            if (size != null) attributes.SetFloat("size", VfxValues.Float(size));
            var lifetime = VfxTargets.Get(p, "lifetime");
            if (lifetime != null) attributes.SetFloat("lifetime", VfxValues.Float(lifetime));
            effect.SendEvent(eventName, attributes);
            return UcliToolResult.Ok(null, $"Sent event '{eventName}'");
        }

        // ---- playback ----

        public static UcliToolResult Play(JObject p) => Control(p, "play");

        public static UcliToolResult Stop(JObject p) => Control(p, "stop");

        /// <summary>Pause toggles: a paused effect resumes.</summary>
        public static UcliToolResult Pause(JObject p) => Control(p, "pause");

        public static UcliToolResult Reinit(JObject p) => Control(p, "reinit");

        /// <summary>`playRate` (default 1).</summary>
        public static UcliToolResult SetPlaybackSpeed(JObject p)
        {
            if (!TryFind(p, out var effect, out var failure)) return failure;
            var rate = VfxValues.Float(VfxTargets.Get(p, "playRate"), 1f);
            Undo.RecordObject(effect, "Set VFX Play Rate");
            effect.playRate = rate;
            EditorUtility.SetDirty(effect);
            return UcliToolResult.Ok(null, $"Set play rate = {VfxValues.Text(rate)}");
        }

        /// <summary>`seed` (default 0), `resetSeedOnPlay` (default true).</summary>
        public static UcliToolResult SetSeed(JObject p)
        {
            if (!TryFind(p, out var effect, out var failure)) return failure;
            var seed = Convert.ToUInt32(VfxTargets.Get(p, "seed")?.ToString() ?? "0", CultureInfo.InvariantCulture);
            var reset = VfxValues.Bool(VfxTargets.Get(p, "resetSeedOnPlay"), true);
            Undo.RecordObject(effect, "Set VFX Seed");
            effect.startSeed = seed;
            effect.resetSeedOnPlay = reset;
            EditorUtility.SetDirty(effect);
            return UcliToolResult.Ok(null, $"Set seed = {seed}");
        }

        // ---- shared ----

        private static UcliToolResult Control(JObject p, string action)
        {
            if (!TryFind(p, out var effect, out var failure)) return failure;
            switch (action)
            {
                case "play": effect.Play(); break;
                case "stop": effect.Stop(); break;
                case "pause": effect.pause = !effect.pause; break;
                case "reinit": effect.Reinit(); break;
            }
            return UcliToolResult.Ok(null, $"VFX {action}");
        }

        private static UcliToolResult SetScalar<T>(JObject p, Action<VisualEffect, string, T> setter)
        {
            if (!TryFind(p, out var effect, out var failure)) return failure;
            var name = ParamReader.TextOf(p, "parameter");
            if (string.IsNullOrEmpty(name)) return UcliToolResult.Fail("Parameter name required");
            var token = VfxTargets.Get(p, "value");
            if (token == null) return UcliToolResult.Fail("Value required");
            T value;
            try
            {
                value = token.ToObject<T>();
            }
            catch (Exception ex) when (ex is Newtonsoft.Json.JsonException || ex is InvalidCastException || ex is FormatException)
            {
                return UcliToolResult.Fail($"Invalid value for {name}: {ex.Message}");
            }
            Undo.RecordObject(effect, $"Set VFX {name}");
            setter(effect, name, value);
            EditorUtility.SetDirty(effect);
            return UcliToolResult.Ok(null, $"Set {name} = {Convert.ToString(value, CultureInfo.InvariantCulture)}");
        }

        private static UcliToolResult SetVector(JObject p, int size)
        {
            if (!TryParameter(p, out var effect, out var name, out var failure)) return failure;
            var value = VfxValues.VectorOf(VfxTargets.Get(p, "value"), size);
            Undo.RecordObject(effect, $"Set VFX {name}");
            switch (size)
            {
                case 2: effect.SetVector2(name, new Vector2(value.x, value.y)); break;
                case 3: effect.SetVector3(name, new Vector3(value.x, value.y, value.z)); break;
                default: effect.SetVector4(name, value); break;
            }
            EditorUtility.SetDirty(effect);
            return UcliToolResult.Ok(null, $"Set {name}");
        }

        private static bool TryFind(JObject p, out VisualEffect effect, out UcliToolResult failure) => TryFind(p, "VisualEffect not found", out effect, out failure);

        private static bool TryFind(JObject p, string notFound, out VisualEffect effect, out UcliToolResult failure)
        {
            failure = null;
            var go = TargetResolver.FindTarget(ParamReader.TextOf(p, "target"), ParamReader.TextOf(p, "searchMethod"));
            effect = go != null ? go.GetComponent<VisualEffect>() : null;
            if (effect != null) return true;
            failure = UcliToolResult.Fail(notFound);
            return false;
        }

        private static bool TryParameter(JObject p, out VisualEffect effect, out string name, out UcliToolResult failure)
        {
            name = null;
            if (!TryFind(p, out effect, out failure)) return false;
            name = ParamReader.TextOf(p, "parameter");
            if (!string.IsNullOrEmpty(name)) return true;
            failure = UcliToolResult.Fail("Parameter name required");
            return false;
        }

        private static IEnumerable<string> TemplateRoots(PackageInfo package, bool includeVfxFolder)
        {
            if (package != null)
            {
                yield return Path.Combine(package.resolvedPath, "Editor/Templates");
                yield return Path.Combine(package.resolvedPath, "Samples");
            }
            var assets = Application.dataPath;
            yield return Path.Combine(assets, "VFX/Templates");
            if (includeVfxFolder) yield return Path.Combine(assets, "VFX");
        }

        private static IEnumerable<string> VfxFiles(string root)
        {
            var files = Directory.GetFiles(root, "*.vfx", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            return files;
        }

        /// <summary>The file of the template called <paramref name="name"/> (the name as it is, or with a VFX / Simple prefix or suffix; else any template whose name contains it).</summary>
        private static string FindTemplate(string name)
        {
            var package = PackageInfo.FindForAssetPath("Packages/" + PackageName);
            var patterns = new[] { $"{name}.vfx", $"VFX{name}.vfx", $"Simple{name}.vfx", $"{name}VFX.vfx" };
            foreach (var root in TemplateRoots(package, false))
            {
                if (!Directory.Exists(root)) continue;
                foreach (var pattern in patterns)
                {
                    var match = Directory.GetFiles(root, pattern, SearchOption.AllDirectories).FirstOrDefault();
                    if (match != null) return match;
                }
                var partial = VfxFiles(root).FirstOrDefault(file => Path.GetFileNameWithoutExtension(file).IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);
                if (partial != null) return partial;
            }
            var guid = AssetDatabase.FindAssets($"t:VisualEffectAsset {name}").FirstOrDefault();
            if (guid == null) return null;
            var assetPath = AssetDatabase.GUIDToAssetPath(guid);
            if (assetPath.StartsWith("Assets/")) return Path.Combine(Application.dataPath, assetPath.Substring("Assets/".Length));
            var owner = PackageInfo.FindForAssetPath(assetPath);
            return owner == null ? null : Path.Combine(owner.resolvedPath, assetPath.Substring(("Packages/" + owner.name + "/").Length));
        }

        /// <summary>A file on disk as the Assets/ or Packages/ path the AssetDatabase uses; null when it lies in neither.</summary>
        private static string ToAssetPath(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            var normal = file.Replace('\\', '/');
            var assets = Application.dataPath.Replace('\\', '/');
            if (normal.StartsWith(assets + "/", StringComparison.Ordinal)) return "Assets/" + normal.Substring(assets.Length + 1);
            var package = PackageInfo.FindForAssetPath("Packages/" + PackageName);
            if (package == null) return null;
            var root = package.resolvedPath.Replace('\\', '/');
            return normal.StartsWith(root + "/", StringComparison.Ordinal) ? "Packages/" + package.name + "/" + normal.Substring(root.Length + 1) : null;
        }
    }
}
#endif
