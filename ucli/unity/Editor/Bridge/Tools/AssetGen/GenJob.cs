namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The states a generation or import job moves through; the last three are final.</summary>
    internal enum GenJobState
    {
        Queued,
        Running,
        Importing,
        Done,
        Failed,
        Canceled,
    }

    /// <summary>
    /// One generation (image / audio / model) or library import job, as `gen <family>-status` reports it. It never holds
    /// a key: the key is read when the job is submitted and stays inside the provider call.
    /// </summary>
    internal sealed class GenJob
    {
        public string JobId;

        /// <summary>image | audio | model | marketplace.</summary>
        public string Kind;

        public string Provider;
        public GenJobState State;

        /// <summary>0..1.</summary>
        public float Progress;

        public string AssetPath;
        public string AssetGuid;
        public string Error;

        /// <summary>Set by `cancel`; the job's runner stops at its next step and marks the job canceled.</summary>
        public bool CancelRequested;

        public bool IsFinal => State == GenJobState.Done || State == GenJobState.Failed || State == GenJobState.Canceled;

        /// <summary>The state as the replies spell it: `queued`, `running`, `importing`, `done`, `failed`, `canceled`.</summary>
        public string StateName => State.ToString().ToLowerInvariant();
    }
}
