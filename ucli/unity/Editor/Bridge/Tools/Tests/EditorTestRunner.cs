using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The Editor's Test Runner API, with <see cref="TestRunListener"/> registered on every domain load.</summary>
    [InitializeOnLoad]
    internal static class EditorTestRunner
    {
        static EditorTestRunner()
        {
            Api = ScriptableObject.CreateInstance<TestRunnerApi>();
            Api.hideFlags = HideFlags.HideAndDontSave;
            Api.RegisterCallbacks(new TestRunListener());
        }

        public static TestRunnerApi Api { get; }
    }
}
