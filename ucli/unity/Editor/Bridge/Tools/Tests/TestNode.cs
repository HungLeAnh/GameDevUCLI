using System.Collections.Generic;
using System.Linq;
using UnityEditor.TestTools.TestRunner.Api;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>A node of the Test Runner's test tree (suite or test), copied out of its adaptor so the tree logic is plain.</summary>
    internal sealed class TestNode
    {
        public TestNode(string name, string fullName, IReadOnlyList<TestNode> children)
        {
            Name = name;
            FullName = fullName;
            Children = children ?? new TestNode[0];
        }

        public string Name { get; }

        public string FullName { get; }

        /// <summary>Empty for a test, and for a suite the run's filter left empty.</summary>
        public IReadOnlyList<TestNode> Children { get; }

        public static TestNode From(ITestAdaptor test)
        {
            var children = test.HasChildren && test.Children != null ? test.Children.Select(From).ToList() : new List<TestNode>();
            return new TestNode(test.Name, test.FullName, children);
        }
    }
}
