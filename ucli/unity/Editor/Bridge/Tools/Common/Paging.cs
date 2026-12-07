using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// One page of a list: `{items, cursor, nextCursor, totalCount, pageSize, hasMore}` (the paged replies' shape, e.g. the
    /// test/list golden). The cursor is the index of the page's first item; `nextCursor` is null on the last page.
    /// </summary>
    internal static class Paging
    {
        public const int DefaultPageSize = 50;
        public const int MaxPageSize = 200;

        /// <summary>A positive <paramref name="requested"/> size capped at <paramref name="max"/>; anything else gives <paramref name="fallback"/>.</summary>
        public static int PageSize(int? requested, int fallback, int max) =>
            requested.HasValue && requested.Value > 0 ? Math.Min(requested.Value, max) : fallback;

        public static JObject Page(IReadOnlyList<JToken> all, int cursor, int pageSize)
        {
            var total = all.Count;
            var start = Math.Max(0, Math.Min(cursor, total));
            var end = Math.Min(start + pageSize, total);
            var items = new JArray();
            for (var i = start; i < end; i++) items.Add(all[i]);
            int? next = end < total ? end : (int?)null;
            return new JObject
            {
                ["items"] = items,
                ["cursor"] = start,
                ["nextCursor"] = next,
                ["totalCount"] = total,
                ["pageSize"] = pageSize,
                ["hasMore"] = next.HasValue,
            };
        }

        /// <summary>An int from a param that may be a number or a numeric string; null when it is neither.</summary>
        public static int? IntOf(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return null;
            if (token.Type == JTokenType.Integer) return (int)token;
            return int.TryParse(token.ToString(), out var value) ? value : (int?)null;
        }
    }
}
