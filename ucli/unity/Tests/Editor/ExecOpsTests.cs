using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>
    /// `exec` (wire type `exec`, keys `code` and `safety_checks`): the snippet is compiled with CodeDom as the body of a
    /// method returning object; the reply data is `{result, compiler}` as MCP for Unity's `execute_code` answered
    /// (tests/live/goldens/*/exec/exec.json), a compile failure `Compilation failed` + `{errors: ["Line n: msg"],
    /// compiler}` (tests/fixtures/exec_compile_error.json), a blocked pattern the refusal the exec@blocked golden shows.
    /// </summary>
    public class ExecOpsTests
    {
        private static UcliToolResult Exec(string code, bool? safetyChecks = null)
        {
            var parameters = new JObject { ["code"] = code };
            if (safetyChecks.HasValue) parameters["safety_checks"] = safetyChecks.Value;
            return ExecOps.Run(parameters);
        }

        private static string Compact(JToken token) => token.ToString(Formatting.None);

        [Test]
        public void TheReturnedValueComesBackWithTheCompilerName()
        {
            var result = Exec("return 6 * 7;");

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("{\"result\":42,\"compiler\":\"codedom\"}", Compact(result.Data));
            Assert.AreEqual("Code executed successfully.", result.Message);
        }

        [Test]
        public void ASnippetReturningNullAnswersOnlyTheCompilerName()
        {
            var result = Exec("return null;");

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("{\"compiler\":\"codedom\"}", Compact(result.Data));
        }

        [Test]
        public void AnObjectResultIsReturnedAsJson()
        {
            var result = Exec("return new List<int> { 1, 2 };");

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("[1,2]", Compact(result.Data["result"]));
        }

        [Test]
        public void AUnityValueResultHasItsJsonShapeNotItsToString()
        {
            var result = Exec("return new Vector3(1, 2, 4);");

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("{\"x\":1.0,\"y\":2.0,\"z\":4.0}", Compact(result.Data["result"]));
        }

        [Test]
        public void TheSnippetSeesTheUnityEditorLinqAndUcliNamespaces()
        {
            var result = Exec("return typeof(EditorApplication).Name + typeof(GameObject).Name + new[] { 1 }.Count() + typeof(UcliPath).Name;");

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("EditorApplicationGameObject1UcliPath", (string)result.Data["result"]);
        }

        [Test]
        public void ACompileErrorFailsWithTheCompilersLinesNumberedFromTheSnippetsFirstLine()
        {
            var result = Exec("return foo bar;");

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("Compilation failed", result.Error);
            Assert.AreEqual("{\"errors\":[\"Line 1: Unexpected symbol `bar'\"],\"compiler\":\"codedom\"}", Compact(result.Data));
        }

        [Test]
        public void AnErrorOnTheSnippetsThirdLineIsReportedOnLine3()
        {
            var result = Exec("var a = 1;\nvar b = a;\nreturn c;");

            Assert.IsFalse(result.IsSuccess);
            var errors = result.Data["errors"].Select(e => (string)e).ToArray();
            Assert.IsTrue(errors.Length > 0 && errors.All(e => e.StartsWith("Line 3: ")), string.Join("\n", errors));
        }

        [Test]
        public void ABlockedPatternIsRefusedBeforeAnythingCompiles()
        {
            var result = Exec("System.IO.File.Delete(\"x\"); return 1;");

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual(ExecSafety.Refusal("System.IO.File.Delete"), result.Error);
            Assert.IsNull(result.Data);
        }

        [Test]
        public void SafetyChecksOffSkipsTheBlockedPatternCheck()
        {
            var result = Exec("return \"File.Delete\";", safetyChecks: false);

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("File.Delete", (string)result.Data["result"]);
        }

        [Test]
        public void SafetyChecksAreOnUnlessTurnedOff()
        {
            Assert.IsFalse(Exec("return \"File.Delete\";", safetyChecks: true).IsSuccess);
            Assert.IsFalse(Exec("return \"File.Delete\";").IsSuccess);
        }

        [TestCase("no")]
        [TestCase("off")]
        [TestCase(0)]
        public void ASafetyChecksValueThatIsNotAnExplicitFalseKeepsTheCheckOn(object value)
        {
            var result = ExecOps.Run(new JObject { ["code"] = "return \"File.Delete\";", ["safety_checks"] = JToken.FromObject(value) });

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual(ExecSafety.Refusal("File.Delete"), result.Error);
        }

        [Test]
        public void TheStringFalseTurnsTheCheckOffLikeTheBooleanDoes()
        {
            var result = ExecOps.Run(new JObject { ["code"] = "return \"File.Delete\";", ["safety_checks"] = "false" });

            Assert.IsTrue(result.IsSuccess, result.Error);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void MissingCodeIsAnErrorNamingTheParameter(string code)
        {
            var result = ExecOps.Run(code == null ? new JObject() : new JObject { ["code"] = code });

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("Required parameter 'code' is missing or empty.", result.Error);
        }

        [Test]
        public void AnExceptionTheSnippetThrowsFailsWithItsMessageTypeAndStack()
        {
            var result = Exec("throw new System.InvalidOperationException(\"boom\");");

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("Runtime error: boom", result.Error);
            CollectionAssert.AreEqual(new[] { "exceptionType", "stackTrace", "compiler" },
                ((JObject)result.Data).Properties().Select(p => p.Name));
            Assert.AreEqual("InvalidOperationException", (string)result.Data["exceptionType"]);
            Assert.AreEqual("codedom", (string)result.Data["compiler"]);
        }

        [Test]
        public void TheSameSnippetIsCompiledOnlyOnce()
        {
            var compiler = new ExecCompiler();

            var first = compiler.Compile("return 1 + 1;");
            var second = compiler.Compile("return 1 + 1;");

            Assert.IsTrue(first.Succeeded, string.Join("\n", first.Errors));
            Assert.AreSame(first.Assembly, second.Assembly);
        }
    }
}
