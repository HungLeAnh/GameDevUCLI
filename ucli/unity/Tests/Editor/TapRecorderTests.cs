using System.Linq;
using NUnit.Framework;

namespace Ucli.Tests
{
    public class TapRecorderTests : UiTestBase
    {
        private TapRecorder _recorder;

        [SetUp]
        public void StartRecording()
        {
            _recorder = new TapRecorder();
            _recorder.Start(now: 100f);
        }

        private static string[] Lines(string script) => script.Split('\n').Where(l => l.Length > 0).ToArray();

        [Test]
        public void ARecordedTapBecomesAClickLine()
        {
            _recorder.RecordClick("\"CLAIM\"", now: 100.5f);

            CollectionAssert.AreEqual(new[] { "click \"CLAIM\"" }, Lines(_recorder.Stop()));
        }

        [Test]
        public void AGapOverOneAndAHalfSecondsAddsAWaitUiBeforeTheClick()
        {
            _recorder.RecordClick("\"A\"", now: 100.5f);
            _recorder.RecordClick("\"B\"", now: 102.1f);

            CollectionAssert.AreEqual(new[] { "click \"A\"", "wait-ui \"B\"", "click \"B\"" }, Lines(_recorder.Stop()));
        }

        [Test]
        public void AGapOfExactlyOneAndAHalfSecondsAddsNoWait()
        {
            _recorder.RecordClick("\"A\"", now: 101.5f);

            CollectionAssert.AreEqual(new[] { "click \"A\"" }, Lines(_recorder.Stop()));
        }

        [Test]
        public void TheFirstTapIsMeasuredFromTheMomentRecordingStarted()
        {
            _recorder.RecordClick("\"A\"", now: 104f);

            CollectionAssert.AreEqual(new[] { "wait-ui \"A\"", "click \"A\"" }, Lines(_recorder.Stop()));
        }

        [Test]
        public void StopWithoutTapsGivesAnEmptyScriptAndEndsRecording()
        {
            var script = _recorder.Stop();

            Assert.AreEqual("", script);
            Assert.IsFalse(_recorder.IsRecording);
        }

        [Test]
        public void TapsAfterStopAreIgnored()
        {
            _recorder.Stop();
            _recorder.RecordClick("\"A\"", now: 101f);

            Assert.AreEqual("", _recorder.Stop());
        }

        [Test]
        public void TheTargetIsTheLabelWhenItIsUnique()
        {
            var canvas = MakeCanvas("Popup");
            MakeButton(canvas, "Btn_Claim", "CLAIM");
            MakeButton(canvas, "Btn_Close", "CLOSE");
            var scan = Scan();

            Assert.AreEqual("\"CLAIM\"", TapRecorder.TargetFor(scan, scan.Elements.Single(e => e.Name == "Btn_Claim")));
        }

        [Test]
        public void TheTargetFallsBackToTheNameWhenTheLabelIsShared()
        {
            var canvas = MakeCanvas("Popup");
            MakeButton(canvas, "Btn_A", "OK");
            MakeButton(canvas, "Btn_B", "OK");
            var scan = Scan();

            Assert.AreEqual("\"Btn_B\"", TapRecorder.TargetFor(scan, scan.Elements.Single(e => e.Name == "Btn_B")));
        }

        [Test]
        public void TheTargetFallsBackToThePathWhenLabelAndNameAreShared()
        {
            var first = MakeCanvas("First");
            var second = MakeCanvas("Second");
            MakeButton(first, "Btn", "OK");
            MakeButton(second, "Btn", "OK");
            var scan = Scan();

            var target = TapRecorder.TargetFor(scan, scan.Elements.Single(e => e.Name == "Btn" && e.CanvasRoot == "Second"));

            Assert.AreEqual("\"/Second/Btn\"", target);
        }

        [Test]
        public void ALabelWithDoubleQuotesIsSingleQuoted()
        {
            Assert.AreEqual("'Say \"hi\"'", TapRecorder.Quote("Say \"hi\""));
        }

        [Test]
        public void ALabelWithBothQuoteKindsEscapesTheDoubleQuotes()
        {
            Assert.AreEqual("\"it's \\\"x\\\"\"", TapRecorder.Quote("it's \"x\""));
        }
    }
}
