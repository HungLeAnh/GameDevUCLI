namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>What a test job's JSON needs from outside the job: the time, the Editor's state and the detail asked for.</summary>
    internal readonly struct TestJobView
    {
        public TestJobView(long nowMs, bool editorFocused, bool compiling, bool updating, bool includeFailedTests)
        {
            NowMs = nowMs;
            EditorFocused = editorFocused;
            Compiling = compiling;
            Updating = updating;
            IncludeFailedTests = includeFailedTests;
        }

        public long NowMs { get; }

        public bool EditorFocused { get; }

        public bool Compiling { get; }

        public bool Updating { get; }

        /// <summary>List the tests that did not pass in `result.results` (else that list is null).</summary>
        public bool IncludeFailedTests { get; }
    }
}
