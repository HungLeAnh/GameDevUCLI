using System;
using System.Collections.Generic;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>`close`: answers first, then the Editor exits after a short delay so the reply reaches the client.</summary>
    public class CloseOpsTests
    {
        [Test]
        public void CloseAnswersAtOnceAndSchedulesTheExitInsteadOfExitingInTheHandler()
        {
            var scheduled = new List<Action>();
            var exits = 0;

            var result = CloseOps.Run(action => scheduled.Add(action), () => exits++);

            Assert.IsTrue(result.IsSuccess, result.Error);
            Assert.AreEqual("Editor closing.", result.Message);
            Assert.AreEqual(0, exits);
            Assert.AreEqual(1, scheduled.Count);

            scheduled[0]();

            Assert.AreEqual(1, exits);
        }
    }
}
