using System.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>The script template, the delimiter check and the compiler `script validate` asks.</summary>
    public class ScriptHelpersTests
    {
        // ---- template (the dailycooking golden `script read` shows this text) ----

        [Test]
        public void TheDefaultTemplateIsTheTextOfTheGolden()
        {
            const string golden = "using UnityEngine;\nusing System.Collections;\n\npublic class UcliGoldenScript\n{\n\n    // Use this for initialization\n    void Start() {\n\n    }\n\n    // Update is called once per frame\n    void Update() {\n\n    }\n\n}\n";

            Assert.AreEqual(golden, ScriptTemplate.Default("UcliGoldenScript", null, null));
        }

        [Test]
        public void TheTemplateFollowsTheScriptType()
        {
            StringAssert.Contains("public class A : MonoBehaviour", ScriptTemplate.Default("A", "monobehaviour", null));
            StringAssert.Contains("public class B : ScriptableObject", ScriptTemplate.Default("B", "ScriptableObject", null));
            StringAssert.DoesNotContain("void Start", ScriptTemplate.Default("B", "ScriptableObject", null));
            var editor = ScriptTemplate.Default("C", "Editor", null);
            StringAssert.Contains("using UnityEditor;", editor);
            StringAssert.Contains("public class C : Editor", editor);
            StringAssert.Contains("public class D : EditorWindow", ScriptTemplate.Default("D", "EditorWindow", null));
        }

        [Test]
        public void TheTemplateIndentsTheClassInsideANamespace()
        {
            var text = ScriptTemplate.Default("E", "MonoBehaviour", "My.Space");

            StringAssert.Contains("namespace My.Space\n{\n    public class E : MonoBehaviour\n    {\n", text);
            StringAssert.Contains("        void Start() {", text);
            Assert.IsTrue(text.EndsWith("    }\n}\n"));
            Assert.IsTrue(CSharpDelimiters.IsBalanced(text, out _, out _));
        }

        // ---- delimiters ----

        [TestCase("class A { void M() { var x = new int[] { (1 + 2) }; } }")]
        [TestCase("class A { string s = \"}\"; char c = '{'; }")]
        [TestCase("class A { string s = @\"a } \"\" }\"; }")]
        [TestCase("class A { string s = $\"{x} }\"; }")]
        [TestCase("class A { /* } */ // }\n }")]
        [TestCase("class A { string s = \"\"\"raw } \"\"\"; }")]
        [TestCase("class A { char c = '\\''; char d = '}'; }")]
        public void DelimitersInsideStringsCharactersAndCommentsAreNotCounted(string source)
        {
            Assert.IsTrue(CSharpDelimiters.IsBalanced(source, out _, out _), source);
        }

        [Test]
        public void AnOpenerLeftOpenIsReportedAtTheEndWithTheCloserThatWasDue()
        {
            Assert.IsFalse(CSharpDelimiters.IsBalanced("class A {\n  void M() {\n }\n", out var line, out var expected));

            Assert.AreEqual(4, line);
            Assert.AreEqual('}', expected);
        }

        [Test]
        public void ACloserThatClosesTheWrongOpenerIsReportedWhereItIs()
        {
            Assert.IsFalse(CSharpDelimiters.IsBalanced("class A {\n  int[] x = (1];\n}", out var line, out var expected));

            Assert.AreEqual(2, line);
            Assert.AreEqual(')', expected);
        }

        [Test]
        public void AStrayCloserHasNoOpener()
        {
            Assert.IsFalse(CSharpDelimiters.IsBalanced("}", out var line, out var expected));

            Assert.AreEqual(1, line);
            Assert.AreEqual('\0', expected);
        }

        // ---- validator ----

        [Test]
        public void TheValidatorAsksTheCompilerOnlyAboveLevelBasicAndOnlyForBalancedSource()
        {
            var asked = 0;
            var validator = new ScriptValidator(source =>
            {
                asked++;
                return new ScriptDiagnostic[0];
            });

            validator.Validate("class A { }", "basic");
            validator.Validate("class A { ", "standard");
            validator.Validate("", "standard");
            Assert.AreEqual(0, asked);
            validator.Validate("class A { }", "standard");
            validator.Validate("class A { }", null);
            validator.Validate("class A { }", "nonsense");
            validator.Validate("class A { }", "STRICT");
            Assert.AreEqual(4, asked);
        }

        [Test]
        public void LevelOfReadsNamesCaseInsensitivelyAndDefaultsToStandard()
        {
            Assert.AreEqual("basic", ScriptValidator.LevelOf(" Basic "));
            Assert.AreEqual("strict", ScriptValidator.LevelOf("strict"));
            Assert.AreEqual("standard", ScriptValidator.LevelOf(null));
            Assert.AreEqual("standard", ScriptValidator.LevelOf("loud"));
        }

        // ---- the CodeDom compiler ----

        [Test]
        public void TheCompilerAcceptsAScriptThatCompilesAndReportsOneThatDoesNotWithItsLine()
        {
            CollectionAssert.IsEmpty(ScriptCompiler.Check(ScriptTemplate.Default("UcliCompilesFine", "MonoBehaviour", null)));

            var errors = ScriptCompiler.Check("using UnityEngine;\npublic class UcliBroken\n{\n    int x = \"text\";\n}\n");

            Assert.AreEqual(1, errors.Count);
            Assert.AreEqual(4, errors[0].Line);
            Assert.IsTrue(errors[0].IsError);
            StringAssert.Contains("CS0029", errors[0].Message);
        }
    }
}
