using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `cam create-camera|set-target|set-lens|set-priority`: with Cinemachine installed these work on its cameras
    /// (<see cref="CinemachineCameras"/>), without it on a plain Unity Camera, which is what this class handles.
    /// </summary>
    internal static class CameraOps
    {
        public const string InstallHint = "Install com.unity.cinemachine for presets, blending, and virtual camera features.";

        /// <summary>`name`, `follow`, `lookAt`, `preset`, `priority`, `fieldOfView`, `nearClipPlane`, `farClipPlane` -> a new camera object.</summary>
        public static UcliToolResult Create(JObject p) => CinemachineApi.Installed ? CinemachineCameras.Create(p) : CreateBasic(p);

        /// <summary>`target`, `follow` / `lookAt` -> the camera turned to look at that object.</summary>
        public static UcliToolResult SetTarget(JObject p) => CinemachineApi.Installed ? CinemachineCameras.SetTarget(p) : SetBasicTarget(p);

        /// <summary>`target`, `fieldOfView`, `nearClipPlane`, `farClipPlane`, `orthographicSize` -> the lens settings that are given.</summary>
        public static UcliToolResult SetLens(JObject p) => CinemachineApi.Installed ? CinemachineCameras.SetLens(p) : SetBasicLens(p);

        /// <summary>`target`, `priority` -> the camera's priority (a Unity Camera's draw order, `depth`).</summary>
        public static UcliToolResult SetPriority(JObject p) => CinemachineApi.Installed ? CinemachineCameras.SetPriority(p) : SetBasicPriority(p);

        /// <summary>The GameObject a command names; a number is an instance id.</summary>
        internal static GameObject Find(JObject p) =>
            TargetResolver.FindTarget(ParamReader.TextOf(p, "target"), ParamReader.TextOf(p, "searchMethod"));

        /// <summary>The GameObject a `follow` / `lookAt` setting refers to, by instance id or name.</summary>
        internal static GameObject FindReference(string reference) =>
            string.IsNullOrEmpty(reference) ? null : TargetResolver.FindTarget(reference, null);

        internal static JObject InstanceReply(GameObject go) => new JObject { ["instanceID"] = ObjectIds.Of(go) };

        private static UcliToolResult CreateBasic(JObject p)
        {
            var name = CameraParams.Text(p, "name") ?? "Camera";
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, $"Create Camera '{name}'");
            var camera = go.AddComponent<Camera>();
            camera.fieldOfView = CameraParams.Float(p, "fieldOfView") ?? 60f;
            camera.nearClipPlane = CameraParams.Float(p, "nearClipPlane") ?? 0.3f;
            camera.farClipPlane = CameraParams.Float(p, "farClipPlane") ?? 1000f;

            var follow = FindReference(CameraParams.Text(p, "follow"));
            if (follow != null) go.transform.position = follow.transform.position + new Vector3(0, 5, -10);
            var lookAt = FindReference(CameraParams.Text(p, "lookAt") ?? CameraParams.Text(p, "look_at"));
            if (lookAt != null) go.transform.LookAt(lookAt.transform);
            GameObjectOps.MarkDirty(go);

            return UcliToolResult.Ok(new JObject
            {
                ["instanceID"] = ObjectIds.Of(go),
                ["cinemachine"] = false,
                ["hint"] = InstallHint,
            }, $"Created basic Camera '{name}' (Cinemachine not installed — using Unity Camera).");
        }

        private static bool TryCamera(JObject p, out GameObject go, out Camera camera, out UcliToolResult failure)
        {
            camera = null;
            failure = null;
            go = Find(p);
            if (go == null)
            {
                failure = UcliToolResult.Fail("Target Camera not found.");
                return false;
            }
            camera = go.GetComponent<Camera>();
            if (camera != null) return true;
            failure = UcliToolResult.Fail($"No Camera component on '{go.name}'.");
            return false;
        }

        private static UcliToolResult SetBasicTarget(JObject p)
        {
            if (!TryCamera(p, out var go, out _, out var failure)) return failure;
            var reference = CameraParams.Text(p, "lookAt") ?? CameraParams.Text(p, "look_at") ?? CameraParams.Text(p, "follow");
            if (reference == null) return UcliToolResult.Fail("'follow' or 'lookAt' property is required.");
            var target = FindReference(reference);
            if (target == null) return UcliToolResult.Fail($"Target '{reference}' not found.");
            Undo.RecordObject(go.transform, "Set Camera Target");
            go.transform.LookAt(target.transform);
            GameObjectOps.MarkDirty(go);
            return UcliToolResult.Ok(InstanceReply(go), $"Camera '{go.name}' now looking at '{target.name}'.");
        }

        private static UcliToolResult SetBasicLens(JObject p)
        {
            if (!TryCamera(p, out var go, out var camera, out var failure)) return failure;
            Undo.RecordObject(camera, "Set Camera Lens");
            camera.fieldOfView = CameraParams.Float(p, "fieldOfView") ?? camera.fieldOfView;
            camera.nearClipPlane = CameraParams.Float(p, "nearClipPlane") ?? camera.nearClipPlane;
            camera.farClipPlane = CameraParams.Float(p, "farClipPlane") ?? camera.farClipPlane;
            camera.orthographicSize = CameraParams.Float(p, "orthographicSize") ?? camera.orthographicSize;
            GameObjectOps.MarkDirty(go);
            return UcliToolResult.Ok(InstanceReply(go), $"Lens properties set on Camera '{go.name}'.");
        }

        private static UcliToolResult SetBasicPriority(JObject p)
        {
            if (!TryCamera(p, out var go, out var camera, out var failure)) return failure;
            var depth = CameraParams.Float(p, "priority") ?? camera.depth;
            Undo.RecordObject(camera, "Set Camera Depth");
            camera.depth = depth;
            GameObjectOps.MarkDirty(go);
            var data = InstanceReply(go);
            data["depth"] = depth;
            return UcliToolResult.Ok(data, $"Camera '{go.name}' depth set to {AnimationParams.Num(depth)}.");
        }
    }
}
