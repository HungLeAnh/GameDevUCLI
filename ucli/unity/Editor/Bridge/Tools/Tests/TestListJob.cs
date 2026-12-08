using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor.TestTools.TestRunner.Api;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// One `test list` request while the Test Runner builds its test trees (one mode after the other): the modes asked
    /// for, the page wanted, and the leaves of each tree received so far.
    /// </summary>
    internal sealed class TestListJob
    {
        private readonly List<TestMode> _modes;
        private readonly Dictionary<TestMode, List<JObject>> _leaves = new Dictionary<TestMode, List<JObject>>();

        public TestListJob(string id, IEnumerable<TestMode> modes, string filter, int cursor, int pageSize, long startedMs)
        {
            Id = id;
            _modes = modes.ToList();
            Filter = filter;
            Cursor = cursor;
            PageSize = pageSize;
            StartedMs = startedMs;
        }

        public string Id { get; }

        public string Filter { get; }

        public int Cursor { get; }

        public int PageSize { get; }

        public long StartedMs { get; }

        public bool IsDone => _modes.All(_leaves.ContainsKey);

        /// <summary>The first mode whose tree has not arrived yet; null when every one has.</summary>
        public TestMode? NextMode => _modes.Where(mode => !_leaves.ContainsKey(mode)).Select(mode => (TestMode?)mode).FirstOrDefault();

        public void Received(TestMode mode, TestNode root) =>
            _leaves[mode] = root == null ? new List<JObject>() : TestTree.Leaves(root, mode.ToString());

        public UcliToolResult Page()
        {
            var all = _modes.SelectMany(mode => _leaves[mode]);
            var matching = TestTree.Matching(all, Filter);
            var page = Paging.Page(matching.Cast<JToken>().ToList(), Cursor, PageSize);
            var shown = page["items"].Count();
            var message = string.IsNullOrEmpty(Filter)
                ? $"Retrieved {shown} of {matching.Count} tests (cursor {page["cursor"]})"
                : $"Retrieved {shown} of {matching.Count} tests matching '{Filter}' (cursor {page["cursor"]})";
            return UcliToolResult.Ok(page, message);
        }
    }
}
