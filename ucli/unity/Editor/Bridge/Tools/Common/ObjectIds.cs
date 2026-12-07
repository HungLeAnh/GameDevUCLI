using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The instance id of a Unity object as the clients' JSON carries it.</summary>
    internal static class ObjectIds
    {
#pragma warning disable CS0618 // Object.GetInstanceID is obsolete in the newest Unity versions; it still returns the id the clients use
        public static int Of(Object target) => target.GetInstanceID();
#pragma warning restore CS0618
    }
}
