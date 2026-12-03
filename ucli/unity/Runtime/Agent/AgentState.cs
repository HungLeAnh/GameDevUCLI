namespace Ucli
{
    /// <summary>What the agent remembers between requests: the last UI scan (whose #ids `click #n` refers to) and the tap recorder.</summary>
    internal sealed class AgentState
    {
        public UiScan LastScan;
        public readonly TapRecorder Recorder = new TapRecorder();
    }
}
