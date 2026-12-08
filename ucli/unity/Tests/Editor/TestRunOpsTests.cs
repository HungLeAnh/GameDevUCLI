using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>
    /// `test.run` with a dirty scene that is not ucli's own must be refused before anything is saved or started. Slice 4's runs
    /// saved a developer's scene; TestRunGuardTests covers the rule, this covers that TestRunOps.Run actually applies it
    /// (through the overload that takes the store, the open scenes and the saver).
    /// </summary>
    public class TestRunOpsTests
    {
        private TestJobStore _store;
        private string _key;
        private List<OpenSceneInfo> _saved;

        [SetUp]
        public void NewStore()
        {
            _key = "Ucli.Tests.TestRunOps." + Guid.NewGuid().ToString("N");
            _store = new TestJobStore(_key);
            _saved = null;
        }

        [TearDown]
        public void ForgetStore() => _store.Clear();

        private UcliToolResult Run(params OpenSceneInfo[] scenes) =>
            TestRunOps.Run(new JObject(), _store, scenes, toSave => _saved = new List<OpenSceneInfo>(toSave));

        [Test]
        public void ADirtyDeveloperSceneRefusesTheRunAndNothingIsSavedOrStarted()
        {
            var result = Run(new OpenSceneInfo("Assets/Game/Main.unity", true), new OpenSceneInfo("Assets/__ucli_live/Live.unity", true));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("Assets/Game/Main.unity", result.Error);
            Assert.IsNull(_saved, "the saver ran although the run was refused");
            Assert.IsFalse(_store.IsRunning, "a job was started although the run was refused");
        }

        [Test]
        public void ADirtyUntitledSceneRefusesTheRunToo()
        {
            var result = Run(new OpenSceneInfo("", true));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains("untitled", result.Error);
            Assert.IsNull(_saved);
            Assert.IsFalse(_store.IsRunning);
        }

        [Test]
        public void ARunningJobAnswersRetryLaterBeforeTheScenesAreLookedAt()
        {
            _store.Start("EditMode", 0);

            var result = Run(new OpenSceneInfo("Assets/Game/Main.unity", true));

            Assert.IsFalse(result.IsSuccess);
            StringAssert.Contains(RefreshOps.TestsRunning, result.Error);
            Assert.IsNull(_saved);
        }
    }
}
