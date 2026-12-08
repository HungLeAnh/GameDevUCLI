using System;
using System.Text;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Two views of a C# snippet for <see cref="ExecSafety"/>, from one pass of a small lexer that knows comments
    /// (`//`, `/* */`), string literals (regular, `@` verbatim, `$` interpolated with code in their `{holes}`) and char
    /// literals: <see cref="WithoutComments"/> (each comment replaced by a space, literals kept) and
    /// <see cref="CodeOnly"/> (comments gone and every literal emptied to `""` / `''`; interpolation holes kept, they are
    /// code). Unterminated comments and literals run to the end of their line or of the text, as the compiler would
    /// report them; the lexer never throws.
    /// </summary>
    internal sealed class CodeText
    {
        private readonly string _source;
        private readonly StringBuilder _withoutComments = new StringBuilder();
        private readonly StringBuilder _codeOnly = new StringBuilder();
        private int _at;

        private CodeText(string source)
        {
            _source = source ?? string.Empty;
        }

        public string WithoutComments => _withoutComments.ToString();

        public string CodeOnly => _codeOnly.ToString();

        public static CodeText Of(string source)
        {
            var text = new CodeText(source);
            text.ReadCode(false);
            return text;
        }

        private char At(int offset) => _at + offset < _source.Length ? _source[_at + offset] : '\0';

        /// <summary>Code up to the end, or (in an interpolation hole) up to the `}` that closes the hole, left unread.</summary>
        private void ReadCode(bool inHole)
        {
            var braces = 0;
            while (_at < _source.Length)
            {
                var c = _source[_at];
                if (c == '/' && At(1) == '/')
                {
                    while (_at < _source.Length && _source[_at] != '\n' && _source[_at] != '\r') _at++;
                    Both(' ');
                    continue;
                }
                if (c == '/' && At(1) == '*')
                {
                    var end = _source.IndexOf("*/", _at + 2, StringComparison.Ordinal);
                    _at = end < 0 ? _source.Length : end + 2;
                    Both(' ');
                    continue;
                }
                if (c == '\'')
                {
                    ReadChar();
                    continue;
                }
                if (TryReadString()) continue;
                if (inHole)
                {
                    if (c == '{') braces++;
                    else if (c == '}' && braces-- == 0) return;
                }
                Both(c);
                _at++;
            }
        }

        private bool TryReadString()
        {
            int prefix;
            bool verbatim, interpolated;
            if (At(0) == '"') { prefix = 0; verbatim = false; interpolated = false; }
            else if (At(0) == '@' && At(1) == '"') { prefix = 1; verbatim = true; interpolated = false; }
            else if (At(0) == '$' && At(1) == '"') { prefix = 1; verbatim = false; interpolated = true; }
            else if ((At(0) == '$' && At(1) == '@' || At(0) == '@' && At(1) == '$') && At(2) == '"') { prefix = 2; verbatim = true; interpolated = true; }
            else return false;

            _withoutComments.Append(_source, _at, prefix + 1);
            _codeOnly.Append('"');
            _at += prefix + 1;
            while (_at < _source.Length)
            {
                var c = _source[_at];
                if (c == '"' && verbatim && At(1) == '"')
                {
                    Literal(2);
                    continue;
                }
                if (c == '"')
                {
                    Literal(1);
                    break;
                }
                if (!verbatim && c == '\\')
                {
                    Literal(_at + 1 < _source.Length ? 2 : 1);
                    continue;
                }
                if (!verbatim && (c == '\n' || c == '\r')) break;
                if (interpolated && c == '{')
                {
                    if (At(1) == '{')
                    {
                        Literal(2);
                        continue;
                    }
                    _withoutComments.Append('{');
                    _at++;
                    ReadCode(true);
                    if (_at < _source.Length) Literal(1); // the hole's `}`
                    continue;
                }
                Literal(1);
            }
            _codeOnly.Append('"');
            return true;
        }

        private void ReadChar()
        {
            _withoutComments.Append('\'');
            _codeOnly.Append("''");
            _at++;
            while (_at < _source.Length)
            {
                var c = _source[_at];
                if (c == '\n' || c == '\r') return;
                if (c == '\\')
                {
                    Literal(_at + 1 < _source.Length ? 2 : 1);
                    continue;
                }
                Literal(1);
                if (c == '\'') return;
            }
        }

        /// <summary>Copies <paramref name="count"/> characters of a literal to the comment-free view only.</summary>
        private void Literal(int count)
        {
            _withoutComments.Append(_source, _at, count);
            _at += count;
        }

        private void Both(char c)
        {
            _withoutComments.Append(c);
            _codeOnly.Append(c);
        }
    }
}
