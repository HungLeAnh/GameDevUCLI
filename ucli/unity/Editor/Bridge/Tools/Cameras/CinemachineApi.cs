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
        private static readonly string[] ComponentBaseNames = { "Unity.Cinemachine.CinemachineComponentBase", "Cinemachine.CinemachineComponentBase" };
        private static readonly string[] Namespaces = { "Unity.Cinemachine.", "Cinemachine." };

        private static bool _probed;
        private static Type _camera;
        private static Type _brain;
        private static Type _extension;
        private static Type _componentBase;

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

        /// <summary>The version of the Cinemachine package (the assembly version is 0.0.0.0), or null when it is not installed.</summary>
        public static string Version
        {
            get
            {
                var type = CameraType;
                return type == null ? null : UnityEditor.PackageManager.PackageInfo.FindForAssembly(type.Assembly)?.version;
            }
        }

        /// <summary>The base class of the body, aim and noise components; null when it cannot be found.</summary>
        public static Type ComponentBaseType
        {
            get
            {
                Probe();
                return _componentBase;
            }
        }

        /// <summary>True when <paramref name="type"/> is a strict subclass of the pipeline base class (what `AddCinemachineComponent&lt;T&gt;` accepts).</summary>
        public static bool IsPipelineComponentType(Type type, Type baseType) => type != null && baseType != null && type != baseType && baseType.IsAssignableFrom(type);

        /// <summary>
        /// Cinemachine 2's `CinemachineBrain.IsLive(ICinemachineCamera, bool)`, looked up by its exact parameter types; null when the
        /// brain has no such overload (Cinemachine 3 has an `IsLive` property on the camera instead).
        /// </summary>
        public static MethodInfo SelectIsLiveMethod(Type brainType)
        {
            if (brainType == null) return null;
            foreach (var method in brainType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (method.Name != "IsLive") continue;
                var parameters = method.GetParameters();
                if (parameters.Length == 2 && parameters[0].ParameterType.Name == "ICinemachineCamera" && parameters[1].ParameterType == typeof(bool))
                {
                    return method;
                }
            }
            return null;
        }

        /// <summary>Calls the method <see cref="SelectIsLiveMethod"/> picked with (camera, false); false when the call throws.</summary>
        public static bool InvokeIsLive(MethodInfo method, object brain, object camera)
        {
            if (method == null || brain == null || camera == null) return false;
            try
            {
                return method.Invoke(brain, new[] { camera, false }) is bool live && live;
            }
            catch (TargetInvocationException)
            {
                return false;
            }
        }

        /// <summary>Whether the camera is live: the `IsLive` property in Cinemachine 3, the brain's `IsLive(vcam, false)` in Cinemachine 2.</summary>
        public static bool IsLive(Component camera)
        {
            if (camera == null) return false;
            var property = camera.GetType().GetProperty("IsLive", BindingFlags.Public | BindingFlags.Instance);
            if (property != null) return property.GetValue(camera) is bool live && live;
            var brain = FindBrain();
            var method = SelectIsLiveMethod(BrainType);
            if (brain != null && method != null) return InvokeIsLive(method, brain, camera);
            // Fallback: CinemachineCore.Instance.IsLive(vcam).
            var core = BrainType?.Assembly.GetType("Cinemachine.CinemachineCore");
            var instance = core?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            var fallback = core?.GetMethod("IsLive", BindingFlags.Public | BindingFlags.Instance);
            if (instance == null || fallback == null || fallback.GetParameters().Length < 1) return false;
            try
            {
                var args = fallback.GetParameters().Length == 1 ? new[] { camera } : new object[] { camera, false };
                return fallback.Invoke(instance, args) is bool live && live;
            }
            catch (TargetInvocationException)
            {
                return false;
            }
        }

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

        /// <summary>
        /// Adds a pipeline component: a plain component in Cinemachine 3, a call to the camera's own method in Cinemachine 2.
        /// Returns null when Cinemachine did not add one (for example on a prefab asset) or when the type is not a pipeline component.
        /// In Cinemachine 2 the pipeline lives on a hidden child object named "cm": `GetComponent` on the camera misses it, so
        /// lookups go through `GetCinemachineComponent(Stage)`, and adding a second component of one stage replaces the first.
        /// Undo.RecordObject on the camera does not cover edits to that hidden child.
        /// </summary>
        public static Component AddPipelineComponent(Component camera, Type type)
        {
            if (!IsVersion3 && !IsPipelineComponentType(type, ComponentBaseType)) return null;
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
            _componentBase = First(ComponentBaseNames);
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
