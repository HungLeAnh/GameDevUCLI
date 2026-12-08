using System;
using System.Reflection;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Physics settings whose API changes between Unity versions (`autoSyncTransforms` is obsolete in newer Unity,
    /// Physics2D's iteration counts move to low-level settings): they are read and written by name, so the package
    /// compiles on 2022.3 and on 6000.x without obsolete-API warnings and survives a removal.
    /// </summary>
    internal static class PhysicsCompat
    {
        public static readonly Type Physics3D = typeof(Physics);
        public static readonly Type Physics2DType = typeof(Physics2D);

        public static object Read(Type type, string name)
        {
            var property = Find(type, name);
            if (property == null || !property.CanRead) return null;
            try
            {
                return property.GetValue(null);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>False when this Unity version has no such writable static property.</summary>
        public static bool TryWrite(Type type, string name, object value)
        {
            var property = Find(type, name);
            if (property == null || !property.CanWrite) return false;
            try
            {
                property.SetValue(null, Convert.ChangeType(value, property.PropertyType));
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool? ReadBool(Type type, string name) => Read(type, name) as bool?;

        public static int? ReadInt(Type type, string name) => Read(type, name) as int?;

        private static PropertyInfo Find(Type type, string name) =>
            type.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
    }
}
