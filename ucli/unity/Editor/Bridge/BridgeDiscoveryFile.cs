using System.IO;
using Newtonsoft.Json;

namespace Ucli.Editor.Bridge
{
    /// <summary>
    /// `~/.ucli/bridge-&lt;project hash&gt;.json` (`UCLI_HOME` moves the folder, as for the agent's port file): how the
    /// client finds this Editor's bridge. Written atomically (temp file + replace) so a reader never sees half a file;
    /// on macOS / Linux the folder is 0700 and the temp file 0600 before the token goes in (<see cref="PrivateFiles"/>).
    /// While the per-user setting has the bridge off, only a `bridge-&lt;hash&gt;.disabled` marker holding the Editor's
    /// pid is written instead, so the client can say "disabled" rather than "not running"; no port, no token.
    /// </summary>
    internal sealed class BridgeDiscoveryFile
    {
        private readonly object _gate = new object();
        private readonly PrivateFiles _files;
        private BridgeDiscovery _written;

        /// <param name="files">How token files are protected; default: this platform's way.</param>
        public BridgeDiscoveryFile(string path, PrivateFiles files = null)
        {
            Path = path;
            _files = files ?? PrivateFiles.Platform;
        }

        public static BridgeDiscoveryFile ForProject(string dataPath) => new BridgeDiscoveryFile(PathFor(dataPath));

        public static string PathFor(string dataPath) =>
            System.IO.Path.Combine(AgentPortFile.StateFolder(), $"bridge-{AgentPortFile.ProjectHash(dataPath)}.json");

        public string Path { get; }

        public string DisabledMarkerPath => System.IO.Path.ChangeExtension(Path, ".disabled");

        public void Write(BridgeDiscovery state)
        {
            lock (_gate)
            {
                DeleteIfPresent(DisabledMarkerPath);
                WriteAtomically(Path, JsonConvert.SerializeObject(state));
                _written = state;
            }
        }

        /// <summary>Re-writes the last state with `reloading: true`; nothing when nothing was written.</summary>
        public void MarkReloading()
        {
            lock (_gate)
            {
                if (_written != null) Write(_written.AsReloading());
            }
        }

        public void WriteDisabled(int pid)
        {
            lock (_gate)
            {
                DeleteIfPresent(Path);
                _written = null;
                WriteAtomically(DisabledMarkerPath, JsonConvert.SerializeObject(new { pid }));
            }
        }

        /// <summary>Removes the discovery file and the disabled marker.</summary>
        public void Delete()
        {
            lock (_gate)
            {
                _written = null;
                DeleteIfPresent(Path);
                DeleteIfPresent(DisabledMarkerPath);
            }
        }

        private void WriteAtomically(string path, string text)
        {
            _files.EnsureFolder(System.IO.Path.GetDirectoryName(path));
            var temp = path + ".tmp";
            _files.WriteOwnerOnly(temp, text);
            if (!File.Exists(path))
            {
                File.Move(temp, path);
                return;
            }
            try
            {
                File.Replace(temp, path, null);
            }
            catch (IOException)
            {
                // A reader holds the file open (Windows): the write may be visible half-done for a moment, never lost.
                File.Copy(temp, path, true);
                File.Delete(temp);
            }
        }

        private static void DeleteIfPresent(string path)
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
