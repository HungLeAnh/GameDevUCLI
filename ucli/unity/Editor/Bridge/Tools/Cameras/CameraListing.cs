using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>`cam list-cameras`: every Cinemachine camera, every Unity Camera and the brain, in one reply.</summary>
    internal static class CameraListing
    {
        public static UcliToolResult List(JObject p)
        {
            var installed = CinemachineApi.Installed;
            var cinemachine = new JArray();
            if (installed)
            {
                foreach (var camera in CinemachineApi.FindAll(CinemachineApi.CameraType)) cinemachine.Add(Describe(camera));
            }

            var unity = new JArray();
            foreach (var camera in TargetResolver.AllObjects(false).Select(go => go.GetComponent<Camera>()).Where(c => c != null))
            {
                unity.Add(new JObject
                {
                    ["instanceID"] = ObjectIds.Of(camera.gameObject),
                    ["name"] = camera.gameObject.name,
                    ["depth"] = camera.depth,
                    ["fieldOfView"] = camera.fieldOfView,
                    ["hasBrain"] = installed && camera.gameObject.GetComponent(CinemachineApi.BrainType) != null,
                });
            }

            return UcliToolResult.Ok(new JObject
            {
                ["brain"] = installed ? BrainSummary() : JValue.CreateNull(),
                ["cinemachineCameras"] = cinemachine,
                ["unityCameras"] = unity,
                ["cinemachineInstalled"] = installed,
            });
        }

        private static JObject Describe(Component camera)
        {
            var follow = CinemachineApi.Get(camera, "Follow") as Transform;
            var lookAt = CinemachineApi.Get(camera, "LookAt") as Transform;
            var extensions = new JArray();
            if (CinemachineApi.ExtensionType != null)
            {
                foreach (var extension in camera.gameObject.GetComponents(CinemachineApi.ExtensionType)) extensions.Add(extension.GetType().Name);
            }
            return new JObject
            {
                ["instanceID"] = ObjectIds.Of(camera.gameObject),
                ["name"] = camera.gameObject.name,
                ["isLive"] = CinemachineApi.Get(camera, "IsLive") is bool live && live,
                ["priority"] = CinemachineApi.ReadPriority(camera),
                ["follow"] = Reference(follow),
                ["lookAt"] = Reference(lookAt),
                ["body"] = AnimationParams.TextOrNull(CinemachineApi.PipelineComponent(camera, "Body")?.GetType().Name),
                ["aim"] = AnimationParams.TextOrNull(CinemachineApi.PipelineComponent(camera, "Aim")?.GetType().Name),
                ["noise"] = AnimationParams.TextOrNull(CinemachineApi.PipelineComponent(camera, "Noise")?.GetType().Name),
                ["extensions"] = extensions,
            };
        }

        private static JToken Reference(Transform target) =>
            target == null ? JValue.CreateNull() : new JObject { ["name"] = target.gameObject.name, ["instanceID"] = ObjectIds.Of(target.gameObject) };

        private static JToken BrainSummary()
        {
            var brain = CinemachineApi.FindBrain();
            if (brain == null) return JValue.CreateNull();
            var active = CinemachineApi.ActiveCamera(brain, out var activeName, out var activeId);
            return new JObject
            {
                ["exists"] = true,
                ["gameObject"] = brain.gameObject.name,
                ["instanceID"] = ObjectIds.Of(brain.gameObject),
                ["activeCameraName"] = AnimationParams.TextOrNull(active ? activeName : null),
                ["activeCameraID"] = activeId.HasValue ? new JValue(activeId.Value) : JValue.CreateNull(),
                ["isBlending"] = CinemachineApi.Get(brain, "IsBlending") is bool blending && blending,
            };
        }
    }
}
