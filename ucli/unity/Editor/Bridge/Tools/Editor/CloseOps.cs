using System;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// `close`: quits the Editor. The handler answers first and only schedules the exit, so the reply reaches the client
    /// before the process goes (the client then waits for the bridge's port to stop answering). Unsaved changes are lost.
    /// </summary>
    internal static class CloseOps
    {
        public const string WireType = "close";
        public const string Message = "Editor closing.";

        public static UcliToolResult Run(JObject p) => Run(EditorExit.AfterReplyDelay, EditorExit.Now);

        /// <param name="schedule">Runs the given action a moment later (after the reply has been written).</param>
        /// <param name="exit">Quits the Editor.</param>
        public static UcliToolResult Run(Action<Action> schedule, Action exit)
        {
            schedule(exit);
            return UcliToolResult.Ok(null, Message);
        }
    }
}
