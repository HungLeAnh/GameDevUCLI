using System;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>Secrets never leave the bridge in a `gen` reply: known key values and credential-looking text are blanked.</summary>
    public class SecretScrubberTests
    {
        private const string Secret = "made-up-secret-7f3a91c2";
        private static readonly string[] Secrets = { Secret };

        [Test]
        public void AKnownKeyIsBlankedWhereverItAppears()
        {
            var text = SecretScrubber.Scrub($"fal submit failed (status=401): key '{Secret}' rejected; {Secret}", Secrets);

            StringAssert.DoesNotContain(Secret, text);
            Assert.AreEqual("fal submit failed (status=401): key '[redacted]' rejected; [redacted]", text);
        }

        [TestCase("Authorization: Bearer abcd1234efgh5678ijkl")]
        [TestCase("Authorization: Key 0a1b2c3d-4e5f-6789:abcdef0123456789")]
        [TestCase("authorization: token 9f8e7d6c5b4a39281706")]
        public void AnAuthHeaderValueIsBlankedEvenWhenItsKeyIsUnknown(string header)
        {
            var text = SecretScrubber.Scrub("request echoed " + header + " back", null);

            StringAssert.Contains("[redacted]", text);
            StringAssert.DoesNotContain(header.Substring(header.LastIndexOf(' ') + 1), text);
        }

        [Test]
        public void ACredentialInAUrlQueryIsBlanked()
        {
            var text = SecretScrubber.Scrub("GET https://x.example/v1?api_key=abc123def456&q=cube failed", null);

            Assert.AreEqual("GET https://x.example/v1?api_key=[redacted]&q=cube failed", text);
        }

        [TestCase("No API key configured for 'fal'.")]
        [TestCase("Key configured for openrouter")]
        [TestCase("Token count 3 of 24")]
        [TestCase("Image generated: Assets/Generated/Images/red_cube.png")]
        public void OrdinaryTextIsLeftAlone(string text)
        {
            Assert.AreEqual(text, SecretScrubber.Scrub(text, new[] { "abc", "" }));
        }

        [Test]
        public void AKeyThatContainsAnotherIsBlankedWhole()
        {
            var text = SecretScrubber.Scrub("x longsecret-0001-extra y", new[] { "longsecret-0001", "longsecret-0001-extra" });

            Assert.AreEqual("x [redacted] y", text);
        }

        [Test]
        public void EveryStringInReplyDataIsScrubbedWithoutChangingTheOriginal()
        {
            var data = new JObject { ["error"] = "bad " + Secret, ["nested"] = new JArray(new JObject { ["k"] = Secret }), ["n"] = 3 };

            var scrubbed = SecretScrubber.Scrub(data, Secrets);

            StringAssert.DoesNotContain(Secret, scrubbed.ToString());
            Assert.AreEqual(3, (int)scrubbed["n"]);
            StringAssert.Contains(Secret, data.ToString(), "the input is copied, not changed");
        }

        [Test]
        public void AFailedResultKeepsItsShapeAndLosesTheKey()
        {
            var result = SecretScrubber.Scrub(UcliToolResult.Fail("401 for " + Secret, new JObject { ["state"] = "failed" }), Secrets);

            Assert.IsFalse(result.IsSuccess);
            Assert.AreEqual("401 for [redacted]", result.Error);
            Assert.AreEqual("failed", (string)result.Data["state"]);
        }

        [Test]
        public void APendingResultKeepsItsJob()
        {
            var result = SecretScrubber.Scrub(UcliToolResult.Pending("j1", "gen.image-status", 2.0, new JObject { ["job_id"] = "j1" }, "Image running " + Secret), Secrets);

            Assert.AreEqual("j1", result.PendingJob.JobId);
            Assert.AreEqual("gen.image-status", result.PendingJob.PollType);
            Assert.AreEqual(2.0, result.PendingJob.IntervalS);
            Assert.AreEqual("Image running [redacted]", result.Message);
        }

        [Test]
        public void AnExceptionBecomesAScrubbedToolError()
        {
            var result = SecretScrubber.FromException(new InvalidOperationException("Bearer " + Secret + " refused"), Secrets);

            Assert.IsFalse(result.IsSuccess);
            StringAssert.DoesNotContain(Secret, result.Error);
        }

        [Test]
        public void AKeyIsBlankedInItsJsonEscapedForm()
        {
            const string key = "abc/def+ghi/123456";

            var scrubbed = SecretScrubber.Scrub("{\"echo\":\"abc\\/def+ghi\\/123456\"}", new[] { key });

            Assert.AreEqual("{\"echo\":\"[redacted]\"}", scrubbed);
        }

        [TestCase("https://x.example/?k=abc%2Fdef%2Bghi%2F123456&y=1")]
        [TestCase("https://x.example/?k=abc%2fdef%2bghi%2f123456&y=1")]
        public void AKeyIsBlankedInItsUrlEncodedForm(string text)
        {
            const string key = "abc/def+ghi/123456";

            var scrubbed = SecretScrubber.Scrub(text, new[] { key });

            Assert.AreEqual("https://x.example/?k=[redacted]&y=1", scrubbed);
        }
    }
}
