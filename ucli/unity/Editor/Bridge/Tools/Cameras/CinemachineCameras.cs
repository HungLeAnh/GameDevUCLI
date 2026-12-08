using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The Cinemachine side of `cam create-camera|set-target|set-lens|set-priority|set-body|set-aim|set-noise|add-extension|
    /// remove-extension`. Everything goes through <see cref="CinemachineApi"/> (reflection), for Cinemachine 2 and 3.
    /// </summary>
    internal static class CinemachineCameras
    {
        private const string NotFound = "Target CinemachineCamera not found.";

        /// <summary>Preset name -> (body, aim) component type names, per Cinemachine generation.</summary>
        private static readonly Dictionary<string, string[]> PresetsV3 = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["follow"] = new[] { "CinemachineFollow", "CinemachineRotationComposer" },
            ["third_person"] = new[] { "CinemachineThirdPersonFollow", "CinemachineRotationComposer" },
            ["freelook"] = new[] { "CinemachineOrbitalFollow", "CinemachineRotationComposer" },
            ["dolly"] = new[] { "CinemachineSplineDolly", "CinemachineRotationComposer" },
            ["static"] = new[] { null, "CinemachineHardLookAt" },
            ["top_down"] = new[] { "CinemachineFollow", null },
            ["side_scroller"] = new[] { "CinemachinePositionComposer", null },
        };

        private static readonly Dictionary<string, string[]> PresetsV2 = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["follow"] = new[] { "CinemachineTransposer", "CinemachineComposer" },
            ["third_person"] = new[] { "Cinemachine3rdPersonFollow", "CinemachineComposer" },
            ["freelook"] = new[] { "CinemachineOrbitalTransposer", "CinemachineComposer" },
            ["dolly"] = new[] { "CinemachineTrackedDolly", "CinemachineComposer" },
            ["static"] = new[] { null, "CinemachineHardLookAt" },
            ["top_down"] = new[] { "CinemachineTransposer", null },
            ["side_scroller"] = new[] { "CinemachineFramingTransposer", null },
        };

        /// <summary>`name`, `preset` (default follow), `priority` (default 10), `follow`, `lookAt` -> a Cinemachine camera with that preset's body and aim.</summary>
        public static UcliToolResult Create(JObject p)
        {
            var name = CameraParams.Text(p, "name") ?? "CM Camera";
            var preset = CameraParams.Text(p, "preset") ?? "follow";
            var priority = CameraParams.Int(p, "priority") ?? 10;
            var presets = CinemachineApi.IsVersion3 ? PresetsV3 : PresetsV2;
            if (!presets.TryGetValue(preset, out var parts))
            {
                return UcliToolResult.Fail($"Unknown preset '{preset}'. Valid presets: {string.Join(", ", presets.Keys)}.");
            }

            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, $"Create CinemachineCamera '{name}'");
            var camera = go.AddComponent(CinemachineApi.CameraType);
            CinemachineApi.WritePriority(camera, priority);

            var body = AddStage(camera, parts[0]);
            var aim = AddStage(camera, parts[1]);
            var follow = CameraParams.Text(p, "follow");
            if (follow != null) CinemachineApi.Set(camera, "Follow", CameraOps.FindReference(follow)?.transform);
            var lookAt = CameraParams.Text(p, "lookAt") ?? CameraParams.Text(p, "look_at");
            if (lookAt != null) CinemachineApi.Set(camera, "LookAt", CameraOps.FindReference(lookAt)?.transform);
            GameObjectOps.MarkDirty(go);

            return UcliToolResult.Ok(new JObject
            {
                ["instanceID"] = ObjectIds.Of(go),
                ["cinemachine"] = true,
                ["preset"] = preset,
                ["priority"] = priority,
                ["body"] = AnimationParams.TextOrNull(body),
                ["aim"] = AnimationParams.TextOrNull(aim),
            }, $"Created CinemachineCamera '{name}' with preset '{preset}'.");
        }

        /// <summary>`target`, `follow`, `lookAt` -> the camera's Follow and LookAt transforms (a given empty value clears one).</summary>
        public static UcliToolResult SetTarget(JObject p)
        {
            if (!TryCamera(p, out var camera, out var failure)) return failure;
            Undo.RecordObject(camera, "Set Cinemachine Target");
            ApplyTarget(camera, p, "follow", "Follow");
            ApplyTarget(camera, p, "lookAt", "LookAt");
            GameObjectOps.MarkDirty(camera.gameObject);
            return UcliToolResult.Ok(CameraOps.InstanceReply(camera.gameObject), $"Targets set on CinemachineCamera '{camera.gameObject.name}'.");
        }

        /// <summary>`target`, `fieldOfView`, `nearClipPlane`, `farClipPlane`, `orthographicSize`, `dutch` -> the camera's Lens.</summary>
        public static UcliToolResult SetLens(JObject p)
        {
            if (!TryCamera(p, out var camera, out var failure)) return failure;
            Undo.RecordObject(camera, "Set Cinemachine Lens");
            using (var serialized = new SerializedObject(camera))
            {
                var lens = serialized.FindProperty("Lens") ?? serialized.FindProperty("m_Lens");
                if (lens == null) return UcliToolResult.Fail("Could not find Lens property on CinemachineCamera.");
                SetFloat(lens, "FieldOfView", CameraParams.Float(p, "fieldOfView"));
                SetFloat(lens, "NearClipPlane", CameraParams.Float(p, "nearClipPlane"));
                SetFloat(lens, "FarClipPlane", CameraParams.Float(p, "farClipPlane"));
                SetFloat(lens, "OrthographicSize", CameraParams.Float(p, "orthographicSize"));
                SetFloat(lens, "Dutch", CameraParams.Float(p, "dutch"));
                serialized.ApplyModifiedProperties();
            }
            GameObjectOps.MarkDirty(camera.gameObject);
            return UcliToolResult.Ok(CameraOps.InstanceReply(camera.gameObject), $"Lens properties set on CinemachineCamera '{camera.gameObject.name}'.");
        }

        /// <summary>`target`, `priority` (default 10) -> the camera's priority.</summary>
        public static UcliToolResult SetPriority(JObject p)
        {
            if (!TryCamera(p, out var camera, out var failure)) return failure;
            var priority = CameraParams.Int(p, "priority") ?? 10;
            CinemachineApi.WritePriority(camera, priority);
            GameObjectOps.MarkDirty(camera.gameObject);
            var data = CameraOps.InstanceReply(camera.gameObject);
            data["priority"] = priority;
            return UcliToolResult.Ok(data, $"Priority set to {priority} on CinemachineCamera '{camera.gameObject.name}'.");
        }

        /// <summary>`target`, `bodyType` (swaps the body component), then fields of the body from `properties`.</summary>
        public static UcliToolResult SetBody(JObject p) => ConfigureStage(p, "Body", "bodyType", "body", "Provide 'bodyType' to add one.");

        /// <summary>`target`, `aimType` (swaps the aim component), then fields of the aim from `properties`.</summary>
        public static UcliToolResult SetAim(JObject p) => ConfigureStage(p, "Aim", "aimType", "aim", "Provide 'aimType' to add one.");

        /// <summary>`target`, then fields of the noise component from `properties`; the component is added when missing.</summary>
        public static UcliToolResult SetNoise(JObject p)
        {
            if (!TryCamera(p, out var camera, out var failure)) return failure;
            var noiseType = CinemachineApi.ResolveComponent("CinemachineBasicMultiChannelPerlin");
            if (noiseType == null) return UcliToolResult.Fail("CinemachineBasicMultiChannelPerlin type not found.");
            var go = camera.gameObject;
            var existing = CinemachineApi.PipelineComponent(camera, "Noise") ?? go.GetComponent(noiseType);
            var added = existing == null;
            var noise = existing ?? CinemachineApi.AddPipelineComponent(camera, noiseType);
            if (noise == null) return UcliToolResult.Fail($"Could not add component '{noiseType.Name}' to CinemachineCamera '{go.name}'.");
            ApplyProperties(noise, p, new string[0]);
            GameObjectOps.MarkDirty(go);
            var data = CameraOps.InstanceReply(go);
            data["added"] = added;
            return UcliToolResult.Ok(data, added ? $"Added noise to CinemachineCamera '{go.name}'." : $"Noise configured on CinemachineCamera '{go.name}'.");
        }

        /// <summary>`target`, `extensionType` -> an extension component added to the camera (already there is success).</summary>
        public static UcliToolResult AddExtension(JObject p)
        {
            if (!TryCamera(p, out var camera, out var failure)) return failure;
            if (!TryExtensionType(p, out var typeName, out var type, out failure)) return failure;
            var go = camera.gameObject;
            if (go.GetComponent(type) != null) return UcliToolResult.Ok(null, $"Extension '{typeName}' already exists on '{go.name}'.");
            var extension = Undo.AddComponent(go, type);
            ApplyProperties(extension, p, new[] { "extensionType", "extension_type" });
            GameObjectOps.MarkDirty(go);
            var data = CameraOps.InstanceReply(go);
            data["extensionType"] = typeName;
            return UcliToolResult.Ok(data, $"Extension '{typeName}' added to CinemachineCamera '{go.name}'.");
        }

        /// <summary>`target`, `extensionType` -> the extension component removed from the camera.</summary>
        public static UcliToolResult RemoveExtension(JObject p)
        {
            if (!TryCamera(p, out var camera, out var failure)) return failure;
            if (!TryExtensionType(p, out var typeName, out var type, out failure)) return failure;
            var go = camera.gameObject;
            var extension = go.GetComponent(type);
            if (extension == null) return UcliToolResult.Fail($"Extension '{typeName}' not found on '{go.name}'.");
            Undo.DestroyObjectImmediate(extension);
            GameObjectOps.MarkDirty(go);
            return UcliToolResult.Ok(CameraOps.InstanceReply(go), $"Extension '{typeName}' removed from CinemachineCamera '{go.name}'.");
        }

        /// <summary>The Cinemachine camera on the GameObject the command names.</summary>
        internal static bool TryCamera(JObject p, out Component camera, out UcliToolResult failure)
        {
            camera = null;
            failure = null;
            var go = CameraOps.Find(p);
            if (go != null) camera = go.GetComponent(CinemachineApi.CameraType);
            if (camera != null) return true;
            failure = UcliToolResult.Fail(NotFound);
            return false;
        }

        private static UcliToolResult ConfigureStage(JObject p, string stage, string typeKey, string replyKey, string hint)
        {
            if (!TryCamera(p, out var camera, out var failure)) return failure;
            var go = camera.gameObject;
            var typeName = CameraParams.Text(p, typeKey) ?? CameraParams.Text(p, ToSnake(typeKey));
            Component component;
            if (typeName != null)
            {
                var stageType = CinemachineApi.ResolveComponent(typeName);
                if (stageType == null || (!CinemachineApi.IsVersion3 && !CinemachineApi.IsPipelineComponentType(stageType, CinemachineApi.ComponentBaseType)))
                {
                    return UcliToolResult.Fail($"Could not resolve {stage.ToLowerInvariant()} component type '{typeName}'.");
                }
                component = SwapStage(camera, stage, stageType);
                if (component == null) return UcliToolResult.Fail($"Could not add component '{stageType.Name}' to CinemachineCamera '{go.name}'.");
            }
            else
            {
                component = CinemachineApi.PipelineComponent(camera, stage);
                if (component == null) return UcliToolResult.Fail($"No {stage} component found on this CinemachineCamera. {hint}");
            }
            ApplyProperties(component, p, new[] { typeKey, ToSnake(typeKey) });
            GameObjectOps.MarkDirty(go);
            var data = CameraOps.InstanceReply(go);
            data[replyKey] = component.GetType().Name;
            return UcliToolResult.Ok(data, $"{stage} configured on CinemachineCamera '{go.name}'.");
        }

        /// <summary>Adds the stage component of this type name (null name = no component); returns the type name used.</summary>
        private static string AddStage(Component camera, string typeName)
        {
            if (typeName == null) return null;
            var type = CinemachineApi.ResolveComponent(typeName);
            if (type == null) return null;
            return CinemachineApi.AddPipelineComponent(camera, type) == null ? null : typeName;
        }

        private static Component SwapStage(Component camera, string stage, Type type)
        {
            var existing = CinemachineApi.PipelineComponent(camera, stage);
            if (existing != null && existing.GetType() != type) CinemachineApi.RemovePipelineComponent(camera, existing);
            return CinemachineApi.AddPipelineComponent(camera, type);
        }

        private static bool TryExtensionType(JObject p, out string typeName, out Type type, out UcliToolResult failure)
        {
            failure = null;
            type = null;
            typeName = CameraParams.Text(p, "extensionType") ?? CameraParams.Text(p, "extension_type");
            if (string.IsNullOrEmpty(typeName))
            {
                failure = UcliToolResult.Fail("'extensionType' property is required.");
                return false;
            }
            type = CinemachineApi.ResolveComponent(typeName);
            if (type != null) return true;
            failure = UcliToolResult.Fail($"Extension type '{typeName}' not found.");
            return false;
        }

        private static void ApplyTarget(Component camera, JObject p, string key, string property)
        {
            var properties = CameraParams.Properties(p);
            var token = ParamReader.Token(p, key);
            if (token == null && properties != null) token = properties[key];
            if (token == null) return;
            var go = token.Type == JTokenType.Null ? null : CameraOps.FindReference(token.ToString());
            if (token.Type == JTokenType.Null || go != null) CinemachineApi.Set(camera, property, go?.transform);
        }

        private static void SetFloat(SerializedProperty parent, string name, float? value)
        {
            if (!value.HasValue) return;
            var child = parent.FindPropertyRelative(name) ?? parent.FindPropertyRelative("m_" + name);
            if (child != null && child.propertyType == SerializedPropertyType.Float) child.floatValue = value.Value;
        }

        /// <summary>Sets the fields named in `properties` on the component (public fields and properties, by name).</summary>
        private static void ApplyProperties(Component component, JObject p, string[] skip)
        {
            var properties = CameraParams.Properties(p);
            if (component == null || properties == null) return;
            Undo.RecordObject(component, $"Configure {component.GetType().Name}");
            var skipped = new HashSet<string>(skip, StringComparer.OrdinalIgnoreCase);
            var settable = new JObject();
            foreach (var property in properties.Properties())
            {
                if (!skipped.Contains(property.Name)) settable[property.Name] = property.Value;
            }
            PropertyWriter.Apply(component, settable);
        }

        private static string ToSnake(string camel) =>
            System.Text.RegularExpressions.Regex.Replace(camel, "([a-z0-9])([A-Z])", "$1_$2").ToLowerInvariant();
    }
}
