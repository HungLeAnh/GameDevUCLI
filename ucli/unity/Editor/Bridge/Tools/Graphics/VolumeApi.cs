using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The render pipelines' volume system (`UnityEngine.Rendering.Volume`, `VolumeProfile`, `VolumeComponent`, from
    /// com.unity.render-pipelines.core) reached by reflection, so ucli compiles without the package. Every volume command
    /// goes through this class.
    /// </summary>
    internal static class VolumeApi
    {
        private const string Assembly = "Unity.RenderPipelines.Core.Runtime";
        private const BindingFlags Instance = BindingFlags.Public | BindingFlags.Instance;

        public static Type VolumeType => OptionalPackage.Find("UnityEngine.Rendering.Volume", Assembly);

        public static Type ProfileType => OptionalPackage.Find("UnityEngine.Rendering.VolumeProfile", Assembly);

        public static Type ComponentType => OptionalPackage.Find("UnityEngine.Rendering.VolumeComponent", Assembly);

        /// <summary>True when the volume types are in the project (URP or HDRP installed).</summary>
        public static bool Available => VolumeType != null && ProfileType != null && ComponentType != null;

        /// <summary>
        /// Null when the volume commands can run here; else the refusal: `not supported on &lt;pipeline&gt;` unless URP or HDRP
        /// is active, `gfx needs com.unity.render-pipelines.core` when an SRP is active but the types are missing.
        /// </summary>
        public static UcliToolResult Refusal(string command)
        {
            var kind = RenderPipelines.Active;
            if (kind != PipelineKind.Universal && kind != PipelineKind.HighDefinition) return RenderPipelines.NotSupported(command, "volumes need URP or HDRP");
            return Available ? null : RenderPipelines.NeedsPackage(RenderPipelines.CorePackage);
        }

        /// <summary>The concrete effect types (VolumeComponent subclasses), sorted by name as the Editor's culture sorts text.</summary>
        public static List<Type> EffectTypes() =>
            TypeCache.GetTypesDerivedFrom(ComponentType)
                .Where(type => !type.IsAbstract && !type.IsGenericType)
                .OrderBy(type => type.Name, StringComparer.CurrentCulture)
                .ToList();

        /// <summary>The effect type named <paramref name="name"/> (any case); null when there is none.</summary>
        public static Type EffectType(string name) =>
            string.IsNullOrEmpty(name)
                ? null
                : TypeCache.GetTypesDerivedFrom(ComponentType).FirstOrDefault(type => !type.IsAbstract && string.Equals(type.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// The Volume component a command targets: on the GameObject <paramref name="target"/> names (instance id, path or
        /// name), or the first volume of the open scenes when no target is given; null when there is none.
        /// </summary>
        public static Component Find(string target)
        {
            if (string.IsNullOrEmpty(target))
            {
                return TargetResolver.AllObjects(true).Select(go => go.GetComponent(VolumeType)).FirstOrDefault(volume => volume != null);
            }
            var go = TargetResolver.FindTarget(target, null);
            return go == null ? null : go.GetComponent(VolumeType);
        }

        public static object Get(object owner, string member)
        {
            if (owner == null) return null;
            var property = owner.GetType().GetProperty(member, Instance);
            if (property != null && property.CanRead) return property.GetValue(owner);
            return owner.GetType().GetField(member, Instance)?.GetValue(owner);
        }

        public static T Get<T>(object owner, string member, T fallback) => Get(owner, member) is T value ? value : fallback;

        public static void Set(object owner, string member, object value)
        {
            var property = owner.GetType().GetProperty(member, Instance);
            if (property != null && property.CanWrite)
            {
                property.SetValue(owner, value);
                return;
            }
            owner.GetType().GetField(member, Instance)?.SetValue(owner, value);
        }

        public static object Profile(Component volume) => Get(volume, "sharedProfile");

        public static ScriptableObject NewProfile() => ScriptableObject.CreateInstance(ProfileType);

        /// <summary>The profile's effect components, in their order (nulls skipped).</summary>
        public static List<object> Effects(object profile) =>
            Get(profile, "components") is IList list ? list.Cast<object>().Where(item => item != null).ToList() : new List<object>();

        public static object FindEffect(object profile, Type effectType) => Effects(profile).FirstOrDefault(effect => effect.GetType() == effectType);

        /// <summary>Adds an effect with every parameter overridden (VolumeProfile.Add(type, true)).</summary>
        public static object AddEffect(object profile, Type effectType)
        {
            var add = ProfileType.GetMethod("Add", new[] { typeof(Type), typeof(bool) });
            if (add == null) throw new MissingMethodException(ProfileType.FullName, "Add(Type, bool)");
            return add.Invoke(profile, new object[] { effectType, true });
        }

        public static void RemoveEffect(object profile, Type effectType)
        {
            var remove = ProfileType.GetMethod("Remove", new[] { typeof(Type) });
            if (remove == null) throw new MissingMethodException(ProfileType.FullName, "Remove(Type)");
            remove.Invoke(profile, new object[] { effectType });
        }

        /// <summary>The names of the effect's parameters whose override is on, in declaration order.</summary>
        public static List<string> OverriddenParameters(object effect)
        {
            var names = new List<string>();
            foreach (var field in effect.GetType().GetFields(Instance))
            {
                var parameter = field.GetValue(effect);
                var overrideState = parameter?.GetType().GetProperty("overrideState");
                if (overrideState != null && overrideState.GetValue(parameter) is bool on && on) names.Add(field.Name);
            }
            return names;
        }

        /// <summary>
        /// Sets one parameter (a VolumeParameter field, by name or by its camelCase form of a snake_case name) and turns its
        /// override on; false when there is no such parameter or the value does not fit.
        /// </summary>
        public static bool TrySetParameter(object effect, string name, JToken value)
        {
            if (effect == null || string.IsNullOrEmpty(name)) return false;
            var field = effect.GetType().GetField(name, Instance) ?? effect.GetType().GetField(CamelCase(name), Instance);
            var parameter = field?.GetValue(effect);
            var valueProperty = parameter?.GetType().GetProperty("value", Instance);
            if (valueProperty == null || !valueProperty.CanWrite) return false;
            try
            {
                var converted = ParameterValue(value, valueProperty.PropertyType);
                if (converted == null && valueProperty.PropertyType.IsValueType) return false;
                valueProperty.SetValue(parameter, converted);
                parameter.GetType().GetProperty("overrideState", Instance)?.SetValue(parameter, true);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static object ParameterValue(JToken value, Type type)
        {
            if (value == null || value.Type == JTokenType.Null) return null;
            if (type == typeof(Color))
            {
                if (value.Type == JTokenType.String && ColorUtility.TryParseHtmlString(value.ToString(), out var html)) return html;
                return GraphicsJson.ColorOf(value);
            }
            if (type == typeof(Vector2))
            {
                return ParamReader.Structured(value) is JArray pair && pair.Count >= 2
                    ? new Vector2(GraphicsJson.FloatOf(pair[0]) ?? 0f, GraphicsJson.FloatOf(pair[1]) ?? 0f)
                    : (object)null;
            }
            if (type == typeof(Vector3)) return GraphicsJson.Vector3Of(value);
            if (type == typeof(Vector4))
            {
                return ParamReader.Structured(value) is JArray four && four.Count >= 4
                    ? new Vector4(GraphicsJson.FloatOf(four[0]) ?? 0f, GraphicsJson.FloatOf(four[1]) ?? 0f, GraphicsJson.FloatOf(four[2]) ?? 0f, GraphicsJson.FloatOf(four[3]) ?? 0f)
                    : (object)null;
            }
            if (typeof(Texture).IsAssignableFrom(type)) return AssetDatabase.LoadAssetAtPath(value.ToString(), type);
            return PipelineOps.ConvertTo(value, type);
        }

        private static string CamelCase(string name)
        {
            if (!name.Contains("_")) return name;
            var parts = name.Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            return parts[0].ToLowerInvariant() + string.Concat(parts.Skip(1).Select(part => char.ToUpperInvariant(part[0]) + part.Substring(1)));
        }
    }
}
