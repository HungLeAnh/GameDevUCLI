using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// exec's blocked-pattern check (plan decision 13), run before anything compiles unless the caller turned safety
    /// checks off (`ucli exec --unsafe` sends `safety_checks: false`). Blocked: deleting files or assets, starting a
    /// process, the Windows registry, network sockets, `while(true)` / `for(;;)` in code without a `break`, and quitting
    /// the Editor or the player.
    /// <para>
    /// The check is textual, on purpose: a comment or a string literal that names a blocked call is blocked too. Before
    /// matching, block comments are dropped, `\uXXXX` escapes are decoded and `@` identifier prefixes are removed, and the
    /// patterns allow white space around each `.`, so spacing tricks do not hide a call. It is a seatbelt against
    /// accidents, not a sandbox: reflection or an alias can still reach any API, which is why the bridge only listens on
    /// loopback and asks for the session token.
    /// </para>
    /// </summary>
    internal static class ExecSafety
    {
        private const string NotAfterIdentifier = @"(?<![A-Za-z0-9_])";

        /// <summary>Checked in this order; the first match names the refusal (qualified names before their short form).</summary>
        private static readonly BlockedPattern[] Patterns =
        {
            Call("System.IO.File.Delete"),
            Call("File.Delete"),
            Call("System.IO.Directory.Delete"),
            Call("Directory.Delete"),
            Call("FileUtil.DeleteFileOrDirectory"),
            Call("AssetDatabase.DeleteAsset"),
            Call("AssetDatabase.MoveAssetToTrash"),
            Call("System.Diagnostics.Process.Start"),
            Call("Process.Start"),
            Call("ProcessStartInfo"),
            Call("Microsoft.Win32.Registry"),
            new BlockedPattern("Registry", NotAfterIdentifier + @"Registry\s*\."),
            new BlockedPattern("RegistryKey", NotAfterIdentifier + @"RegistryKey\b"),
            Call("System.Net.Sockets"),
            Call("TcpClient"),
            Call("TcpListener"),
            Call("UdpClient"),
            new BlockedPattern("Socket", @"\bnew\s+Socket\s*\("),
            new BlockedPattern("while(true)", @"\bwhile\s*\(\s*true\s*\)", onlyWithoutBreak: true),
            new BlockedPattern("for(;;)", @"\bfor\s*\(\s*;\s*;\s*\)", onlyWithoutBreak: true),
            Call("Environment.Exit"),
            Call("EditorApplication.Exit"),
            Call("Application.Quit"),
        };

        private static readonly Regex BlockComment = new Regex(@"/\*.*?\*/", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        private static readonly Regex UnicodeEscape = new Regex(@"\\u([0-9A-Fa-f]{4})|\\U([0-9A-Fa-f]{8})", RegexOptions.CultureInvariant);
        private static readonly Regex VerbatimPrefix = new Regex(@"@(?=[A-Za-z_])", RegexOptions.CultureInvariant);
        private static readonly Regex Break = new Regex(@"\bbreak\s*;", RegexOptions.CultureInvariant);

        /// <summary>The name of the first blocked pattern in <paramref name="code"/>, or null when it has none.</summary>
        public static string FindBlockedPattern(string code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            var texts = new[] { code, Normalise(code) };
            foreach (var pattern in Patterns)
            {
                if (texts.Any(pattern.IsIn)) return pattern.Name;
            }
            return null;
        }

        /// <summary>The tool error for a blocked pattern (the wording of the exec@blocked golden).</summary>
        public static string Refusal(string pattern) =>
            $"Blocked pattern detected: Code contains blocked pattern: '{pattern}'. Disable safety checks with safety_checks=false if this is intentional.";

        private static string Normalise(string code)
        {
            var text = BlockComment.Replace(code, "");
            text = UnicodeEscape.Replace(text, DecodeEscape);
            return VerbatimPrefix.Replace(text, "");
        }

        private static string DecodeEscape(Match match)
        {
            var hex = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            var codePoint = int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return codePoint <= 0x10FFFF && (codePoint < 0xD800 || codePoint > 0xDFFF) ? char.ConvertFromUtf32(codePoint) : match.Value;
        }

        /// <summary>A dotted name, matched where it does not continue an identifier, with white space allowed around each `.`.</summary>
        private static BlockedPattern Call(string dottedName)
        {
            var parts = dottedName.Split('.').Select(Regex.Escape);
            return new BlockedPattern(dottedName, NotAfterIdentifier + string.Join(@"\s*\.\s*", parts));
        }

        private sealed class BlockedPattern
        {
            private readonly Regex _regex;
            private readonly bool _onlyWithoutBreak;

            public string Name { get; }

            public BlockedPattern(string name, string regex, bool onlyWithoutBreak = false)
            {
                Name = name;
                _regex = new Regex(regex, RegexOptions.CultureInvariant);
                _onlyWithoutBreak = onlyWithoutBreak;
            }

            public bool IsIn(string code) =>
                _regex.IsMatch(code) && !(_onlyWithoutBreak && Break.IsMatch(code));
        }
    }
}
