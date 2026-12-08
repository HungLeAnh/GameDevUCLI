namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// One poll of a provider task. On success the result is either <see cref="InlineData"/> (a provider that answers
    /// with the file itself) or <see cref="DownloadUrl"/> (fetched over https without the key). <see cref="ResultExt"/>
    /// names the file type; it is checked against the family's allowlist before anything is written.
    /// </summary>
    internal sealed class GenPollResult
    {
        public GenRemoteState State;

        /// <summary>0..1.</summary>
        public float Progress;

        public string DownloadUrl;
        public byte[] InlineData;
        public string ResultExt;

        /// <summary>Why the task failed, already scrubbed of the key.</summary>
        public string Error;

        public static GenPollResult Pending(GenRemoteState state, float progress) =>
            new GenPollResult { State = state, Progress = progress };

        public static GenPollResult Failed(string error) =>
            new GenPollResult { State = GenRemoteState.Failed, Error = error };

        public static GenPollResult Download(string url, string extension) =>
            new GenPollResult { State = GenRemoteState.Succeeded, Progress = 1f, DownloadUrl = url, ResultExt = extension };

        public static GenPollResult Inline(byte[] data, string extension) =>
            new GenPollResult { State = GenRemoteState.Succeeded, Progress = 1f, InlineData = data, ResultExt = extension };
    }
}
