using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor
{
    /// <summary>Finds missing scripts and broken object references under a GameObject hierarchy.</summary>
    public static class UcliMissingScanner
    {
        public const string MissingScriptLabel = "(missing script)";
        private const string OptionalAttributeName = "OptionalAttribute";
        private const BindingFlags AnyInstanceField = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>Lines `/path Comp.field` (or `/path (missing script)`) for the object and all its descendants.</summary>
        public static void Scan(GameObject root, string prefix, List<string> lines)
        {
            foreach (var transform in root.GetComponentsInChildren<Transform>(true))
            {
                var path = prefix + UcliPath.PathOf(transform);
                foreach (var component in transform.GetComponents<Component>())
                {
                    if (component == null) lines.Add($"{path} {MissingScriptLabel}");
                    else ScanComponent(component, path, lines);
                }
            }
        }

        private static void ScanComponent(Component component, string path, List<string> lines)
        {
            using (var serialized = new SerializedObject(component))
            {
                var property = serialized.GetIterator();
                while (property.NextVisible(true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference || !IsBroken(property)) continue;
                    if (IsOptional(component.GetType(), property.propertyPath)) continue;
                    lines.Add($"{path} {component.GetType().Name}.{property.propertyPath}");
                }
            }
        }

        private static bool IsBroken(SerializedProperty property)
        {
#if UNITY_6000_5_OR_NEWER
            return property.objectReferenceValue == null && EntityId.ToULong(property.objectReferenceEntityIdValue) != 0UL;
#else
            return property.objectReferenceValue == null && property.objectReferenceInstanceIDValue != 0;
#endif
        }

        private static bool IsOptional(System.Type type, string propertyPath)
        {
            var topLevelName = propertyPath.Split('.', '[')[0];
            var field = type.GetField(topLevelName, AnyInstanceField);
            return field != null && field.GetCustomAttributes(true).Any(a => a.GetType().Name == OptionalAttributeName);
        }
    }
}
