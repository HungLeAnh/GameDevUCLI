using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// Library reads in flight (`gen import-search`, `gen import-preview`). A handler cannot wait on HTTP, so a read that
    /// has not answered yet is handed back as pending under an id, and the client polls the same wire type with that
    /// `job_id`. Memory only: a domain reload forgets them (they are free to repeat).
    /// </summary>
    internal sealed class GenQueryStore
    {
        public const int MaxKept = 20;

        private static GenQueryStore _session;

        private readonly Dictionary<string, Task<UcliToolResult>> _queries = new Dictionary<string, Task<UcliToolResult>>();
        private readonly List<string> _order = new List<string>();

        public static GenQueryStore Session
        {
            get => _session ?? (_session = new GenQueryStore());
            set => _session = value; // tests swap in their own and null it afterwards
        }

        public string Add(Task<UcliToolResult> query)
        {
            var id = Guid.NewGuid().ToString("N");
            _queries[id] = query;
            _order.Add(id);
            foreach (var old in _order.Take(Math.Max(0, _order.Count - MaxKept)).ToList())
            {
                _order.Remove(old);
                _queries.Remove(old);
            }
            return id;
        }

        public bool TryGet(string id, out Task<UcliToolResult> query) =>
            _queries.TryGetValue(id ?? string.Empty, out query);

        /// <summary>Forgets a read once its answer has been handed out.</summary>
        public void Remove(string id)
        {
            if (id == null) return;
            _queries.Remove(id);
            _order.Remove(id);
        }
    }
}
