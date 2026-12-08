using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;

namespace Ucli.Tests
{
    /// <summary>
    /// A scratch asset folder created per test and deleted afterwards, so tests never touch project assets. It sits inside
    /// `Assets/__ucli_live`, the area the repo guard and TestRunGuard treat as ucli's own; the area's folder goes too when
    /// the test leaves it empty. Creating a PanelSettings asset makes Unity add `Assets/UI Toolkit` (the default runtime
    /// theme); when it was not there before the test, it is removed afterwards.
    /// </summary>
    public abstract class TempAssetTestBase : SceneTestBase
    {
        private const string ScratchRoot = "Assets/__ucli_live";
        protected const string TempFolder = ScratchRoot + "/__UcliTestTemp__";
        private const string UiToolkitFolder = "Assets/UI Toolkit";

        private bool _uiToolkitFolderExisted;

        [SetUp]
        public void CreateTempFolder()
        {
            _uiToolkitFolderExisted = AssetDatabase.IsValidFolder(UiToolkitFolder);
            AssetDatabase.DeleteAsset(TempFolder);
            if (!AssetDatabase.IsValidFolder(ScratchRoot)) AssetDatabase.CreateFolder("Assets", "__ucli_live");
            AssetDatabase.CreateFolder(ScratchRoot, "__UcliTestTemp__");
        }

        [TearDown]
        public void DeleteTempFolder()
        {
            AssetDatabase.DeleteAsset(TempFolder);
            if (!_uiToolkitFolderExisted && AssetDatabase.IsValidFolder(UiToolkitFolder)) AssetDatabase.DeleteAsset(UiToolkitFolder);
            if (AssetDatabase.IsValidFolder(ScratchRoot) && !Directory.EnumerateFileSystemEntries(ScratchRoot).Any(e => !e.EndsWith(".meta")))
            {
                AssetDatabase.DeleteAsset(ScratchRoot);
            }
        }

        protected static string WriteTextAsset(string fileName, string contents)
        {
            var path = $"{TempFolder}/{fileName}";
            File.WriteAllText(path, contents);
            AssetDatabase.ImportAsset(path);
            return path;
        }
    }
}
