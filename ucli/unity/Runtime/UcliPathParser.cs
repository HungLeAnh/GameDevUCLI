using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;

namespace Ucli
{
    internal enum RootKind { None, Type, Instance, GameObject, Asset }

    internal enum SegmentKind { Member, Index, Component, Args }

    /// <summary>One step after the root: .member, [index], :Component or (args).</summary>
    internal readonly struct Segment
    {
        public readonly SegmentKind Kind;
        public readonly string Text;   // member / component name, or the raw args text
        public readonly object Key;    // index key: int or string

        public Segment(SegmentKind kind, string text, object key = null)
        {
            Kind = kind;
            Text = text;
            Key = key;
        }

        public override string ToString()
        {
            switch (Kind)
            {
                case SegmentKind.Member: return "." + Text;
                case SegmentKind.Component: return ":" + Text;
                case SegmentKind.Args: return "(" + Text + ")";
                default: return Key is string ? "[\"" + Key + "\"]" : "[" + Key + "]";
            }
        }
    }

    internal sealed class ParsedPath
    {
        public RootKind Root;
        public string RootText;
        public List<Segment> Segments = new List<Segment>();
    }

    /// <summary>Text to tokens only; resolving belongs to UcliPath.</summary>
    internal static class UcliPathParser
    {
        public static ParsedPath ParseExpression(string expression)
        {
            var text = (expression ?? "").Trim();
            if (text.Length < 2 || text[1] != ':')
                throw new UcliPathException($"expression must start with T:, S:, G: or A: (got '{text}')");
            var root = RootOf(text[0], text);
            var position = 2;
            var rootText = ReadRootText(text, root, ref position);
            if (rootText.Length == 0)
                throw new UcliPathException($"missing name after '{text.Substring(0, 2)}'");
            return new ParsedPath { Root = root, RootText = rootText, Segments = ReadSegments(text, position) };
        }

        /// <summary>A member path relative to an object the caller already holds: "transform.position.x".</summary>
        public static ParsedPath ParseRelative(string path)
        {
            var text = (path ?? "").Trim();
            if (text.Length > 0 && (char.IsLetter(text[0]) || text[0] == '_')) text = "." + text;
            return new ParsedPath { Root = RootKind.None, RootText = "", Segments = ReadSegments(text, 0) };
        }

        private static RootKind RootOf(char prefix, string text)
        {
            switch (prefix)
            {
                case 'T': return RootKind.Type;
                case 'S': return RootKind.Instance;
                case 'G': return RootKind.GameObject;
                case 'A': return RootKind.Asset;
                default: throw new UcliPathException($"unknown root '{prefix}:' in '{text}' (use T:, S:, G: or A:)");
            }
        }

        private static string ReadRootText(string text, RootKind root, ref int position)
        {
            if (position < text.Length && text[position] == '"') return ReadQuoted(text, ref position);
            var terminators = root == RootKind.GameObject ? ".[:" : root == RootKind.Asset ? ":[" : "[:(";
            var start = position;
            while (position < text.Length && terminators.IndexOf(text[position]) < 0) position++;
            return text.Substring(start, position - start).Trim();
        }

        private static List<Segment> ReadSegments(string text, int position)
        {
            var segments = new List<Segment>();
            while (position < text.Length)
            {
                switch (text[position])
                {
                    case '.':
                        position++;
                        segments.Add(new Segment(SegmentKind.Member, ReadIdentifier(text, ref position)));
                        break;
                    case '[':
                        segments.Add(ReadIndex(text, ref position));
                        break;
                    case ':':
                        position++;
                        segments.Add(new Segment(SegmentKind.Component, ReadQualifiedName(text, ref position)));
                        break;
                    case '(':
                        segments.Add(new Segment(SegmentKind.Args, ReadBalanced(text, ref position, '(', ')')));
                        break;
                    default:
                        throw new UcliPathException($"unexpected '{text[position]}' at position {position} in '{text}'");
                }
            }
            return segments;
        }

        private static string ReadIdentifier(string text, ref int position)
        {
            var start = position;
            while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] == '_')) position++;
            if (position == start) throw new UcliPathException($"expected a member name at position {start} in '{text}'");
            return text.Substring(start, position - start);
        }

        private static string ReadQualifiedName(string text, ref int position)
        {
            var start = position;
            while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] == '_' || text[position] == '.')) position++;
            if (position == start) throw new UcliPathException($"expected a component type after ':' in '{text}'");
            return text.Substring(start, position - start);
        }

        private static Segment ReadIndex(string text, ref int position)
        {
            var inner = ReadBalanced(text, ref position, '[', ']').Trim();
            if (inner.StartsWith("\""))
            {
                try { return new Segment(SegmentKind.Index, null, JsonConvert.DeserializeObject<string>(inner)); }
                catch (JsonException) { throw new UcliPathException($"bad string key [{inner}]"); }
            }
            if (int.TryParse(inner, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                return new Segment(SegmentKind.Index, null, index);
            throw new UcliPathException($"index must be an integer or a \"string key\", got [{inner}]");
        }

        private static string ReadQuoted(string text, ref int position)
        {
            var start = position;
            SkipString(text, ref position);
            try { return JsonConvert.DeserializeObject<string>(text.Substring(start, position - start)); }
            catch (JsonException) { throw new UcliPathException($"bad quoted name in '{text}'"); }
        }

        /// <summary>Returns the text between the opener at `position` and its matching closer; string literals may contain brackets.</summary>
        private static string ReadBalanced(string text, ref int position, char opener, char closer)
        {
            var start = position + 1;
            var depth = 0;
            while (position < text.Length)
            {
                var c = text[position];
                if (c == '"') { SkipString(text, ref position); continue; }
                if (c == opener) depth++;
                else if (c == closer && --depth == 0)
                {
                    var inner = text.Substring(start, position - start);
                    position++;
                    return inner;
                }
                position++;
            }
            throw new UcliPathException($"missing '{closer}' in '{text}'");
        }

        private static void SkipString(string text, ref int position)
        {
            position++; // opening quote
            while (position < text.Length && text[position] != '"')
                position += text[position] == '\\' ? 2 : 1;
            if (position >= text.Length) throw new UcliPathException($"unterminated string in '{text}'");
            position++; // closing quote
        }
    }
}
