using System.IO;
using UnityEngine.Networking;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// A download buffer that stops at a size cap: a declared `Content-Length` over the cap, or more bytes than the cap
    /// arriving, aborts the request (returning false from <see cref="ReceiveData"/>) and sets <see cref="Exceeded"/>.
    /// The buffer grows with the bytes that arrive, not with what the server declares.
    /// </summary>
    internal sealed class CappedDownloadHandler : DownloadHandlerScript
    {
        private readonly MemoryStream _received = new MemoryStream();
        private readonly long _maxBytes;

        public CappedDownloadHandler(long maxBytes) : base(new byte[64 * 1024])
        {
            _maxBytes = maxBytes;
        }

        public bool Exceeded { get; private set; }

        public byte[] Bytes => _received.ToArray();

        protected override void ReceiveContentLengthHeader(ulong contentLength)
        {
            if (contentLength > (ulong)_maxBytes) Exceeded = true;
        }

        protected override bool ReceiveData(byte[] data, int dataLength)
        {
            if (Exceeded || data == null) return false;
            if (_received.Length + dataLength > _maxBytes)
            {
                Exceeded = true;
                return false;
            }
            _received.Write(data, 0, dataLength);
            return true;
        }

        protected override byte[] GetData() => _received.ToArray();
    }
}
