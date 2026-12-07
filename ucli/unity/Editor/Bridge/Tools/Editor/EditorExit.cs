using System;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Quits the real Editor, a short while after it is asked to so a pending reply can be written.</summary>
    internal static class EditorExit
    {
        public const double ReplyDelaySeconds = 0.5;

        private static Action _pending;
        private static double _dueAt;

        public static void Now() => EditorApplication.Exit(0);

        /// <summary>Runs <paramref name="action"/> on the Editor's update loop once <see cref="ReplyDelaySeconds"/> have passed.</summary>
        public static void AfterReplyDelay(Action action)
        {
            if (_pending == null) EditorApplication.update += Tick;
            _pending = action;
            _dueAt = EditorApplication.timeSinceStartup + ReplyDelaySeconds;
        }

        private static void Tick()
        {
            if (EditorApplication.timeSinceStartup < _dueAt) return;
            EditorApplication.update -= Tick;
            var action = _pending;
            _pending = null;
            action();
        }
    }
}
