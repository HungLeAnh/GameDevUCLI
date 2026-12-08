using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// A component as `go components` describes it: `{typeName, instanceID, properties}`. Properties come from reflection
    /// over the component's public properties and its public or [SerializeField] fields, derived-most type first, in
    /// declaration order, so the output order is stable. A Transform is described by hand (flat vectors); a Camera by a safe
    /// list (its matrix properties are expensive and throw); a UIDocument without its visual tree (a cycle).
    /// </summary>
    internal static class ComponentData
    {
        private static readonly HashSet<string> SkippedNames = new HashSet<string>
        {
            "transform", "rigidbody", "rigidbody2D", "camera", "light", "animation", "constantForce", "renderer", "audio",
            "networkView", "collider", "collider2D", "hingeJoint", "particleSystem", "worldToLocalMatrix", "localToWorldMatrix",
        };

        private static readonly HashSet<string> SkippedCameraNames = new HashSet<string>
        {
            "pixelRect", "rect", "cullingMatrix", "useOcclusionCulling", "worldToCameraMatrix", "projectionMatrix",
            "nonJitteredProjectionMatrix", "previousViewProjectionMatrix", "cameraToWorldMatrix",
        };

        private static readonly Dictionary<Type, KeyValuePair<List<PropertyInfo>, List<FieldInfo>>> Cache =
            new Dictionary<Type, KeyValuePair<List<PropertyInfo>, List<FieldInfo>>>();

        public static JObject Describe(Component component, bool includeProperties = true)
        {
            var type = component.GetType();
            if (!includeProperties) return Header(component, type);
            if (type == typeof(Transform)) return OfTransform((Transform)component);
            if (type == typeof(Camera)) return OfCamera((Camera)component);
            if (IsOrDerivesFrom(type, "UnityEngine.UIElements.UIDocument")) return OfUiDocument(component, type);
            var data = Header(component, type);
            var properties = new JObject();
            var (props, fields) = MembersOf(type);
            foreach (var property in props)
            {
                if (SkippedNames.Contains(property.Name) || (type == typeof(Camera) && SkippedCameraNames.Contains(property.Name))) continue;
                Add(properties, property.Name, () => ReadProperty(component, property));
            }
            foreach (var field in fields) Add(properties, field.Name, () => field.GetValue(component));
            if (properties.Count > 0) data["properties"] = properties;
            return data;
        }

        private static JObject Header(Component component, Type type) =>
            new JObject { ["typeName"] = type.FullName, ["instanceID"] = ObjectIds.Of(component) };

        private static JObject OfTransform(Transform t)
        {
            return new JObject
            {
                ["typeName"] = typeof(Transform).FullName,
                ["instanceID"] = ObjectIds.Of(t),
                ["position"] = UnityJson.ToToken(t.position),
                ["localPosition"] = UnityJson.ToToken(t.localPosition),
                ["eulerAngles"] = UnityJson.ToToken(t.eulerAngles),
                ["localEulerAngles"] = UnityJson.ToToken(t.localEulerAngles),
                ["localScale"] = UnityJson.ToToken(t.localScale),
                ["right"] = UnityJson.ToToken(t.right),
                ["up"] = UnityJson.ToToken(t.up),
                ["forward"] = UnityJson.ToToken(t.forward),
                ["parentInstanceID"] = t.parent != null ? ObjectIds.Of(t.parent.gameObject) : 0,
                ["rootInstanceID"] = t.root != null ? ObjectIds.Of(t.root.gameObject) : 0,
                ["childCount"] = t.childCount,
                ["name"] = t.name,
                ["tag"] = t.tag,
                ["gameObjectInstanceID"] = ObjectIds.Of(t.gameObject),
            };
        }

        private static JObject OfCamera(Camera cam)
        {
            var properties = new JObject();
            var safe = new List<KeyValuePair<string, Func<object>>>
            {
                Pair("nearClipPlane", () => cam.nearClipPlane), Pair("farClipPlane", () => cam.farClipPlane),
                Pair("fieldOfView", () => cam.fieldOfView), Pair("renderingPath", () => (int)cam.renderingPath),
                Pair("actualRenderingPath", () => (int)cam.actualRenderingPath), Pair("allowHDR", () => cam.allowHDR),
                Pair("allowMSAA", () => cam.allowMSAA), Pair("allowDynamicResolution", () => cam.allowDynamicResolution),
                Pair("forceIntoRenderTexture", () => cam.forceIntoRenderTexture), Pair("orthographicSize", () => cam.orthographicSize),
                Pair("orthographic", () => cam.orthographic), Pair("opaqueSortMode", () => (int)cam.opaqueSortMode),
                Pair("transparencySortMode", () => (int)cam.transparencySortMode), Pair("depth", () => cam.depth),
                Pair("aspect", () => cam.aspect), Pair("cullingMask", () => cam.cullingMask), Pair("eventMask", () => cam.eventMask),
                Pair("backgroundColor", () => cam.backgroundColor), Pair("clearFlags", () => (int)cam.clearFlags),
                Pair("stereoEnabled", () => cam.stereoEnabled), Pair("stereoSeparation", () => cam.stereoSeparation),
                Pair("stereoConvergence", () => cam.stereoConvergence), Pair("enabled", () => cam.enabled),
                Pair("name", () => cam.name), Pair("tag", () => cam.tag),
                Pair("gameObject", () => new JObject { ["name"] = cam.gameObject.name, ["instanceID"] = ObjectIds.Of(cam.gameObject) }),
            };
            foreach (var entry in safe)
            {
                try
                {
                    var value = entry.Value();
                    if (value != null) properties[entry.Key] = value is JToken token ? token : UnityJson.ToToken(value);
                }
                catch (Exception)
                {
                    // a property that fails is left out
                }
            }
            var data = Header(cam, typeof(Camera));
            data["properties"] = properties;
            return data;
        }

        private static JObject OfUiDocument(Component component, Type type)
        {
            var properties = new JObject();
            foreach (var name in new[] { "panelSettings", "visualTreeAsset" }) properties[name] = Reference(component, type, name, true);
            Add(properties, "sortingOrder", () => type.GetProperty("sortingOrder")?.GetValue(component));
            Add(properties, "enabled", () => type.GetProperty("enabled")?.GetValue(component));
            properties["parentUI"] = Reference(component, type, "parentUI", false);
            properties["_note"] = "rootVisualElement skipped to prevent circular reference loops";
            var data = Header(component, type);
            data["properties"] = properties;
            return data;
        }

        private static JToken Reference(Component component, Type type, string name, bool withPath)
        {
            var target = type.GetProperty(name)?.GetValue(component) as UnityEngine.Object;
            if (target == null) return JValue.CreateNull();
            var reference = new JObject { ["name"] = target.name, ["instanceID"] = ObjectIds.Of(target) };
            if (withPath)
            {
                var path = AssetDatabase.GetAssetPath(target);
                reference["assetPath"] = string.IsNullOrEmpty(path) ? null : path;
            }
            return reference;
        }

        private static object ReadProperty(Component component, PropertyInfo property)
        {
            // Outside Play mode the shared forms avoid instantiating a material or mesh just to read it.
            if (!Application.isPlaying)
            {
                if (property.Name == "material" && component is Renderer r1) return r1.sharedMaterial;
                if (property.Name == "materials" && component is Renderer r2) return r2.sharedMaterials;
                if (property.Name == "mesh" && component is MeshFilter filter) return filter.sharedMesh;
            }
            return property.GetValue(component);
        }

        private static void Add(JObject properties, string name, Func<object> read)
        {
            try
            {
                var value = read();
                properties[name] = value == null ? JValue.CreateNull() : UnityJson.ToToken(value);
            }
            catch (Exception)
            {
                // an obsolete or throwing member is left out
            }
        }

        private static KeyValuePair<string, Func<object>> Pair(string name, Func<object> read) => new KeyValuePair<string, Func<object>>(name, read);

        private static (List<PropertyInfo>, List<FieldInfo>) MembersOf(Type type)
        {
            if (Cache.TryGetValue(type, out var cached)) return (cached.Key, cached.Value);
            var properties = new List<PropertyInfo>();
            var fields = new List<FieldInfo>();
            for (var current = type; current != null && current != typeof(MonoBehaviour) && current != typeof(object); current = current.BaseType)
            {
                foreach (var property in current.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (!property.CanRead || property.GetIndexParameters().Length > 0 || property.Name == "transform" || IsUnsafe(property.PropertyType)) continue;
                    if (!properties.Any(p => p.Name == property.Name)) properties.Add(property);
                }
                foreach (var field in current.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (field.Name.EndsWith("k__BackingField") || IsUnsafe(field.FieldType) || fields.Any(f => f.Name == field.Name)) continue;
                    if (field.IsPublic || field.IsDefined(typeof(SerializeField), true)) fields.Add(field);
                }
            }
            Cache[type] = new KeyValuePair<List<PropertyInfo>, List<FieldInfo>>(properties, fields);
            return (properties, fields);
        }

        /// <summary>Pointers, by-refs and ref structs cannot be boxed or serialised; native-memory buffer types crash the Editor when read.</summary>
        private static bool IsUnsafe(Type type)
        {
            if (type.IsPointer || type.IsByRef) return true;
            var byRefLike = typeof(Type).GetProperty("IsByRefLike");
            if (type.IsValueType && byRefLike != null && (bool)byRefLike.GetValue(type)) return true;
            var element = type.GetElementType();
            if (element != null && IsUnsafe(element)) return true;
            var name = type.FullName ?? "";
            if (name.StartsWith("Fusion.") && name.Contains("Buffer")) return true;
            return type.GetGenericArguments().Any(IsUnsafe);
        }

        private static bool IsOrDerivesFrom(Type type, string fullName)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                if (current.FullName == fullName) return true;
            }
            return false;
        }
    }
}
