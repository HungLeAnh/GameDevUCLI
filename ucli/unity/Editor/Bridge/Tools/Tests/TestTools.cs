namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The test wire types: `test.run` starts a job, `test.job` reports it, `test.list` lists the tests, `test.clear` ends an abandoned job.</summary>
    internal static class TestTools
    {
        public const string Run = "test.run";
        public const string Job = "test.job";
        public const string List = "test.list";
        public const string Clear = "test.clear";

        public static void Register(BridgeToolTable table)
        {
            table.RegisterPending(Run, TestRunOps.Run, "mode", "testNames", "groupNames", "categoryNames", "assemblyNames", "includeFailedTests");
            table.RegisterPending(Job, TestJobOps.Get, "job_id", "includeFailedTests");
            table.Register(Clear, TestClearOps.Clear);
            table.RegisterPending(List, TestListOps.Run, "mode", "filter", "page_size", "cursor", "job_id");
        }
    }
}
