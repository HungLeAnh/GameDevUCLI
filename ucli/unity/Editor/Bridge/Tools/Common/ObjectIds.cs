using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The instance id of a Unity object as the clients' JSON carries it: an int. From Unity 6000.5 an object's id is a
    /// 64-bit EntityId whose int conversions are obsolete-as-error (and throw at runtime on 6000.6); there the int is
    /// the low 32 bits of the EntityId's raw value, the same number MCP for Unity sends.
    /// </summary>
    internal static class ObjectIds
    {
#if UNITY_6000_5_OR_NEWER
        public static int Of(Object target) => unchecked((int)EntityId.ToULong(target.GetEntityId()));

        private static Object Lookup(int instanceId) =>
            UnityEditor.EditorUtility.EntityIdToObject(EntityId.FromULong(unchecked((uint)instanceId)));
#else
#pragma warning disable CS0618 // GetInstanceID / InstanceIDToObject are obsolete, not yet errors, before Unity 6000.5
        public static int Of(Object target) => target.GetInstanceID();

        private static Object Lookup(int instanceId) => UnityEditor.EditorUtility.InstanceIDToObject(instanceId);
#pragma warning restore CS0618
#endif

        /// <summary>
        /// The object with this instance id, or null. Asks Unity first; when that finds nothing it scans the loaded
        /// GameObjects, so an id read from a reply resolves even where Unity's own lookup is deprecated or restricted.
        /// </summary>
        public static Object Resolve(int instanceId)
        {
            var found = Lookup(instanceId);
            if (found != null) return found;
            foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (Of(go) == instanceId) return go;
            }
            return null;
        }
    }
}
