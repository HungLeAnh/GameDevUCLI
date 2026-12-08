using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The one gateway to Cinemachine. The package is optional, so every type is found by name at run time, for both
    /// generations: Cinemachine 3 (`Unity.Cinemachine.CinemachineCamera`) and Cinemachine 2 (`Cinemachine.CinemachineVirtualCamera`).
    /// </summary>
    internal static class CinemachineApi
    {
        public const string PackageId = "com.unity.cinemachine";

        private static readonly string[] CameraNames = { "Unity.Cinemachine.CinemachineCamera", "Cinemachine.CinemachineVirtualCamera" };
        private static readonly string[] BrainNames = { "Unity.Cinemachine.CinemachineBrain", "Cinemachine.CinemachineBrain" };
        private static readonly string[] ExtensionNames = { "Unity.Cinemachine.CinemachineExtension", "Cinemachine.CinemachineExtension" };
        private static readonly string[] Namespaces = { "Unity.Cinemachine.", "Cinemachine." };

        private static bool _probed;
        private static Type _camera;
        private static Type _brain;
        private static Type _extension;

        /// <summary>True when both a virtual camera type and the brain type are loaded.</summary>
        public static bool Installed
        {
            get
            {
                Probe();
                return _camera != null && _brain != null;
            }
        }

        /// <summary>`CinemachineCamera` (3.x) or `CinemachineVirtualCamera` (2.x); null when not installed.</summary>
        public static Type CameraType
        {
            get
            {
                Probe();
                return _camera;
            }
        }

        public static Type BrainType
        {
            get
            {
                Probe();
                return _brain;
            }
        }

        /// <summary>The base class of every extension component; null when it cannot be found.</summary>
        public static Type ExtensionType
        {
            get
            {
                Probe();
                return _extension;
            }
        }

        /// <summary>True for Cinemachine 3, where body, aim and noise are components on the camera's own GameObject.</summary>
        public static bool IsVersion3 => CameraType != null && CameraType.Namespace == "Unity.Cinemachine";

        /// <summary>The assembly version of the Cinemachine package, or null when it is not installed.</summary>
        public static string Version => CameraType?.Assembly.GetName().Version?.ToString();

        /// <summary>The component type of this short or full name in either namespace; null when there is none.</summary>
        public static Type ResolveComponent(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                foreach (var prefix in Namespaces.Concat(new[] { "UnityEngine.", "" }))
                {
                    var found = assembly.GetType(prefix + name, false);
                    if (found != null && typeof(Component).IsAssignableFrom(found)) return found;
                }
            }
            return null;
        }

        /// <summary>The first CinemachineBrain in the open scenes; null when there is none.</summary>
        public static Component FindBrain() => FindAll(BrainType).FirstOrDefault();

        /// <summary>Every active-in-scene component of this type.</summary>
        public static Component[] FindAll(Type type)
        {
            if (type == null) return new Component[0];
            return TargetResolver.AllObjects(false).Select(go => go.GetComponent(type)).Where(component => component != null).ToArray();
        }

        public static object Get(object target, string property)
        {
            if (target == null) return null;
            var info = target.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.Instance);
            return info?.GetValue(target);
        }

        public static bool Set(object target, string property, object value)
        {
            if (target == null) return false;
            var info = target.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.Instance);
            if (info == null || !info.CanWrite) return false;
            info.SetValue(target, value);
            return true;
        }

        /// <summary>The brain's live camera (its name and the instance id of its GameObject); false when no camera is live.</summary>
        public static bool ActiveCamera(Component brain, out string name, out int? instanceId)
        {
            name = null;
            instanceId = null;
            var active = Get(brain, "ActiveVirtualCamera");
            if (active == null) return false;
            name = Get(active, "Name") as string;
            if (active is Component component) instanceId = ObjectIds.Of(component.gameObject);
            return true;
        }

        /// <summary>The priority as the camera reports it (0 when the priority is switched off).</summary>
        public static int ReadPriority(Component camera)
        {
            using (var serialized = new SerializedObject(camera))
            {
                var settings = serialized.FindProperty("Priority");
                if (settings != null)
                {
                    var enabled = settings.FindPropertyRelative("Enabled");
                    var value = settings.FindPropertyRelative("m_Value");
                    if (enabled != null && !enabled.boolValue) return 0;
                    return value?.intValue ?? 0;
                }
                var plain = serialized.FindProperty("m_Priority");
                if (plain != null) return plain.intValue;
            }
            return Get(camera, "Priority") is int number ? number : 0;
        }

        /// <summary>Sets the priority of a camera of either generation; false when the camera exposes none.</summary>
        public static bool WritePriority(Component camera, int priority)
        {
            using (var serialized = new SerializedObject(camera))
            {
                var settings = serialized.FindProperty("Priority");
                if (settings != null && settings.propertyType == SerializedPropertyType.Generic)
                {
                    var enabled = settings.FindPropertyRelative("Enabled");
                    var value = settings.FindPropertyRelative("m_Value");
                    if (enabled != null) enabled.boolValue = true;
                    if (value != null) value.intValue = priority;
                    serialized.ApplyModifiedProperties();
                    return value != null;
                }
                var plain = serialized.FindProperty("m_Priority") ?? settings;
                if (plain != null && plain.propertyType == SerializedPropertyType.Integer)
                {
                    plain.intValue = priority;
                    serialized.ApplyModifiedProperties();
                    return true;
                }
            }
            return Get(camera, "Priority") is int && Set(camera, "Priority", priority);
        }

        /// <summary>The component filling a pipeline stage (`Body`, `Aim`, `Noise`) of the camera; null when empty.</summary>
        public static Component PipelineComponent(Component camera, string stage)
        {
            if (camera == null) return null;
            var assembly = camera.GetType().Assembly;
            var stageType = assembly.GetType("Unity.Cinemachine.CinemachineCore+Stage") ?? assembly.GetType("Cinemachine.CinemachineCore+Stage");
            if (stageType == null) return null;
            object value;
            try
            {
                value = Enum.Parse(stageType, stage, true);
            }
            catch (ArgumentException)
            {
                return null;
            }
            var method = camera.GetType().GetMethod("GetCinemachineComponent", BindingFlags.Public | BindingFlags.Instance, null, new[] { stageType }, null);
            return method?.Invoke(camera, new[] { value }) as Component;
        }

        /// <summary>Adds a pipeline component: a plain component in Cinemachine 3, a call to the camera's own method in Cinemachine 2.</summary>
        public static Component AddPipelineComponent(Component camera, Type type)
        {
            var existing = camera.gameObject.GetComponent(type);
            if (existing != null) return existing;
            if (IsVersion3) return Undo.AddComponent(camera.gameObject, type);
            var add = camera.GetType().GetMethod("AddCinemachineComponent", BindingFlags.Public | BindingFlags.Instance);
            if (add == null || !add.IsGenericMethodDefinition) return Undo.AddComponent(camera.gameObject, type);
            return add.MakeGenericMethod(type).Invoke(camera, null) as Component;
        }

        /// <summary>Removes a pipeline component the way <see cref="AddPipelineComponent"/> adds it.</summary>
        public static void RemovePipelineComponent(Component camera, Component component)
        {
            if (component == null) return;
            if (!IsVersion3)
            {
                var remove = camera.GetType().GetMethod("DestroyCinemachineComponent", BindingFlags.Public | BindingFlags.Instance);
                if (remove != null && remove.IsGenericMethodDefinition)
                {
                    remove.MakeGenericMethod(component.GetType()).Invoke(camera, null);
                    return;
                }
            }
            Undo.DestroyObjectImmediate(component);
        }

        private static void Probe()
        {
            if (_probed) return;
            _probed = true;
            _camera = First(CameraNames);
            _brain = First(BrainNames);
            _extension = First(ExtensionNames);
        }

        private static Type First(string[] names)
        {
            foreach (var name in names)
            {
                var found = OptionalPackage.Find(name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
