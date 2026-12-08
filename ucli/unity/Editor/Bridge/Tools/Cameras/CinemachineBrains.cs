using System;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The commands that need Cinemachine itself: `cam ensure-brain|get-brain-status|set-body|set-aim|set-noise|add-extension|
    /// remove-extension|set-blend|force-camera|release-override`. Without the package each answers that it requires it.
    /// </summary>
    internal static class CinemachineBrains
    {
        private const int OverrideBase = 999;

        // The override the last `force-camera` made; a later `release-override` ends it. Lost on a domain reload, as the override is.
        private static int _overrideId = -1;

        /// <summary>The failure every Cinemachine-only command gives when the package is missing, or null when it is there.</summary>
        public static UcliToolResult Require(string action)
        {
            if (CinemachineApi.Installed) return null;
            return UcliToolResult.Fail($"Action '{action}' requires the Cinemachine package ({CinemachineApi.PackageId}). {FallbackHint(action)}");
        }

        public static UcliToolResult Guarded(string action, BridgeToolTable.Handler handler, JObject p) => Require(action) ?? handler(p);

        /// <summary>`camera` (default: the main camera), `defaultBlendStyle`, `defaultBlendDuration` -> a CinemachineBrain on that camera.</summary>
        public static UcliToolResult EnsureBrain(JObject p)
        {
            var existing = CinemachineApi.FindBrain();
            if (existing != null)
            {
                var found = CameraOps.InstanceReply(existing.gameObject);
                found["alreadyExisted"] = true;
                return UcliToolResult.Ok(found, $"CinemachineBrain already exists on '{existing.gameObject.name}'.");
            }

            var reference = CameraParams.Text(p, "camera");
            Camera camera;
            if (reference != null) camera = CameraOps.FindReference(reference)?.GetComponent<Camera>();
            else camera = MainCamera();
            if (camera == null) return UcliToolResult.Fail("No Camera found to add CinemachineBrain to.");

            Undo.RecordObject(camera.gameObject, "Add CinemachineBrain");
            var brain = camera.gameObject.AddComponent(CinemachineApi.BrainType);
            var style = CameraParams.Text(p, "defaultBlendStyle");
            var duration = CameraParams.Float(p, "defaultBlendDuration");
            if (style != null || (duration.HasValue && duration.Value >= 0)) WriteDefaultBlend(brain, style, duration);
            GameObjectOps.MarkDirty(camera.gameObject);

            var data = CameraOps.InstanceReply(camera.gameObject);
            data["alreadyExisted"] = false;
            return UcliToolResult.Ok(data, $"CinemachineBrain added to '{camera.gameObject.name}'.");
        }

        /// <summary>The brain's live camera and blend.</summary>
        public static UcliToolResult GetStatus(JObject p)
        {
            var brain = CinemachineApi.FindBrain();
            if (brain == null) return UcliToolResult.Fail("No CinemachineBrain found in the scene.");
            var hasActive = CinemachineApi.ActiveCamera(brain, out var name, out var id);
            var blend = CinemachineApi.Get(brain, "ActiveBlend");
            return UcliToolResult.Ok(new JObject
            {
                ["gameObject"] = brain.gameObject.name,
                ["instanceID"] = ObjectIds.Of(brain.gameObject),
                ["activeCameraName"] = ParamReader.TextOrNull(hasActive ? name : null),
                ["activeCameraID"] = id.HasValue ? new JValue(id.Value) : JValue.CreateNull(),
                ["isBlending"] = CinemachineApi.Get(brain, "IsBlending") is bool blending && blending,
                ["blendDescription"] = ParamReader.TextOrNull(blend == null ? null : CinemachineApi.Get(blend, "Description") as string),
            });
        }

        /// <summary>`style`, `duration` -> the brain's default blend.</summary>
        public static UcliToolResult SetBlend(JObject p)
        {
            var brain = CinemachineApi.FindBrain();
            if (brain == null) return UcliToolResult.Fail("No CinemachineBrain found. Use 'ensure_brain' first.");
            Undo.RecordObject(brain, "Set Camera Blend");
            if (!WriteDefaultBlend(brain, CameraParams.Text(p, "style"), CameraParams.Float(p, "duration")))
            {
                return UcliToolResult.Fail("Could not find DefaultBlend property on CinemachineBrain.");
            }
            GameObjectOps.MarkDirty(brain.gameObject);
            return UcliToolResult.Ok(CameraOps.InstanceReply(brain.gameObject), "Default blend configured on CinemachineBrain.");
        }

        /// <summary>`target` -> the brain shows that camera at once; if the brain cannot override, the camera's priority is raised instead.</summary>
        public static UcliToolResult ForceCamera(JObject p)
        {
            var brain = CinemachineApi.FindBrain();
            if (brain == null) return UcliToolResult.Fail("No CinemachineBrain found. Use 'ensure_brain' first.");
            if (!CinemachineCameras.TryCamera(p, out var camera, out var failure)) return failure;
            var go = camera.gameObject;

            var method = brain.GetType().GetMethod("SetCameraOverride", BindingFlags.Public | BindingFlags.Instance);
            if (method == null)
            {
                CinemachineApi.WritePriority(camera, OverrideBase);
                return PriorityFallback(go, $"Set high priority on '{go.name}' (SetCameraOverride not available).");
            }
            try
            {
                _overrideId = (int)method.Invoke(brain, OverrideArguments(method, camera));
            }
            catch (Exception ex) when (ex is TargetInvocationException || ex is ArgumentException || ex is InvalidCastException)
            {
                CinemachineApi.WritePriority(camera, OverrideBase);
                var reason = ex is TargetInvocationException inner && inner.InnerException != null ? inner.InnerException.Message : ex.Message;
                return PriorityFallback(go, $"Forced via priority (override failed: {reason}).");
            }

            var data = CameraOps.InstanceReply(go);
            data["overrideId"] = _overrideId;
            data["method"] = "override";
            return UcliToolResult.Ok(data, $"Camera overridden to '{go.name}'.");
        }

        /// <summary>Ends the override `force-camera` made.</summary>
        public static UcliToolResult ReleaseOverride(JObject p)
        {
            var brain = CinemachineApi.FindBrain();
            if (brain == null) return UcliToolResult.Fail("No CinemachineBrain found.");
            if (_overrideId < 0) return UcliToolResult.Ok(null, "No active camera override to release.");
            var method = brain.GetType().GetMethod("ReleaseCameraOverride", BindingFlags.Public | BindingFlags.Instance);
            var released = _overrideId;
            if (method == null)
            {
                _overrideId = -1;
                return UcliToolResult.Ok(null, "Override state cleared.");
            }
            try
            {
                method.Invoke(brain, new object[] { released });
            }
            catch (Exception ex) when (ex is TargetInvocationException || ex is ArgumentException)
            {
                var reason = ex is TargetInvocationException inner && inner.InnerException != null ? inner.InnerException.Message : ex.Message;
                return UcliToolResult.Fail($"Could not release camera override {released}: {reason}");
            }
            _overrideId = -1;
            return UcliToolResult.Ok(new JObject { ["releasedOverrideId"] = released }, "Camera override released.");
        }

        /// <summary>
        /// The arguments of `SetCameraOverride` for either generation: Cinemachine 3 takes (id, priority, camA, camB, weightB,
        /// deltaTime), Cinemachine 2 takes (id, camA, camB, weightB, deltaTime). Both camera slots get the same camera, so
        /// the switch is instant.
        /// </summary>
        private static object[] OverrideArguments(MethodInfo method, Component camera)
        {
            var id = _overrideId >= 0 ? _overrideId : -1;
            return method.GetParameters().Length >= 6
                ? new object[] { id, OverrideBase, camera, camera, 1f, -1f }
                : new object[] { id, camera, camera, 1f, -1f };
        }

        private static UcliToolResult PriorityFallback(GameObject go, string message)
        {
            var data = CameraOps.InstanceReply(go);
            data["method"] = "priority";
            return UcliToolResult.Ok(data, message);
        }

        /// <summary>Writes the style and time of the brain's DefaultBlend; false when the brain has no such field.</summary>
        private static bool WriteDefaultBlend(Component brain, string style, float? duration)
        {
            using (var serialized = new SerializedObject(brain))
            {
                var blend = serialized.FindProperty("DefaultBlend") ?? serialized.FindProperty("m_DefaultBlend");
                if (blend == null) return false;
                if (style != null)
                {
                    var styleField = blend.FindPropertyRelative("Style") ?? blend.FindPropertyRelative("m_Style");
                    if (styleField != null && styleField.propertyType == SerializedPropertyType.Enum)
                    {
                        var index = Array.FindIndex(styleField.enumNames, name => name.Equals(style, StringComparison.OrdinalIgnoreCase));
                        if (index >= 0) styleField.enumValueIndex = index;
                    }
                }
                if (duration.HasValue && duration.Value >= 0)
                {
                    var time = blend.FindPropertyRelative("Time") ?? blend.FindPropertyRelative("m_Time");
                    if (time != null) time.floatValue = duration.Value;
                }
                serialized.ApplyModifiedProperties();
            }
            return true;
        }

        private static Camera MainCamera()
        {
            var main = Camera.main;
            if (main != null) return main;
            foreach (var go in TargetResolver.AllObjects(false))
            {
                var camera = go.GetComponent<Camera>();
                if (camera != null) return camera;
            }
            return null;
        }

        private static string FallbackHint(string action)
        {
            switch (action)
            {
                case "set_body":
                case "set_aim": return "Use 'set_lens' and 'set_target' for basic camera configuration.";
                case "set_blend": return "Without Cinemachine, switch cameras by enabling/disabling Camera components.";
                case "set_noise": return "Camera shake without Cinemachine requires a custom script.";
                case "ensure_brain": return "CinemachineBrain requires the Cinemachine package. Basic Camera does not need a Brain.";
                case "get_brain_status": return "No CinemachineBrain available. Cinemachine package not installed.";
                default: return "Install Cinemachine via Window > Package Manager.";
            }
        }
    }
}
