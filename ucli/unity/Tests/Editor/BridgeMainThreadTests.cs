using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Ucli.Editor.Bridge;
using UnityEngine;
using UnityEngine.TestTools;
using static Ucli.Tests.AgentWire;

namespace Ucli.Tests
{
    /// <summary>The bridge's one FIFO queue to the main thread, drained by the test as the Editor's update would.</summary>
    public class BridgeMainThreadTests
    {
        /// <summary>Records what is posted to it instead of running it on a loop.</summary>
        private sealed class RecordingContext : SynchronizationContext
        {
            public readonly List<SendOrPostCallback> Posted = new List<SendOrPostCallback>();

            public override void Post(SendOrPostCallback callback, object state)
            {
                lock (Posted) Posted.Add(callback);
            }
        }

        [Test]
        public void PostedWorkRunsInTheOrderItWasPosted()
        {
            var mainThread = new BridgeMainThread(null);
            var ran = new List<int>();
            for (var i = 0; i < 5; i++)
            {
                var item = i;
                mainThread.Post(() => ran.Add(item));
            }

            mainThread.DrainFromUpdate();

            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4 }, ran);
        }

        [Test]
        public void WorkPostedFromOtherThreadsRunsOnTheDrainingThread()
        {
            var mainThread = new BridgeMainThread(null);
            var drainingThread = Thread.CurrentThread.ManagedThreadId;
            var ranOn = new List<int>();
            Task.WaitAll(
                Task.Run(() => mainThread.Post(() => ranOn.Add(Thread.CurrentThread.ManagedThreadId))),
                Task.Run(() => mainThread.Post(() => ranOn.Add(Thread.CurrentThread.ManagedThreadId))));

            mainThread.DrainFromUpdate();

            CollectionAssert.AreEqual(new[] { drainingThread, drainingThread }, ranOn);
        }

        [Test]
        public void NothingRunsBeforeTheQueueIsDrained()
        {
            var mainThread = new BridgeMainThread(null);
            var ran = false;

            mainThread.Post(() => ran = true);

            Assert.IsFalse(ran);
        }

        [Test]
        public void AThrowingWorkItemIsLoggedAndTheRestStillRuns()
        {
            var mainThread = new BridgeMainThread(null);
            var ran = new List<string>();
            mainThread.Post(() => ran.Add("before"));
            mainThread.Post(() => throw new InvalidOperationException("kaput"));
            mainThread.Post(() => ran.Add("after"));
            LogAssert.Expect(LogType.Exception, new Regex("kaput"));

            mainThread.DrainFromUpdate();

            CollectionAssert.AreEqual(new[] { "before", "after" }, ran);
        }

        [Test]
        public void DrainingFromInsideAWorkItemRunsNothingOutOfOrder()
        {
            var mainThread = new BridgeMainThread(null);
            var ran = new List<string>();
            mainThread.Post(() =>
            {
                mainThread.DrainFromUpdate(); // e.g. a handler that pumps the Editor loop
                ran.Add("first");
            });
            mainThread.Post(() => ran.Add("second"));

            mainThread.DrainFromUpdate();

            CollectionAssert.AreEqual(new[] { "first", "second" }, ran);
        }

        [Test]
        public void PostAsksTheCapturedContextToDrain()
        {
            var context = new RecordingContext();
            var mainThread = new BridgeMainThread(context);
            var ran = false;

            mainThread.Post(() => ran = true);

            Assert.AreEqual(1, context.Posted.Count);
            context.Posted[0](null);
            Assert.IsTrue(ran);
        }

        [Test]
        public void PostingFromAPoolThreadWithoutAContextDoesNotThrow()
        {
            var mainThread = new BridgeMainThread(null);

            Assert.IsTrue(Task.Run(() => mainThread.Post(() => { })).Wait(IoTimeoutMs));
        }
    }
}
