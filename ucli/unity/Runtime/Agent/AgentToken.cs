using System.Security.Cryptography;
using System.Text;

namespace Ucli
{
    /// <summary>
    /// The per-launch secret every JSON request must carry. Loopback is shared by every app on an Android device,
    /// so listening on 127.0.0.1 alone does not keep other apps out; the token, readable only through the agent's
    /// own files (or adb), does.
    /// </summary>
    internal static class AgentToken
    {
        private const int Bytes = 16; // 128 bits

        /// <summary>A fresh token: 32 lowercase hex characters from the platform's cryptographic RNG.</summary>
        public static string New()
        {
            var secret = new byte[Bytes];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(secret);
            var hex = new StringBuilder(Bytes * 2);
            foreach (var part in secret) hex.Append(part.ToString("x2"));
            return hex.ToString();
        }

        /// <summary>Constant-time comparison: the time taken does not reveal how many leading characters were right.</summary>
        public static bool Matches(string expected, string presented)
        {
            if (string.IsNullOrEmpty(expected) || presented == null) return false;
            var difference = expected.Length ^ presented.Length;
            for (var i = 0; i < expected.Length; i++)
                difference |= expected[i] ^ (i < presented.Length ? presented[i] : 0);
            return difference == 0;
        }
    }
}
