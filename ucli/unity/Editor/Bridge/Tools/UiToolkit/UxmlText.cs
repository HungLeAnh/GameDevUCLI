using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>Plain-text handling of UXML documents: validation, the root's `editor-extension-mode`, and where a `Style` link goes.</summary>
    internal static class UxmlText
    {
        public const string EditorExtensionMode = "editor-extension-mode";
        public const string UxmlNamespace = "UnityEngine.UIElements";

        /// <summary>
        /// Null when the text is well-formed XML with a root element; else why not. The prefixes `ui`, `uie`, `engine` and
        /// `editor` need no declaration (Unity reads them without). Non-fatal findings are added to <paramref name="warnings"/>.
        /// </summary>
        public static string Validate(string contents, List<string> warnings)
        {
            if (string.IsNullOrWhiteSpace(contents)) return "UXML content is empty.";
            var names = new NameTable();
            var namespaces = new XmlNamespaceManager(names);
            namespaces.AddNamespace("ui", UxmlNamespace);
            namespaces.AddNamespace("uie", "UnityEditor.UIElements");
            namespaces.AddNamespace("engine", UxmlNamespace);
            namespaces.AddNamespace("editor", "UnityEditor.UIElements");
            var context = new XmlParserContext(names, namespaces, null, XmlSpace.Default);
            string root = null;
            try
            {
                using (var reader = XmlReader.Create(new StringReader(contents), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }, context))
                {
                    while (reader.Read())
                    {
                        if (reader.NodeType == XmlNodeType.Element && root == null) root = reader.LocalName;
                    }
                }
            }
            catch (XmlException ex)
            {
                return $"Malformed XML at line {ex.LineNumber}, position {ex.LinePosition}: {ex.Message}";
            }
            if (root == null) return "UXML content has no root element.";
            if (root != "UXML") warnings.Add($"Root element is <{root}>, expected <UXML> or <ui:UXML>.");
            if (!contents.Contains(UxmlNamespace)) warnings.Add("Missing namespace declaration xmlns:ui=\"UnityEngine.UIElements\". UI Builder may fail to open this file.");
            return null;
        }

        /// <summary>The text with `editor-extension-mode="False"` added to the root element when it has no such attribute (UI Builder will not open the file without it).</summary>
        public static string WithEditorExtensionMode(string contents)
        {
            if (contents.Contains(EditorExtensionMode)) return contents;
            var start = contents.IndexOf("<ui:UXML", StringComparison.Ordinal);
            if (start < 0) start = contents.IndexOf("<UXML", StringComparison.Ordinal);
            if (start < 0) return contents;
            var close = contents.IndexOf('>', start);
            if (close < 0) return contents;
            var insertAt = contents[close - 1] == '/' ? close - 1 : close;
            return contents.Substring(0, insertAt) + " " + EditorExtensionMode + "=\"False\"" + contents.Substring(insertAt);
        }

        /// <summary>The index just after the root element's opening tag; -1 when there is no root or it is self-closing. A root named inside an XML comment is skipped.</summary>
        public static int BodyStart(string contents)
        {
            var from = 0;
            while (true)
            {
                var index = contents.IndexOf("<ui:UXML", from, StringComparison.OrdinalIgnoreCase);
                if (index < 0) index = contents.IndexOf("<UXML", from, StringComparison.OrdinalIgnoreCase);
                if (index < 0) return -1;
                var comment = contents.LastIndexOf("<!--", index, StringComparison.Ordinal);
                if (comment >= 0)
                {
                    var commentEnd = contents.IndexOf("-->", comment + 4, StringComparison.Ordinal);
                    if (commentEnd >= 0 && commentEnd + 3 > index)
                    {
                        from = commentEnd + 3;
                        continue;
                    }
                }
                var close = contents.IndexOf('>', index);
                if (close < 0 || (close > 0 && contents[close - 1] == '/')) return -1;
                return close + 1;
            }
        }

        /// <summary>True when the document already has a `Style` element for the stylesheet.</summary>
        public static bool LinksStylesheet(string contents, string stylesheetPath) =>
            contents.Contains($"src=\"{stylesheetPath}\"") || contents.Contains($"src=\"project://database/{stylesheetPath}\"");

        /// <summary>The text with a `Style` element for the stylesheet as the root's first child; null when the document has no usable root.</summary>
        public static string WithStylesheet(string contents, string stylesheetPath)
        {
            var at = BodyStart(contents);
            return at < 0 ? null : contents.Insert(at, $"\n    <ui:Style src=\"project://database/{stylesheetPath}\" />");
        }
    }
}
