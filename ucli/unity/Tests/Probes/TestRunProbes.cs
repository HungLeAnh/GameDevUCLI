using System.Collections;
using NUnit.Framework;
using UnityEditor.Compilation;
using UnityEditor.TestTools;
using UnityEngine.TestTools;

namespace Ucli.Tests
{
    /// <summary>
    /// Not checks of their own: tests the live suite (tests/live/test_live_dev_loop.py) runs by name through `ucli test
    /// run`, to prove that a run spanning a domain reload still reports its final result and that a failing run exits 5.
    /// Explicit, so ordinary runs skip them; in an assembly of their own (Ucli.Tests.Probes) because NUnit counts an
    /// assembly filter as naming every test in it, so `--assembly Ucli.Tests.Editor` would run explicit tests there.
    /// </summary>
    public class TestRunProbes
    {
        [UnityTest, Explicit("recompiles scripts and reloads the domain; run by name from the live suite")]
        public IEnumerator ARunSpanningADomainReloadFinishes()
        {
            CompilationPipeline.RequestScriptCompilation();
            yield return new WaitForDomainReload();
            Assert.Pass("the run went on in the new domain");
        }

        [Test, Explicit("fails on purpose; run by name from the live suite")]
        public void AFailingTest()
        {
            Assert.Fail("ucli live probe: this test fails on purpose");
        }
    }
}
