using System.Collections.Generic;
using UnityEditor.TestTools.TestRunner.Api;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// The Test Runner's callbacks, passed on to the Editor's <see cref="TestJobStore"/> (which ignores runs no job
    /// started). Registered again in every domain (<see cref="EditorTestRunner"/>), so a run that spans a reload still reaches it.
    /// </summary>
    internal sealed class TestRunListener : ICallbacks
    {
        public void RunStarted(ITestAdaptor testsToRun)
        {
            int? total = testsToRun == null ? (int?)null : TestTree.CountLeaves(TestNode.From(testsToRun));
            TestJobStore.Editor.RunStarted(total, TestJobStore.Now());
        }

        public void RunFinished(ITestResultAdaptor result) =>
            TestJobStore.Editor.RunFinished(Outcome(result), TestJobStore.Now());

        public void TestStarted(ITestAdaptor test) =>
            TestJobStore.Editor.TestStarted(string.IsNullOrWhiteSpace(test?.FullName) ? test?.Name : test.FullName, TestJobStore.Now());

        /// <summary>Only tests count, not suites; a failed or errored result state is a failure.</summary>
        public void TestFinished(ITestResultAdaptor result)
        {
            if (result == null || result.HasChildren) return;
            var name = string.IsNullOrWhiteSpace(result.Test?.FullName) ? result.Test?.Name : result.Test.FullName;
            TestJobStore.Editor.LeafFinished(name, IsFailure(result.ResultState), result.Message, TestJobStore.Now());
        }

        private static bool IsFailure(string resultState)
        {
            var state = (resultState ?? "").ToLowerInvariant();
            return state.Contains("failed") || state.Contains("error");
        }

        /// <summary>The root result's counts, and every test result under it (read from the tree, so none is lost to a reload).</summary>
        private static TestRunOutcome Outcome(ITestResultAdaptor root)
        {
            if (root == null) return new TestRunOutcome(new TestRunSummary(0, 0, 0, 0, 0, "Unknown"), null);
            var summary = new TestRunSummary(root.PassCount + root.FailCount + root.SkipCount, root.PassCount, root.FailCount,
                root.SkipCount, root.Duration, root.ResultState);
            var leaves = new List<TestLeafResult>();
            CollectLeaves(root, leaves);
            return new TestRunOutcome(summary, leaves);
        }

        private static void CollectLeaves(ITestResultAdaptor result, List<TestLeafResult> leaves)
        {
            if (!result.HasChildren || result.Children == null)
            {
                leaves.Add(new TestLeafResult(result.Name, result.FullName, result.ResultState, result.Duration, result.Message,
                    result.StackTrace, result.Output));
                return;
            }
            foreach (var child in result.Children) CollectLeaves(child, leaves);
        }
    }
}
