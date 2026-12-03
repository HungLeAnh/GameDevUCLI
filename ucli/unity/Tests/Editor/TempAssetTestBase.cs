using System.IO;
using NUnit.Framework;
using UnityEditor;

namespace Ucli.Tests
{
    /// <summary>A scratch asset folder created per test and deleted afterwards, so tests never touch project assets.</summary>
    public abstract class TempAssetTestBase : SceneTestBase
    {
        protected const string TempFolder = "Assets/__UcliTestTemp__";

        [SetUp]
        public void CreateTempFolder()
        {
            AssetDatabase.DeleteAsset(TempFolder);
            AssetDatabase.CreateFolder("Assets", "__UcliTestTemp__");
        }

        [TearDown]
        public void DeleteTempFolder()
        {
            AssetDatabase.DeleteAsset(TempFolder);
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
