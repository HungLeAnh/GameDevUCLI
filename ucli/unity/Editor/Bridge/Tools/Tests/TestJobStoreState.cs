using System.Collections.Generic;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>What <see cref="TestJobStore"/> keeps in SessionState: its jobs and the one running now.</summary>
    internal sealed class TestJobStoreState
    {
        public string CurrentJobId { get; set; }

        public List<TestJob> Jobs { get; set; } = new List<TestJob>();
    }
}
