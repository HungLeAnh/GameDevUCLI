using System;
using UnityEngine;

namespace Ucli
{
    /// <summary>
    /// The folder a player keeps its agent file (port and token) in.
    /// - Android: the app's internal files dir, Context.getFilesDir() (`/data/user/N/&lt;package&gt;/files`), private to
    ///   the app. Never persistentDataPath: there it is shared storage (`Android/data`), which apps holding a storage
    ///   permission can read on Android 10 and older. The client reads the file with `adb shell run-as`.
    /// - Other players: persistentDataPath.
    /// </summary>
    internal static class PlayerFilesFolder
    {
        /// <summary>
        /// Call on the main thread; the returned resolver runs later, on the listener's pool thread. On Android this
        /// call does no JNI and reads nothing; elsewhere it reads persistentDataPath, which is main-thread only.
        /// </summary>
        public static Func<string> Resolver()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return AndroidInternalStorage.FilesDir;
#else
            var persistentDataPath = Application.persistentDataPath;
            return () => persistentDataPath;
#endif
        }
    }
}
