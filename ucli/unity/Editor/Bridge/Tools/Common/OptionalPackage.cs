using System;
using System.Linq;
using UnityEditor.PackageManager;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Optional Unity packages (ProBuilder, Cinemachine, URP, ...) are reached by reflection through this one helper, so
    /// none of them becomes a dependency of ucli (plan decision 14).
    /// </summary>
    internal static class OptionalPackage
    {
        /// <summary>The loaded type with this full name; null when the package (or its assembly) is not in the project.</summary>
        /// <param name="assembly">Optional assembly name to narrow the search.</param>
        public static Type Find(string fullName, string assembly = null)
        {
            foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly != null && loaded.GetName().Name != assembly) continue;
                var type = loaded.GetType(fullName, false);
                if (type != null) return type;
            }
            return null;
        }

        /// <summary>True when a package with this id (e.g. `com.unity.cinemachine`) is installed in the project.</summary>
        public static bool IsInstalled(string packageId) =>
            PackageInfo.GetAllRegisteredPackages().Any(package => package.name == packageId);
    }
}
