using System.Collections.Generic;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Checks that the (), [] and {} of a C# source pair up, ignoring what sits in comments, string literals (regular,
    /// verbatim, interpolated, raw) and character literals. A cheap first check that needs no compiler.
    /// </summary>
    internal static class CSharpDelimiters
    {
        /// <summary>
        /// True when every delimiter pairs up. Otherwise <paramref name="line"/> is where the problem shows (an unmatched
        /// closer, or the end of the file for an opener left open) and <paramref name="expected"/> the closer that was due.
        /// </summary>
        public static bool IsBalanced(string source, out int line, out char expected)
        {
            line = 0;
            expected = '\0';
            var open = new Stack<char>();
            var currentLine = 1;
            for (var i = 0; i < source.Length; i++)
            {
                var c = source[i];
                if (c == '\n')
                {
                    currentLine++;
                    continue;
                }
                if (c == '/' && i + 1 < source.Length && source[i + 1] == '/')
                {
                    while (i + 1 < source.Length && source[i + 1] != '\n') i++;
                    continue;
                }
                if (c == '/' && i + 1 < source.Length && source[i + 1] == '*')
                {
                    i = SkipBlockComment(source, i, ref currentLine);
                    continue;
                }
                if (c == '"')
                {
                    i = SkipString(source, i, ref currentLine);
                    continue;
                }
                if (c == '\'')
                {
                    i = SkipCharacter(source, i);
                    continue;
                }
                if (c == '(' || c == '[' || c == '{')
                {
                    open.Push(Closer(c));
                    continue;
                }
                if (c != ')' && c != ']' && c != '}') continue;
                if (open.Count == 0 || open.Peek() != c)
                {
                    line = currentLine;
                    expected = open.Count == 0 ? '\0' : open.Peek();
                    return false;
                }
                open.Pop();
            }
            if (open.Count == 0) return true;
            line = currentLine;
            expected = open.Peek();
            return false;
        }

        private static char Closer(char opener) => opener == '(' ? ')' : opener == '[' ? ']' : '}';

        private static int SkipBlockComment(string source, int start, ref int line)
        {
            for (var i = start + 2; i < source.Length; i++)
            {
                if (source[i] == '\n') line++;
                if (source[i] == '*' && i + 1 < source.Length && source[i + 1] == '/') return i + 1;
            }
            return source.Length;
        }

        /// <summary>The index of a string literal's closing quote. <paramref name="start"/> is its opening quote; an `@` or `$` before it is read here.</summary>
        private static int SkipString(string source, int start, ref int line)
        {
            if (start + 2 < source.Length && source[start + 1] == '"' && source[start + 2] == '"') return SkipRawString(source, start, ref line);
            var verbatim = start > 0 && (source[start - 1] == '@' || (start > 1 && source[start - 1] == '$' && source[start - 2] == '@'));
            for (var i = start + 1; i < source.Length; i++)
            {
                var c = source[i];
                if (c == '\n') line++;
                if (verbatim)
                {
                    if (c != '"') continue;
                    if (i + 1 < source.Length && source[i + 1] == '"') i++;
                    else return i;
                }
                else
                {
                    if (c == '\\') i++;
                    else if (c == '"') return i;
                    else if (c == '\n') return i - 1; // an unterminated regular string ends with its line
                }
            }
            return source.Length;
        }

        private static int SkipRawString(string source, int start, ref int line)
        {
            var quotes = 0;
            while (start + quotes < source.Length && source[start + quotes] == '"') quotes++;
            var closing = new string('"', quotes);
            for (var i = start + quotes; i < source.Length; i++)
            {
                if (source[i] == '\n') line++;
                if (string.CompareOrdinal(source, i, closing, 0, quotes) == 0) return i + quotes - 1;
            }
            return source.Length;
        }

        private static int SkipCharacter(string source, int start)
        {
            for (var i = start + 1; i < source.Length; i++)
            {
                if (source[i] == '\\') i++;
                else if (source[i] == '\'' || source[i] == '\n') return i;
            }
            return source.Length;
        }
    }
}
