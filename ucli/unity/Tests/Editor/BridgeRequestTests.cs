using NUnit.Framework;
using Ucli.Editor.Bridge;

namespace Ucli.Tests
{
    /// <summary>
    /// A request that times out tells the client whether its handler had started: before, it never runs (the client may
    /// send it again); after, it may have run (the client exits 3 instead of running it twice).
    /// </summary>
    public class BridgeRequestTests
    {
        [Test]
        public void ARequestThatExpiresBeforeItStartsNeverStartsAndSaysItWaitedForTheMainThread()
        {
            var request = new BridgeRequest("x", null);

            request.Expire(150);

            Assert.IsFalse(request.TryStart());
            StringAssert.Contains("\"timed out after 150 ms waiting for the Editor's main thread (is a modal dialog open?)\"", request.Reply.Result);
        }

        [Test]
        public void ARequestThatExpiresAfterItStartedMayHaveRun()
        {
            var request = new BridgeRequest("x", null);

            Assert.IsTrue(request.TryStart());
            request.Expire(150);

            StringAssert.Contains("\"timed out after 150 ms while the request was running on the Editor's main thread; it may have run\"",
                request.Reply.Result);
        }

        [Test]
        public void AnAnsweredRequestCannotStartAgain()
        {
            var request = new BridgeRequest("x", null);
            request.Complete(null);

            Assert.IsFalse(request.TryStart());
        }
    }
}
