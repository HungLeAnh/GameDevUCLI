using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;
using UnityEngine;

namespace Ucli.Tests
{
    public class ReflectSample : MonoBehaviour
    {
        public const int Limit = 7;
        public int health;
        public string Title { get; private set; }
        public static float Gravity { get; set; }
        public event Action Died;
        public void Die() => Died?.Invoke();

        public void Heal(int amount, bool full = false) { }
        public void Heal(float fraction) { }
        [Obsolete("use Heal")] public void Mend() { }
    }

    public class ReflectTypeOpsTests
    {
        private static JObject Params(string className, string member = null)
        {
            var parameters = new JObject { ["class_name"] = className };
            if (member != null) parameters["member_name"] = member;
            return parameters;
        }

        private static JObject Data(UcliToolResult result)
        {
            Assert.IsTrue(result.IsSuccess, result.Error);
            return (JObject)result.Data;
        }

        private static string[] Strings(JToken array) => ((JArray)array).Select(t => (string)t).ToArray();

        // ---- search ----------------------------------------------------------------------------

        [Test]
        public void SearchRanksAnExactNameBeforeNamesThatStartWithTheQuery()
        {
            var data = Data(ReflectTypeOps.Search(new JObject { ["query"] = "Rigidbody", ["scope"] = "unity" }));

            Assert.AreEqual("UnityEngine.Rigidbody", (string)data["results"][0]["full_name"]);
            Assert.AreEqual(((JArray)data["results"]).Count, (int)data["count"]);
            Assert.IsFalse((bool)data["truncated"]);
            CollectionAssert.AreEquivalent(
                new[] { "name", "full_name", "namespace", "assembly", "is_class", "is_enum", "is_interface", "is_struct" },
                ((JObject)data["results"][0]).Properties().Select(p => p.Name));
        }

        [Test]
        public void SearchDefaultsToTheUnityScopeAndLimitsToTwentyFiveHits()
        {
            var data = Data(ReflectTypeOps.Search(new JObject { ["query"] = "e" }));

            Assert.AreEqual("unity", (string)data["scope"]);
            Assert.AreEqual(25, (int)data["count"]);
            Assert.IsTrue((bool)data["truncated"]);
        }

        [Test]
        public void SearchAllScopeFindsATestAssemblyTypeButTheUnityScopeDoesNot()
        {
            var inProject = Data(ReflectTypeOps.Search(new JObject { ["query"] = "ReflectSample", ["scope"] = "all" }));
            var inUnity = Data(ReflectTypeOps.Search(new JObject { ["query"] = "ReflectSample", ["scope"] = "unity" }));

            Assert.AreEqual("Ucli.Tests.ReflectSample", (string)inProject["results"][0]["full_name"]);
            Assert.AreEqual(0, (int)inUnity["count"]);
        }

        [Test]
        public void SearchRefusesAnUnknownScopeAndNamesAMissingQuery()
        {
            StringAssert.Contains("Invalid scope: 'nope'", ReflectTypeOps.Search(new JObject { ["query"] = "x", ["scope"] = "nope" }).Error);
            StringAssert.Contains("'query'", ReflectTypeOps.Search(new JObject()).Error);
        }

        // ---- get-type ----------------------------------------------------------------------------

        [Test]
        public void GetTypeListsTheDeclaredMembersWithoutAccessorsAndMarksObsoleteOnes()
        {
            var data = Data(ReflectTypeOps.GetType(Params("Ucli.Tests.ReflectSample")));

            Assert.IsTrue((bool)data["found"]);
            Assert.AreEqual("ReflectSample", (string)data["name"]);
            Assert.AreEqual("MonoBehaviour", (string)data["base_class"]);
            CollectionAssert.AreEqual(new[] { "Die", "Heal", "Mend" }, Strings(data["members"]["methods"]));
            CollectionAssert.AreEqual(new[] { "Gravity", "Title" }, Strings(data["members"]["properties"]));
            CollectionAssert.AreEqual(new[] { "health", "Limit" }, Strings(data["members"]["fields"]));
            CollectionAssert.AreEqual(new[] { "Died" }, Strings(data["members"]["events"]));
            CollectionAssert.AreEqual(new[] { "Mend" }, Strings(data["obsolete_members"]));
            Assert.IsFalse((bool)data["is_static"]);
        }

        [Test]
        public void GetTypeAnswersWithTheKeysOfAFoundType()
        {
            var data = Data(ReflectTypeOps.GetType(Params("UnityEngine.Transform")));

            CollectionAssert.AreEqual(
                new[]
                {
                    "found", "name", "full_name", "namespace", "assembly", "base_class", "interfaces", "is_abstract", "is_sealed",
                    "is_static", "is_enum", "is_interface", "members", "extension_methods", "obsolete_members",
                },
                data.Properties().Select(p => p.Name));
            Assert.AreEqual("UnityEngine.CoreModule", (string)data["assembly"]);
        }

        [Test]
        public void GetTypeOfAnUnknownNameIsFoundFalseWithTheQuery()
        {
            var data = Data(ReflectTypeOps.GetType(Params("No.Such.Type")));

            Assert.IsFalse((bool)data["found"]);
            Assert.AreEqual("No.Such.Type", (string)data["query"]);
        }

        [Test]
        public void GetTypeOfAShortNameThatTwoTypesShareListsBothInsteadOfPickingOne()
        {
            var data = Data(ReflectTypeOps.GetType(Params("Twin")));

            Assert.IsTrue((bool)data["ambiguous"]);
            CollectionAssert.AreEqual(new[] { "Ucli.Tests.AmbiguityA.Twin", "Ucli.Tests.AmbiguityB.Twin" }, Strings(data["matches"]));
        }

        [Test]
        public void GetTypeResolvesAGenericWrittenWithTypeArguments()
        {
            var data = Data(ReflectTypeOps.GetType(Params("System.Collections.Generic.List<T>")));

            Assert.IsTrue((bool)data["found"]);
            Assert.IsTrue((bool)data["is_generic_type_definition"]);
        }

        [Test]
        public void GetTypeNamesAMissingClassName()
        {
            StringAssert.Contains("'class_name'", ReflectTypeOps.GetType(new JObject()).Error);
        }

        // ---- get-member --------------------------------------------------------------------------

        [Test]
        public void GetMemberOfAPropertyDescribesItsAccessAndLeavesDeclaringTypeNull()
        {
            var data = Data(ReflectTypeOps.GetMember(Params("UnityEngine.Transform", "position")));

            Assert.AreEqual("property", (string)data["member_type"]);
            Assert.AreEqual("Vector3", (string)data["property_type"]);
            Assert.IsTrue((bool)data["can_read"]);
            Assert.IsTrue((bool)data["can_write"]);
            Assert.IsFalse((bool)data["is_static"]);
            Assert.IsFalse((bool)data["is_obsolete"]);
            Assert.AreEqual(JTokenType.Null, data["declaring_type"].Type);
        }

        [Test]
        public void GetMemberOfAnInheritedMemberNamesTheDeclaringType()
        {
            var data = Data(ReflectTypeOps.GetMember(Params("Ucli.Tests.ReflectSample", "name")));

            Assert.AreEqual("Object", (string)data["declaring_type"]);
        }

        [Test]
        public void GetMemberOfAMethodListsEveryOverloadWithItsParameters()
        {
            var data = Data(ReflectTypeOps.GetMember(Params("Ucli.Tests.ReflectSample", "Heal")));

            Assert.AreEqual("method", (string)data["member_type"]);
            Assert.AreEqual(2, (int)data["overload_count"]);
            var signatures = ((JArray)data["overloads"]).Select(o => (string)o["signature"]).OrderBy(s => s).ToArray();
            CollectionAssert.AreEqual(new[] { "void Heal(float fraction)", "void Heal(int amount, bool full)" }, signatures);
            var withDefault = ((JArray)data["overloads"]).First(o => ((JArray)o["parameters"]).Count == 2);
            Assert.IsTrue((bool)withDefault["parameters"][1]["has_default"]);
            Assert.AreEqual("false", (string)withDefault["parameters"][1]["default_value"]);
        }

        [Test]
        public void GetMemberOfAFieldAConstantAndAnEventSaysWhichOneItIs()
        {
            var field = Data(ReflectTypeOps.GetMember(Params("Ucli.Tests.ReflectSample", "health")));
            var constant = Data(ReflectTypeOps.GetMember(Params("Ucli.Tests.ReflectSample", "Limit")));
            var evt = Data(ReflectTypeOps.GetMember(Params("Ucli.Tests.ReflectSample", "Died")));

            Assert.AreEqual("field", (string)field["member_type"]);
            Assert.AreEqual("int", (string)field["field_type"]);
            Assert.IsFalse((bool)field["is_constant"]);
            Assert.IsTrue((bool)constant["is_constant"]);
            Assert.AreEqual(7, (int)constant["constant_value"]);
            Assert.AreEqual("event", (string)evt["member_type"]);
            Assert.AreEqual("Action", (string)evt["event_handler_type"]);
        }

        [Test]
        public void GetMemberOfAMemberThatDoesNotExistIsFoundFalse()
        {
            var data = Data(ReflectTypeOps.GetMember(Params("UnityEngine.Transform", "noSuchMember")));

            Assert.IsFalse((bool)data["found"]);
            Assert.AreEqual("Transform", (string)data["type_name"]);
            Assert.AreEqual("noSuchMember", (string)data["member_name"]);
        }

        [Test]
        public void GetMemberNamesWhichParamIsMissing()
        {
            StringAssert.Contains("'class_name'", ReflectTypeOps.GetMember(new JObject { ["member_name"] = "x" }).Error);
            StringAssert.Contains("'member_name'", ReflectTypeOps.GetMember(new JObject { ["class_name"] = "UnityEngine.Transform" }).Error);
        }
    }
}
