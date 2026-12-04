using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Ucli.Editor.Bridge
{
    /// <summary>
    /// The per-user switch (EditorPrefs, so it follows the user, not the project): the bridge is on unless this user
    /// turned it off in Preferences › ucli. Turning it off stops the listener and removes the discovery file at once.
    /// </summary>
    internal static class BridgeSettings
    {
        public const string EnabledKey = "Ucli.Bridge.Enabled";
        private const string SettingsPath = "Preferences/ucli";

        public static bool IsEnabled
        {
            get => EditorPrefs.GetBool(EnabledKey, true);
            set => EditorPrefs.SetBool(EnabledKey, value);
        }

        [SettingsProvider]
        private static SettingsProvider CreateProvider() =>
            new SettingsProvider(SettingsPath, SettingsScope.User)
            {
                label = "ucli",
                guiHandler = _ => DrawEnabledToggle(),
                keywords = new HashSet<string> { "ucli", "bridge" },
            };

        private static void DrawEnabledToggle()
        {
            var isEnabled = EditorGUILayout.Toggle(
                new GUIContent("Editor bridge", "Lets the ucli command line drive this Editor (127.0.0.1 only, token-protected)."),
                IsEnabled);
            if (isEnabled == IsEnabled) return;
            IsEnabled = isEnabled;
            BridgeHost.ApplySettings();
        }
    }
}
