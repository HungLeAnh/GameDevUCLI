using System;
using System.Collections.Generic;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// For a handler that changes a project setting only for a moment (and puts it back): the settings assets that were
    /// clean when the scope began are marked clean again when it ends, so the next save does not re-serialise them.
    /// A settings asset that was already dirty is left as it was.
    /// </summary>
    internal sealed class SettingsAssetGuard : IDisposable
    {
        public const string DynamicsManager = "ProjectSettings/DynamicsManager.asset";
        public const string Physics2DSettings = "ProjectSettings/Physics2DSettings.asset";

        private readonly List<UnityEngine.Object> _wereClean = new List<UnityEngine.Object>();

        public SettingsAssetGuard(params string[] settingsPaths)
        {
            foreach (var path in settingsPaths)
            {
                var assets = AssetDatabase.LoadAllAssetsAtPath(path);
                var settings = assets != null && assets.Length > 0 ? assets[0] : null;
                if (settings != null && !EditorUtility.IsDirty(settings)) _wereClean.Add(settings);
            }
        }

        public void Dispose()
        {
            foreach (var settings in _wereClean)
            {
                if (settings != null) EditorUtility.ClearDirty(settings);
            }
        }
    }
}
