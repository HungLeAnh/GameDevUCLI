using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Ucli
{
    /// <summary>
    /// `{"port", "pid", "token"}`: how the client finds the agent and proves it may talk to it.
    /// - Editor: `~/.ucli/agent-&lt;project hash&gt;.json`; the hash is the client's, sha1(UTF-8 data path)[:8].
    ///   `UCLI_HOME` moves the folder, as for the client.
    /// - Device: `ucli-agent.json` in the folder <see cref="PlayerFilesFolder"/> names (on Android the app's private
    ///   internal files dir), read by the client through `adb shell run-as`.
    /// Write and Delete may race (listener thread vs quitting main thread); once deleted, the file is never rewritten.
    /// The path is resolved once, on first use (the listener's write, off the main thread): on Android that is JNI.
    /// In the Editor on macOS / Linux the folder is 0700 and the file 0600 before the token goes in
    /// (<see cref="PrivateFiles"/>); the device file lives in the app's private storage and is left as it is.
    /// </summary>
    internal sealed class AgentPortFile
    {
        public const string DeviceFileName = "ucli-agent.json";

        private readonly object _gate = new object();
        private readonly Func<string> _pathOf;
        private readonly PrivateFiles _files;
        private string _path;
        private string _writtenPath;
        private bool _closed;

        /// <param name="files">How the token file is protected; default: this platform's way.</param>
        internal AgentPortFile(Func<string> pathOf, PrivateFiles files = null)
        {
            _pathOf = pathOf;
            _files = files ?? PrivateFiles.Platform;
        }

        public static AgentPortFile ForProject(string dataPath) => new AgentPortFile(() => PathFor(dataPath));

        /// <param name="filesFolder">Names the folder; called once, by the first <see cref="Write"/> or <see cref="Path"/>.</param>
        public static AgentPortFile ForDevice(Func<string> filesFolder) =>
            new AgentPortFile(() => System.IO.Path.Combine(filesFolder(), DeviceFileName), PrivateFiles.None);

        /// <summary>Resolves the path on first use; a resolver that throws is tried again next time.</summary>
        public string Path
        {
            get
            {
                lock (_gate) return _path ?? (_path = _pathOf());
            }
        }

        public static string ProjectHash(string dataPath)
        {
            using (var sha1 = SHA1.Create())
            {
                var digest = sha1.ComputeHash(Encoding.UTF8.GetBytes(dataPath));
                return BitConverter.ToString(digest, 0, 4).Replace("-", "").ToLowerInvariant();
            }
        }

        public static string PathFor(string dataPath) =>
            System.IO.Path.Combine(StateFolder(), $"agent-{ProjectHash(dataPath)}.json");

        /// <summary>`~/.ucli`, or `UCLI_HOME` when set: where the client looks for the agent's and the bridge's files.</summary>
        public static string StateFolder()
        {
            var home = Environment.GetEnvironmentVariable("UCLI_HOME");
            return string.IsNullOrEmpty(home)
                ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ucli")
                : home;
        }

        /// <summary>The token is lowercase hex, so it needs no JSON escaping.</summary>
        public void Write(int port, string token)
        {
            lock (_gate)
            {
                if (_closed) return;
                var path = Path;
                _files.EnsureFolder(System.IO.Path.GetDirectoryName(path));
                _files.WriteOwnerOnly(path, $"{{\"port\":{port},\"pid\":{Process.GetCurrentProcess().Id},\"token\":\"{token}\"}}");
                _writtenPath = path;
            }
        }

        public void Delete()
        {
            lock (_gate)
            {
                _closed = true;
                if (_writtenPath != null && File.Exists(_writtenPath)) File.Delete(_writtenPath);
                _writtenPath = null;
            }
        }
    }
}
