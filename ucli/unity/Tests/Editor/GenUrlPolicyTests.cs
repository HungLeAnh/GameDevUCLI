using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>Where a key may be sent and which result files may land in the project.</summary>
    public class GenUrlPolicyTests
    {
        [Test]
        public void AKeyGoesOnlyToTheProvidersHostOverHttps()
        {
            Assert.IsNull(GenUrlPolicy.CheckCredentialedUrl("https://queue.fal.run/fal-ai/flux-2/requests/1/status", "queue.fal.run"));
            Assert.IsNotNull(GenUrlPolicy.CheckCredentialedUrl("http://queue.fal.run/x", "queue.fal.run"));
            Assert.IsNotNull(GenUrlPolicy.CheckCredentialedUrl("https://evil.example/queue.fal.run", "queue.fal.run"));
            Assert.IsNotNull(GenUrlPolicy.CheckCredentialedUrl("https://queue.fal.run.evil.example/x", "queue.fal.run"));
            Assert.IsNotNull(GenUrlPolicy.CheckCredentialedUrl("file:///C:/secrets", "queue.fal.run"));
            Assert.IsNotNull(GenUrlPolicy.CheckCredentialedUrl("not a url", "queue.fal.run"));
        }

        [Test]
        public void ARefusalDoesNotEchoTheWholeUrl()
        {
            var error = GenUrlPolicy.CheckCredentialedUrl("https://evil.example/x?token=abc", "api.meshy.ai");

            StringAssert.DoesNotContain("token=abc", error);
        }

        [Test]
        public void ResultsAreDownloadedOnlyOverHttps()
        {
            Assert.IsNull(GenUrlPolicy.CheckDownloadUrl("https://v3.fal.media/files/x.png"));
            Assert.IsNotNull(GenUrlPolicy.CheckDownloadUrl("http://v3.fal.media/files/x.png"));
            Assert.IsNotNull(GenUrlPolicy.CheckDownloadUrl("file:///etc/passwd"));
            Assert.IsNotNull(GenUrlPolicy.CheckDownloadUrl("ftp://x/y.png"));
        }

        [TestCase("image", "png", true)]
        [TestCase("image", ".JPG", true)]
        [TestCase("audio", "wav", true)]
        [TestCase("model", "glb", true)]
        [TestCase("marketplace", "zip", true)]
        [TestCase("image", "cs", false)]
        [TestCase("model", "asmdef", false)]
        [TestCase("model", "dll", false)]
        [TestCase("audio", "png", false)]
        [TestCase("other", "png", false)]
        [TestCase("image", null, false)]
        public void OnlyInertFileTypesOfTheJobsKindAreWritten(string kind, string extension, bool allowed)
        {
            Assert.AreEqual(allowed, GenUrlPolicy.IsAllowedResultExtension(kind, extension));
        }
    }
}
