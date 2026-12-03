using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Newtonsoft.Json.Linq;

namespace Ucli.Tests
{
    /// <summary>The agent's wire from the client side, on a real loopback socket: greeting line, then framed JSON.</summary>
    internal static class AgentWire
    {
        public const int IoTimeoutMs = 5000;

        public static TcpClient Connect(int port)
        {
            var client = new TcpClient();
            client.Connect(IPAddress.Loopback, port);
            client.ReceiveTimeout = IoTimeoutMs;
            client.SendTimeout = IoTimeoutMs;
            return client;
        }

        public static NetworkStream Greeted(TcpClient client)
        {
            var stream = client.GetStream();
            ReadHandshake(stream);
            return stream;
        }

        public static string ReadHandshake(NetworkStream stream)
        {
            var line = new StringBuilder();
            for (var next = stream.ReadByte(); next != '\n'; next = stream.ReadByte())
            {
                if (next < 0) throw new EndOfStreamException("closed before the handshake ended");
                line.Append((char)next);
            }
            return line.ToString();
        }

        public static void SendFrame(NetworkStream stream, string payload)
        {
            SendRaw(stream, (ulong)Encoding.UTF8.GetByteCount(payload), Encoding.UTF8.GetBytes(payload));
        }

        public static void SendRaw(NetworkStream stream, ulong declaredLength, byte[] body)
        {
            var header = new byte[8];
            for (var i = 0; i < 8; i++) header[i] = (byte)(declaredLength >> (8 * (7 - i)));
            stream.Write(header, 0, 8);
            stream.Write(body, 0, body.Length);
        }

        public static string ReadFrame(NetworkStream stream)
        {
            var header = ReadExactly(stream, 8);
            ulong length = 0;
            foreach (var b in header) length = (length << 8) | b;
            return Encoding.UTF8.GetString(ReadExactly(stream, (int)length));
        }

        public static byte[] ReadExactly(NetworkStream stream, int count)
        {
            var buffer = new byte[count];
            var read = 0;
            while (read < count)
            {
                var got = stream.Read(buffer, read, count - read);
                if (got == 0) throw new EndOfStreamException($"closed after {read}/{count} bytes");
                read += got;
            }
            return buffer;
        }

        public static JObject Exchange(int port, string payload)
        {
            using (var client = Connect(port))
                return Ask(Greeted(client), payload);
        }

        public static JObject Ask(NetworkStream stream, string payload)
        {
            SendFrame(stream, payload);
            return JObject.Parse(ReadFrame(stream));
        }

        public static bool IsClosedByServer(NetworkStream stream)
        {
            try
            {
                return stream.Read(new byte[1], 0, 1) == 0;
            }
            catch (IOException)
            {
                return true; // reset instead of an orderly close
            }
        }
    }
}
