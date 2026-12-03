using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using UnityEditor;
using UnityEngine;

namespace Ucli.Tests
{
    public class UcliMissingToolTests : TempAssetTestBase
    {
        private const string UnknownScriptGuid = "0123456789abcdef0123456789abcdef";
        private const string UnknownAssetGuid = "fedcba9876543210fedcba9876543210";

        private string _brokenPrefabPath;

        [SetUp]
        public void WriteAPrefabWithAMissingScriptAndABrokenReference()
        {
            var sampleScriptGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(Sample)));
            _brokenPrefabPath = WriteTextAsset("Broken.prefab", BrokenPrefabYaml(sampleScriptGuid));
        }

        private static string[] Scan(string scope, string path = null)
        {
            var request = new JObject { ["action"] = "scan", ["scope"] = scope };
            if (path != null) request["path"] = path;
            return ((JObject)UcliMissingOps.Run(request).Data)["items"].Select(i => (string)i).ToArray();
        }

        [Test]
        public void PrefabScanReportsAMissingScriptWithItsPath()
        {
            CollectionAssert.Contains(Scan("prefabs", TempFolder), _brokenPrefabPath + ":/Broken (missing script)");
        }

        [Test]
        public void PrefabScanReportsABrokenObjectReferenceAsComponentDotField()
        {
            CollectionAssert.Contains(Scan("prefabs", TempFolder), _brokenPrefabPath + ":/Broken SampleBehaviour.other");
        }

        [Test]
        public void SceneScanReportsTheSameProblemsOnAnInstantiatedCopy()
        {
            var copy = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(_brokenPrefabPath));
            try
            {
                var lines = Scan("scene");
                CollectionAssert.Contains(lines, "/Broken (missing script)");
                CollectionAssert.Contains(lines, "/Broken SampleBehaviour.other");
            }
            finally { Object.DestroyImmediate(copy); }
        }

        [Test]
        public void ACleanHierarchyReportsNothing()
        {
            CollectionAssert.IsEmpty(Scan("scene").Where(line => line.StartsWith("/UcliTestRoot")));
        }

        [Test]
        public void AnUnsetReferenceIsNotReportedBecauseItWasNeverAssigned()
        {
            Sample.other = null;

            CollectionAssert.IsEmpty(Scan("scene").Where(line => line.StartsWith("/UcliTestRoot")));
        }

        [Test]
        public void PrefabScopeNeedsAFolder()
        {
            var response = UcliMissingOps.Run(new JObject { ["scope"] = "prefabs" });

            StringAssert.Contains("path is required", response.Error);
        }

        private static string BrokenPrefabYaml(string sampleScriptGuid) => $@"%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!1 &100
GameObject:
  m_ObjectHideFlags: 0
  serializedVersion: 6
  m_Component:
  - component: {{fileID: 200}}
  - component: {{fileID: 300}}
  - component: {{fileID: 400}}
  m_Layer: 0
  m_Name: Broken
  m_TagString: Untagged
  m_IsActive: 1
--- !u!4 &200
Transform:
  m_ObjectHideFlags: 0
  m_GameObject: {{fileID: 100}}
  m_LocalRotation: {{x: 0, y: 0, z: 0, w: 1}}
  m_LocalPosition: {{x: 0, y: 0, z: 0}}
  m_LocalScale: {{x: 1, y: 1, z: 1}}
  m_Children: []
  m_Father: {{fileID: 0}}
--- !u!114 &300
MonoBehaviour:
  m_ObjectHideFlags: 0
  m_GameObject: {{fileID: 100}}
  m_Enabled: 1
  m_EditorHideFlags: 0
  m_Script: {{fileID: 11500000, guid: {UnknownScriptGuid}, type: 3}}
  m_Name:
  m_EditorClassIdentifier:
--- !u!114 &400
MonoBehaviour:
  m_ObjectHideFlags: 0
  m_GameObject: {{fileID: 100}}
  m_Enabled: 1
  m_EditorHideFlags: 0
  m_Script: {{fileID: 11500000, guid: {sampleScriptGuid}, type: 3}}
  m_Name:
  m_EditorClassIdentifier:
  other: {{fileID: 11400000, guid: {UnknownAssetGuid}, type: 2}}
";
    }
}
