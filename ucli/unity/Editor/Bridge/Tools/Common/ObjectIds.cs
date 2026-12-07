using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The instance id of a Unity object as the clients' JSON carries it.</summary>
    internal static class ObjectIds
    {
#pragma warning disable CS0618 // Object.GetInstanceID is obsolete in the newest Unity versions; it still returns the id the clients use
        public static int Of(Object target) => target.GetInstanceID();

        /// <summary>
        /// The object with this instance id, or null. Asks Unity first; when that finds nothing it scans the loaded
        /// GameObjects, so an id read from a reply resolves even where Unity's own lookup is deprecated or restricted.
        /// </summary>
        public static Object Resolve(int instanceId)
        {
            var found = UnityEditor.EditorUtility.InstanceIDToObject(instanceId);
            if (found != null) return found;
            foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (go.GetInstanceID() == instanceId) return go;
            }
            return null;
        }
#pragma warning restore CS0618
    }
}
