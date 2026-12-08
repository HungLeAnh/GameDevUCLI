using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// exec's blocked-pattern check (plan decision 13), run before anything compiles unless the caller turned safety
    /// checks off (`ucli exec --unsafe` sends `safety_checks: false`). Blocked: deleting files or assets, starting a
    /// process or killing one, the Windows registry, network sockets, `while(true)` / `while(!false)` / `for(;;)` in code
    /// without a `break`, and quitting the Editor or the player.
    /// <para>
    /// The check is textual, on purpose: a comment or a string literal that names a blocked call is blocked too. The
    /// patterns are matched against the code as sent and against a normalised copy: comments (`//` and `/* */`) dropped,
    /// `\uXXXX` escapes decoded, `@` identifier prefixes removed; the patterns allow white space around each `.`, so
    /// spacing and comment tricks do not hide a call. A `break` excuses an endless loop only when it is code: one in a
    /// comment or a string literal does not count. It is a seatbelt against accidents, not a sandbox and not a security
    /// boundary: reflection or an alias can still reach any API. The session token is the boundary, which is why the
    /// bridge only listens on loopback and asks for it.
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
            MemberOf("FileInfo", "Delete"),
            MemberOf("DirectoryInfo", "Delete"),
            MemberOf("FileSystemInfo", "Delete"),
            Call("FileUtil.DeleteFileOrDirectory"),
            Call("AssetDatabase.DeleteAsset"),
            Call("AssetDatabase.MoveAssetToTrash"),
            Call("System.Diagnostics.Process.Start"),
            Call("Process.Start"),
            Call("ProcessStartInfo"),
            new BlockedPattern("new System.Diagnostics.Process", @"\bnew\s+System\s*\.\s*Diagnostics\s*\.\s*Process\s*[({]"),
            new BlockedPattern("new Process", @"\bnew\s+Process\s*[({]"),
            MemberOf("Process", "Kill"),
            Call("Microsoft.Win32.Registry"),
            new BlockedPattern("Registry", NotAfterIdentifier + @"Registry\s*\."),
            new BlockedPattern("RegistryKey", NotAfterIdentifier + @"RegistryKey\b"),
            Call("System.Net.Sockets"),
            Call("TcpClient"),
            Call("TcpListener"),
            Call("UdpClient"),
            new BlockedPattern("Socket", @"\bnew\s+Socket\s*\("),
            new BlockedPattern("while(true)", @"\bwhile\s*\(\s*(?:true|!\s*false)\s*\)", onlyWithoutBreak: true),
            new BlockedPattern("for(;;)", @"\bfor\s*\([^;()]*;\s*(?:true\s*)?;", onlyWithoutBreak: true),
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
            var stripped = CodeText.Of(code);
            var texts = new[] { code, Normalise(stripped.WithoutComments), Normalise(BlockComment.Replace(code, "")) };
            var hasBreak = Break.IsMatch(Normalise(stripped.CodeOnly));
            foreach (var pattern in Patterns)
            {
                if (texts.Any(text => pattern.IsIn(text, hasBreak))) return pattern.Name;
            }
            return null;
        }

        /// <summary>The tool error for a blocked pattern (the wording of the exec@blocked golden).</summary>
        public static string Refusal(string pattern) =>
            $"Blocked pattern detected: Code contains blocked pattern: '{pattern}'. Disable safety checks with safety_checks=false if this is intentional.";

        private static string Normalise(string code)
        {
            var text = UnicodeEscape.Replace(code, DecodeEscape);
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

        /// <summary>
        /// `Type.Member(` where the call may go through a variable (`var f = new FileInfo(p); f.Delete();`): blocked when
        /// the code names the type anywhere and calls a member of that name anywhere.
        /// </summary>
        private static BlockedPattern MemberOf(string type, string member) =>
            new BlockedPattern(type + "." + member, NotAfterIdentifier + Regex.Escape(type) + @"(?![A-Za-z0-9_])",
                companion: @"\.\s*" + Regex.Escape(member) + @"\s*\(");

        private sealed class BlockedPattern
        {
            private readonly Regex _regex;
            private readonly Regex _companion;
            private readonly bool _onlyWithoutBreak;

            public BlockedPattern(string name, string regex, bool onlyWithoutBreak = false, string companion = null)
            {
                Name = name;
                _regex = new Regex(regex, RegexOptions.CultureInvariant);
                _companion = companion == null ? null : new Regex(companion, RegexOptions.CultureInvariant);
                _onlyWithoutBreak = onlyWithoutBreak;
            }

            public string Name { get; }

            /// <param name="hasBreak">Whether the code (comments and string literals left out) has a `break;`.</param>
            public bool IsIn(string code, bool hasBreak) =>
                _regex.IsMatch(code) && (_companion == null || _companion.IsMatch(code)) && !(_onlyWithoutBreak && hasBreak);
        }
    }
}
