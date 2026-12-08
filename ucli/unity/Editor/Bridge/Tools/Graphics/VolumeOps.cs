using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `gfx volume-*`: post-processing volumes (URP or HDRP, reached through <see cref="VolumeApi"/>). A volume is the
    /// Volume component of a GameObject; its profile is an asset or, when none is named, an unsaved profile of its own.
    /// </summary>
    internal static class VolumeOps
    {
        public const string Embedded = "(embedded)";

        /// <summary>`name`, `is_global` (default true), `weight` (1), `priority` (0), `profile_path`, `effects` (`[{type, parameters|...}]`).</summary>
        public static UcliToolResult Create(JObject p)
        {
            var refusal = VolumeApi.Refusal("gfx volume-create");
            if (refusal != null) return refusal;
            var name = ParamReader.TextOf(p, "name") ?? "Volume";
            var isGlobal = GraphicsJson.BoolOf(ParamReader.Token(p, "is_global")) ?? true;
            var weight = GraphicsJson.FloatOf(p, "weight") ?? 1f;
            var priority = GraphicsJson.FloatOf(p, "priority") ?? 0f;
            string profilePath = null;
            var rawProfilePath = ParamReader.TextOf(p, "profile_path");
            if (!string.IsNullOrEmpty(rawProfilePath) && !TryProfilePath(rawProfilePath, out profilePath, out var failure)) return failure;

            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, $"Create Volume '{name}'");
            var volume = go.AddComponent(VolumeApi.VolumeType);
            VolumeApi.Set(volume, "isGlobal", isGlobal);
            VolumeApi.Set(volume, "weight", weight);
            VolumeApi.Set(volume, "priority", priority);
            var profile = profilePath == null ? VolumeApi.NewProfile() : LoadOrCreateProfile(profilePath);
            VolumeApi.Set(volume, "sharedProfile", profile);

            var added = new List<string>();
            if (ParamReader.Structured(p, "effects") is JArray effects)
            {
                foreach (var definition in effects.OfType<JObject>())
                {
                    var typeName = definition["type"]?.ToString();
                    var type = VolumeApi.EffectType(typeName);
                    if (type == null) continue;
                    var effect = VolumeApi.AddEffect(profile, type);
                    if (effect == null) continue;
                    var parameters = definition["parameters"] as JObject ?? new JObject(definition.Properties().Where(prop => prop.Name != "type"));
                    foreach (var parameter in parameters.Properties()) VolumeApi.TrySetParameter(effect, parameter.Name, parameter.Value);
                    added.Add(typeName);
                }
                EditorUtility.SetDirty(profile);
            }
            SceneChanges.MarkDirty(volume);

            var data = new JObject
            {
                ["instanceID"] = ObjectIds.Of(go),
                ["isGlobal"] = isGlobal,
                ["weight"] = new JValue(weight),
                ["priority"] = new JValue(priority),
                ["profilePath"] = profilePath ?? Embedded,
                ["effects"] = GraphicsJson.Strings(added),
            };
            var message = $"Created {(isGlobal ? "global" : "local")} Volume '{name}'" + (added.Count > 0 ? $" with effects: {string.Join(", ", added)}" : "");
            return UcliToolResult.Ok(data, message);
        }

        /// <summary>`target`, `effect` (a type name such as Bloom). The effect is added with every parameter overridden.</summary>
        public static UcliToolResult AddEffect(JObject p)
        {
            if (!TryVolumeAndEffect(p, "gfx volume-add-effect", out var volume, out var profile, out var effectName, out var effectType, out var failure)) return failure;
            if (VolumeApi.FindEffect(profile, effectType) != null)
            {
                return UcliToolResult.Fail($"Effect '{effectName}' already exists on this Volume. Use volume-set-effect to modify it.");
            }
            if (VolumeApi.AddEffect(profile, effectType) == null) return UcliToolResult.Fail($"Failed to add effect '{effectName}'.");
            EditorUtility.SetDirty((UnityEngine.Object)profile);
            SceneChanges.MarkDirty(volume);
            var data = new JObject { ["effect"] = effectName, ["volumeInstanceID"] = ObjectIds.Of(volume.gameObject) };
            return UcliToolResult.Ok(data, $"Added '{effectName}' to Volume '{volume.gameObject.name}'.");
        }

        /// <summary>`target`, `effect`, `parameters` = `{name: value}`; each parameter set gets its override turned on.</summary>
        public static UcliToolResult SetEffect(JObject p)
        {
            if (!TryVolumeAndEffect(p, "gfx volume-set-effect", out _, out var profile, out var effectName, out var effectType, out var failure)) return failure;
            var effect = VolumeApi.FindEffect(profile, effectType);
            if (effect == null) return UcliToolResult.Fail($"Effect '{effectName}' not found on this Volume. Use volume-add-effect first.");
            if (!(ParamReader.Structured(p, "parameters") is JObject parameters)) return UcliToolResult.Fail("'parameters' dict is required.");
            var set = new List<string>();
            var failed = new List<string>();
            foreach (var parameter in parameters.Properties())
            {
                (VolumeApi.TrySetParameter(effect, parameter.Name, parameter.Value) ? set : failed).Add(parameter.Name);
            }
            EditorUtility.SetDirty((UnityEngine.Object)profile);
            var data = new JObject { ["effect"] = effectName, ["set"] = GraphicsJson.Strings(set), ["failed"] = GraphicsJson.Strings(failed) };
            var message = $"Set {set.Count} parameter(s) on '{effectName}'" + (failed.Count > 0 ? $". Failed: {string.Join(", ", failed)}" : "");
            return UcliToolResult.Ok(data, message);
        }

        /// <summary>`target`, `effect`.</summary>
        public static UcliToolResult RemoveEffect(JObject p)
        {
            if (!TryVolumeAndEffect(p, "gfx volume-remove-effect", out var volume, out var profile, out var effectName, out var effectType, out var failure)) return failure;
            if (VolumeApi.FindEffect(profile, effectType) == null) return UcliToolResult.Fail($"Effect '{effectName}' not found on this Volume.");
            VolumeApi.RemoveEffect(profile, effectType);
            EditorUtility.SetDirty((UnityEngine.Object)profile);
            SceneChanges.MarkDirty(volume);
            return UcliToolResult.Ok(new JObject { ["effect"] = effectName }, $"Removed '{effectName}' from Volume.");
        }

        /// <summary>`target` (the first volume when omitted) -> its settings, profile and effects.</summary>
        public static UcliToolResult GetInfo(JObject p)
        {
            var refusal = VolumeApi.Refusal("gfx volume-get-info");
            if (refusal != null) return refusal;
            var target = ParamReader.TextOf(p, "target");
            var volume = VolumeApi.Find(target);
            if (volume == null) return VolumeNotFound(target);
            return UcliToolResult.Ok(Describe(volume), $"Volume info for '{volume.gameObject.name}'.");
        }

        /// <summary>`target`, `weight`, `priority`, `is_global`, `blend_distance`, or the same keys inside `properties`.</summary>
        public static UcliToolResult SetProperties(JObject p)
        {
            var refusal = VolumeApi.Refusal("gfx volume-set-properties");
            if (refusal != null) return refusal;
            var target = ParamReader.TextOf(p, "target");
            var volume = VolumeApi.Find(target);
            if (volume == null) return VolumeNotFound(target);
            var values = new JObject(p.Properties());
            if (ParamReader.Structured(p, "properties") is JObject properties)
            {
                foreach (var property in properties.Properties())
                {
                    if (values[property.Name] == null) values[property.Name] = property.Value;
                }
            }
            Undo.RecordObject(volume, "Set Volume Properties");
            var changed = new List<string>();
            var weight = GraphicsJson.FloatOf(values, "weight");
            if (weight.HasValue) Change(volume, "weight", weight.Value, changed);
            var priority = GraphicsJson.FloatOf(values, "priority");
            if (priority.HasValue) Change(volume, "priority", priority.Value, changed);
            var isGlobal = GraphicsJson.BoolOf(ParamReader.Token(values, "is_global"));
            if (isGlobal.HasValue) Change(volume, "isGlobal", isGlobal.Value, changed);
            var blendDistance = GraphicsJson.FloatOf(values, "blend_distance");
            if (blendDistance.HasValue) Change(volume, "blendDistance", blendDistance.Value, changed);
            if (changed.Count == 0) return UcliToolResult.Fail("No properties specified. Use: weight, priority, is_global, blend_distance.");
            SceneChanges.MarkDirty(volume);
            return UcliToolResult.Ok(new JObject { ["changed"] = GraphicsJson.Strings(changed) }, $"Updated Volume properties: {string.Join(", ", changed)}");
        }

        /// <summary>Every effect type the project has (the `target` a client sends is not needed).</summary>
        public static UcliToolResult ListEffects(JObject p)
        {
            var refusal = VolumeApi.Refusal("gfx volume-list-effects");
            if (refusal != null) return refusal;
            var effects = new JArray();
            foreach (var type in VolumeApi.EffectTypes())
            {
                effects.Add(new JObject { ["name"] = type.Name, ["fullName"] = type.FullName, ["ns"] = type.Namespace });
            }
            var data = new JObject { ["pipeline"] = RenderPipelines.DisplayName(RenderPipelines.Active), ["effects"] = effects };
            return UcliToolResult.Ok(data, $"Found {effects.Count} available volume effects.");
        }

        /// <summary>`path` (Assets/ and `.asset` are added when missing) -> a new VolumeProfile asset there (replacing one at that path).</summary>
        public static UcliToolResult CreateProfile(JObject p)
        {
            var refusal = VolumeApi.Refusal("gfx volume-create-profile");
            if (refusal != null) return refusal;
            var raw = ParamReader.TextOf(p, "path");
            if (string.IsNullOrEmpty(raw)) return UcliToolResult.Fail("'path' parameter is required (e.g., 'Settings/MyProfile' or 'Assets/Settings/MyProfile.asset').");
            if (!TryProfilePath(raw, out var path, out var failure)) return failure;
            EnsureFolderOf(path);
            var profile = VolumeApi.NewProfile();
            AssetDatabase.CreateAsset(profile, path);
            AssetDatabase.SaveAssetIfDirty(profile);
            return UcliToolResult.Ok(new JObject { ["path"] = path }, $"Created VolumeProfile at '{path}'.");
        }

        private static JObject Describe(Component volume)
        {
            var profile = VolumeApi.Profile(volume) as UnityEngine.Object;
            var effects = new JArray();
            if (profile != null)
            {
                foreach (var effect in VolumeApi.Effects(profile))
                {
                    effects.Add(new JObject
                    {
                        ["type"] = effect.GetType().Name,
                        ["active"] = VolumeApi.Get(effect, "active", true),
                        ["overridden_params"] = GraphicsJson.Strings(VolumeApi.OverriddenParameters(effect)),
                    });
                }
            }
            return new JObject
            {
                ["name"] = volume.gameObject.name,
                ["instance_id"] = ObjectIds.Of(volume.gameObject),
                ["is_global"] = VolumeApi.Get(volume, "isGlobal", true),
                ["weight"] = new JValue(VolumeApi.Get(volume, "weight", 1f)),
                ["priority"] = new JValue(VolumeApi.Get(volume, "priority", 0f)),
                ["blend_distance"] = new JValue(VolumeApi.Get(volume, "blendDistance", 0f)),
                ["profile"] = profile != null ? profile.name : null,
                ["profile_path"] = profile != null ? AssetDatabase.GetAssetPath(profile) : "",
                ["effects"] = effects,
            };
        }

        private static bool TryVolumeAndEffect(JObject p, string command, out Component volume, out object profile, out string effectName,
            out Type effectType, out UcliToolResult failure)
        {
            volume = null;
            profile = null;
            effectType = null;
            effectName = ParamReader.TextOf(p, "effect");
            failure = VolumeApi.Refusal(command);
            if (failure != null) return false;
            if (string.IsNullOrEmpty(effectName))
            {
                failure = UcliToolResult.Fail("'effect' parameter is required (e.g., 'Bloom', 'Vignette').");
                return false;
            }
            var target = ParamReader.TextOf(p, "target");
            volume = VolumeApi.Find(target);
            if (volume == null)
            {
                failure = VolumeNotFound(target);
                return false;
            }
            effectType = VolumeApi.EffectType(effectName);
            if (effectType == null)
            {
                var available = VolumeApi.EffectTypes().Select(type => type.Name).Take(20);
                failure = UcliToolResult.Fail($"Effect type '{effectName}' not found. Available: {string.Join(", ", available)}");
                return false;
            }
            profile = VolumeApi.Profile(volume);
            if (profile == null || (profile is UnityEngine.Object unityProfile && unityProfile == null))
            {
                failure = UcliToolResult.Fail($"Volume '{volume.gameObject.name}' has no profile assigned.");
                return false;
            }
            return true;
        }

        private static UcliToolResult VolumeNotFound(string target) =>
            UcliToolResult.Fail(string.IsNullOrEmpty(target)
                ? "No Volume found in the open scenes. Specify 'target' (name or instance ID)."
                : $"Volume not found on '{target}'. Specify 'target' (name, path or instance ID of a GameObject with a Volume).");

        private static void Change(Component volume, string member, object value, List<string> changed)
        {
            VolumeApi.Set(volume, member, value);
            changed.Add(member);
        }

        private static bool TryProfilePath(string raw, out string path, out UcliToolResult failure)
        {
            failure = null;
            var withSuffix = raw.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) ? raw : raw + ".asset";
            if (!AssetPaths.TryNormalize(withSuffix, out path) || !path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
            {
                failure = UcliToolResult.Fail($"Invalid profile path '{raw}': use a path inside Assets/.");
                return false;
            }
            return true;
        }

        private static ScriptableObject LoadOrCreateProfile(string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath(path, VolumeApi.ProfileType) as ScriptableObject;
            if (existing != null) return existing;
            EnsureFolderOf(path);
            var profile = VolumeApi.NewProfile();
            AssetDatabase.CreateAsset(profile, path);
            return profile;
        }

        private static void EnsureFolderOf(string assetPath)
        {
            var slash = assetPath.LastIndexOf('/');
            if (slash > 0) AssetPaths.EnsureFolder(assetPath.Substring(0, slash));
        }
    }
}
