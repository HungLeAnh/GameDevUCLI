namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The test wire types: `test.run` starts a job, `test.job` reports it, `test.list` lists the tests.</summary>
    internal static class TestTools
    {
        public const string Run = "test.run";
        public const string Job = "test.job";
        public const string List = "test.list";

        public static void Register(BridgeToolTable table)
        {
            table.RegisterPending(Run, TestRunOps.Run, "mode", "testNames", "groupNames", "categoryNames", "assemblyNames", "includeFailedTests");
            table.RegisterPending(Job, TestJobOps.Get, "job_id", "includeFailedTests");
            table.RegisterPending(List, TestListOps.Run, "mode", "filter", "page_size", "cursor", "job_id");
        }
    }
}
