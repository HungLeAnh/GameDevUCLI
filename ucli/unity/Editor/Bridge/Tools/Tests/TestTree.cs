using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The test tree as `test list` shows it: its leaves with their path, filtered by name.</summary>
    internal static class TestTree
    {
        /// <summary>Tests in the tree: nodes without children (an empty suite counts as one).</summary>
        public static int CountLeaves(TestNode node) => node.Children.Count == 0 ? 1 : node.Children.Sum(CountLeaves);

        /// <summary>`{name, full_name, path, mode}` per leaf in tree order, each full name once.</summary>
        public static List<JObject> Leaves(TestNode root, string mode)
        {
            var items = new List<JObject>();
            Collect(root, mode, new List<string>(), new HashSet<string>(StringComparer.Ordinal), items);
            return items;
        }

        /// <summary>The items whose name or full name contains <paramref name="filter"/> (any case); all of them without a filter.</summary>
        public static List<JObject> Matching(IEnumerable<JObject> items, string filter) =>
            string.IsNullOrEmpty(filter)
                ? items.ToList()
                : items.Where(item => Contains(item, "name", filter) || Contains(item, "full_name", filter)).ToList();

        private static void Collect(TestNode node, string mode, List<string> path, HashSet<string> seen, List<JObject> items)
        {
            var named = !string.IsNullOrEmpty(node.Name);
            if (named) path.Add(node.Name);
            if (node.Children.Count == 0)
            {
                var fullName = string.IsNullOrEmpty(node.FullName) ? node.Name ?? "" : node.FullName;
                if (fullName.Length > 0 && seen.Add(fullName))
                {
                    items.Add(new JObject
                    {
                        ["name"] = node.Name ?? fullName,
                        ["full_name"] = fullName,
                        ["path"] = path.Count > 0 ? string.Join("/", path) : fullName,
                        ["mode"] = mode,
                    });
                }
            }
            else
            {
                foreach (var child in node.Children) Collect(child, mode, path, seen, items);
            }
            if (named) path.RemoveAt(path.Count - 1);
        }

        private static bool Contains(JObject item, string key, string filter) =>
            ((string)item[key] ?? "").IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
