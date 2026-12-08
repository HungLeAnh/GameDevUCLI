using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    /// <summary>
    /// ProBuilder is optional: every pb command goes through the one reflection gateway, which answers
    /// `pb needs com.unity.probuilder` when the package is missing and names any member a ProBuilder version lacks.
    /// </summary>
    public class ProBuilderApiTests
    {
        private const string MeshTypeName = "UnityEngine.ProBuilder.ProBuilderMesh";

        private static readonly Func<string, string, Type> NoProBuilder = (name, assembly) => null;

        // A "ProBuilder" with only its mesh type, played by MeshFilter: every other member is missing.
        private static readonly Func<string, string, Type> MeshTypeOnly = (name, assembly) => name == MeshTypeName ? typeof(MeshFilter) : null;

        private GameObject _created;

        [TearDown]
        public void DestroyCreated()
        {
            if (_created != null) UnityEngine.Object.DestroyImmediate(_created);
        }

        private static BridgeToolEntry[] PbEntries()
        {
            var table = new BridgeToolTable();
            ProBuilderTools.Register(table);
            return table.Entries.ToArray();
        }

        [Test]
        public void TheMessageNamesTheGroupAndThePackage()
        {
            Assert.AreEqual("pb needs com.unity.probuilder", ProBuilderApi.NotInstalled);
        }

        [Test]
        public void WithoutTheMeshTypeThereIsNoApi()
        {
            Assert.IsNull(ProBuilderApi.Load(NoProBuilder));
        }

        [Test]
        public void ProBuilderToolsRegisterThe35PbWireTypesOnly()
        {
            var entries = PbEntries();

            Assert.AreEqual(35, entries.Length);
            Assert.IsTrue(entries.All(e => e.WireType.StartsWith("pb.")), string.Join(", ", entries.Select(e => e.WireType)));
            Assert.IsTrue(entries.All(e => !e.Pending));
        }

        [Test]
        public void EveryPbCommandSaysItNeedsTheProBuilderPackageWhenItIsMissing()
        {
            using (ProBuilderApi.UseFinder(NoProBuilder))
            {
                foreach (var entry in PbEntries())
                {
                    var result = entry.Handler(new JObject { ["target"] = "Anything", ["properties"] = new JObject { ["shapeType"] = "Cube" } });

                    Assert.IsFalse(result.IsSuccess, entry.WireType);
                    Assert.AreEqual(ProBuilderApi.NotInstalled, result.Error, entry.WireType);
                }
            }
        }

        [Test]
        public void TheFinderSeamRestoresTheRealProBuilderWhenDisposed()
        {
            var installed = ProBuilderApi.Current != null;
            using (ProBuilderApi.UseFinder(NoProBuilder)) Assert.IsNull(ProBuilderApi.Current);

            Assert.AreEqual(installed, ProBuilderApi.Current != null);
        }

        [Test]
        public void TheApiIsThereExactlyWhenThePackageIsInstalled()
        {
            Assert.AreEqual(PackageInstalled(), ProBuilderApi.Current != null);
        }

        [Test]
        public void WithProBuilderInstalledEveryMemberTheOpsUseResolves()
        {
            Assume.That(ProBuilderApi.Current, Is.Not.Null, "com.unity.probuilder is not installed in this project");

            CollectionAssert.IsEmpty(ProBuilderApi.Current.MissingMembers);
        }

        [Test]
        public void AnApiMissingMembersListsThem()
        {
            var api = ProBuilderApi.Load(MeshTypeOnly);

            Assert.IsNotNull(api);
            CollectionAssert.Contains(api.MissingMembers, "UnityEngine.ProBuilder.Face");
            CollectionAssert.Contains(api.MissingMembers, "ExtrudeElements.Extrude(faces)");
            CollectionAssert.Contains(api.MissingMembers, "ProBuilderMesh.faceCount");
        }

        [Test]
        public void AnOpNeedingAMissingMemberFailsNamingIt()
        {
            _created = new GameObject("UcliPbFake", typeof(MeshFilter));
            using (ProBuilderApi.UseFinder(MeshTypeOnly))
            {
                var result = ProBuilderMeshOps.Info(new JObject { ["target"] = "UcliPbFake" });

                Assert.IsFalse(result.IsSuccess);
                StringAssert.StartsWith("ProBuilder ProBuilderMesh.", result.Error);
                StringAssert.Contains("not found", result.Error);
            }
        }

        [Test]
        public void ATargetThatDoesNotExistIsNotFound()
        {
            using (ProBuilderApi.UseFinder(MeshTypeOnly))
            {
                var result = ProBuilderMeshOps.Info(new JObject { ["target"] = "NoSuchObject_UcliPb" });

                Assert.AreEqual("Target GameObject not found.", result.Error);
            }
        }

        [Test]
        public void ATargetWithoutAProBuilderMeshSaysSo()
        {
            _created = new GameObject("UcliPbPlain");
            using (ProBuilderApi.UseFinder(MeshTypeOnly))
            {
                var result = ProBuilderFaceOps.ExtrudeFaces(new JObject { ["target"] = "UcliPbPlain" });

                Assert.AreEqual("GameObject 'UcliPbPlain' does not have a ProBuilderMesh component.", result.Error);
            }
        }

        private static bool PackageInstalled() => OptionalPackage.IsInstalled(ProBuilderApi.PackageId);
    }
}
