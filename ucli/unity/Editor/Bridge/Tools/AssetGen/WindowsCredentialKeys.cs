using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// A key from the Windows Credential Manager: the generic credential `MCPForUnity.AssetGen:<provider>` whose blob is
    /// the key in UTF-8 (where MCP for Unity's Asset Generation tab saves it). Only CredReadW / CredFree are declared:
    /// this class cannot write or delete a credential.
    /// </summary>
    internal sealed class WindowsCredentialKeys : IKeySource
    {
        private const int CredTypeGeneric = 1;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Credential
        {
            public int Flags;
            public int Type;
            public IntPtr TargetName;
            public IntPtr Comment;
            public int LastWrittenLow; // FILETIME: two DWORDs, 4-byte aligned
            public int LastWrittenHigh;
            public int CredentialBlobSize;
            public IntPtr CredentialBlob;
            public int Persist;
            public int AttributeCount;
            public IntPtr Attributes;
            public IntPtr TargetAlias;
            public IntPtr UserName;
        }

        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredRead(string target, int type, int reservedFlag, out IntPtr credential);

        [DllImport("advapi32.dll", EntryPoint = "CredFree")]
        private static extern void CredFree(IntPtr buffer);

        public static string TargetFor(string providerId) => KeyStore.ServiceName + ":" + providerId;

        public bool TryGet(string providerId, out string key)
        {
            key = null;
            if (string.IsNullOrEmpty(providerId)) return false;
            if (!CredRead(TargetFor(providerId), CredTypeGeneric, 0, out var pointer) || pointer == IntPtr.Zero) return false;
            try
            {
                var credential = Marshal.PtrToStructure<Credential>(pointer);
                if (credential.CredentialBlobSize <= 0 || credential.CredentialBlob == IntPtr.Zero) return false;
                var bytes = new byte[credential.CredentialBlobSize];
                Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
                var text = Encoding.UTF8.GetString(bytes);
                Array.Clear(bytes, 0, bytes.Length);
                if (string.IsNullOrEmpty(text)) return false;
                key = text;
                return true;
            }
            finally
            {
                CredFree(pointer);
            }
        }
    }
}
