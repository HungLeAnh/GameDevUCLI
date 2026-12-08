using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>`menu list|run`: the Editor's menu items declared with [MenuItem], and running one by its path.</summary>
    internal static class MenuOps
    {
        private static readonly HashSet<string> Blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "File/Quit" };

        /// <summary>`search` (case-insensitive substring), `refresh` (accepted; the list is always read fresh) -> sorted distinct paths.</summary>
        public static UcliToolResult List(JObject p)
        {
            var search = ParamReader.TextOf(p, "search");
            var items = TypeCache.GetMethodsWithAttribute<MenuItem>()
                .SelectMany(method => method.GetCustomAttributes(typeof(MenuItem), false).OfType<MenuItem>().Select(attribute => attribute.menuItem))
                .Where(path => !string.IsNullOrEmpty(path))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(path => path, StringComparer.Ordinal)
                .Where(path => string.IsNullOrEmpty(search) || path.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();
            return UcliToolResult.Ok(new JArray(items), $"Retrieved {items.Count} menu items");
        }

        /// <summary>`menu_path` -> runs it through <paramref name="execute"/> (the Editor's `ExecuteMenuItem`). `File/Quit` is blocked.</summary>
        public static UcliToolResult Run(JObject p, Func<string, bool> execute)
        {
            var path = ParamReader.TextOf(p, "menu_path") ?? ParamReader.TextOf(p, "menuPath");
            if (string.IsNullOrWhiteSpace(path)) return UcliToolResult.Fail("Required parameter 'menu_path' is missing or empty.");
            if (Blocked.Contains(path)) return UcliToolResult.Fail($"Execution of menu item '{path}' is blocked for safety reasons.");
            bool executed;
            try
            {
                executed = execute(path);
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Error setting up execution for menu item '{path}': {ex.Message}");
            }
            return executed
                ? UcliToolResult.Ok(null, $"Attempted to execute menu item: '{path}'. Check Unity logs for confirmation or errors.")
                : UcliToolResult.Fail($"Failed to execute menu item '{path}'. It might be invalid, disabled, or context-dependent.");
        }
    }
}
