#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Threading;
using UnityEngine;

namespace Ucli
{
    /// <summary>
    /// The app's internal files dir, read through JNI. Called from the listener's pool thread, never the main thread.
    /// The JNI runs on a short-lived thread of its own: attached to the JVM first, detached before it ends. A pool
    /// thread is shared with other code, so it is never attached or detached behind that code's back.
    /// </summary>
    internal static class AndroidInternalStorage
    {
        private const int JniOk = 0;
        private const int JoinTimeoutMs = 2000;

        /// <summary>Context.getFilesDir() of the running activity, e.g. `/data/user/0/&lt;package&gt;/files`.</summary>
        public static string FilesDir()
        {
            string folder = null;
            Exception failure = null;
            var worker = new Thread(() =>
            {
                try
                {
                    folder = ReadFilesDirOnAttachedThread();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            }) { IsBackground = true, Name = "ucli-files-dir" };
            worker.Start();
            if (!worker.Join(JoinTimeoutMs)) // the caller holds the port-file lock that quit also takes: never wait forever
                throw new TimeoutException($"no internal files dir within {JoinTimeoutMs} ms (JNI did not answer)");
            if (failure != null)
                throw new InvalidOperationException($"no internal files dir: {failure.GetType().Name}: {failure.Message}", failure);
            return folder;
        }

        private static string ReadFilesDirOnAttachedThread()
        {
            var attached = AndroidJNI.AttachCurrentThread();
            if (attached != JniOk) throw new InvalidOperationException($"AttachCurrentThread returned {attached}");
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                {
                    if (activity == null) throw new InvalidOperationException("no current activity");
                    using (var filesDir = activity.Call<AndroidJavaObject>("getFilesDir"))
                        return filesDir.Call<string>("getAbsolutePath");
                }
            }
            finally
            {
                AndroidJNI.DetachCurrentThread(); // after the usings: their Java references are released first
            }
        }
    }
}
#endif
