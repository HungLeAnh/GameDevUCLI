using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>The scoped registries of a manifest file.</summary>
    public class PackageRegistriesTests
    {
        private string manifest;

        [SetUp]
        public void MakeManifest()
        {
            manifest = Path.Combine(Path.GetTempPath(), "ucli-reg-" + System.Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(manifest, "{\"dependencies\":{}}");
        }

        [TearDown]
        public void DeleteManifest() => File.Delete(manifest);

        [TestCase("CR")]
        [TestCase("")]
        public void AWriteKeepsTheManifestsLineEndingsAndLeavesNoTempFile(string kind)
        {
            var eol = kind == "CR" ? "\r\n" : "\n";
            File.WriteAllText(manifest, "{" + eol + "  \"dependencies\": {}" + eol + "}" + eol);

            Assert.IsNull(PackageRegistries.Add(manifest, "OpenUPM", "https://package.openupm.com", new[] { "com.a" }));

            var text = File.ReadAllText(manifest);
            var lines = text.Split('\n');
            Assert.Greater(lines.Length, 3);
            Assert.IsTrue(text.EndsWith(eol), "the trailing line break was lost");
            if (kind == "CR") Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(text, "[^\r]\n"), "a bare LF in a CRLF manifest");
            else StringAssert.DoesNotContain("\r", text);
            CollectionAssert.AreEquivalent(new[] { manifest }, Directory.GetFiles(Path.GetDirectoryName(manifest), Path.GetFileName(manifest) + "*"));
        }

        [Test]
        public void AddThenListShowsTheRegistry()
        {
            Assert.IsNull(PackageRegistries.Add(manifest, "OpenUPM", "https://package.openupm.com", new[] { "com.a" }));

            var list = PackageRegistries.List(manifest);

            Assert.AreEqual(1, list.Count);
            Assert.AreEqual("OpenUPM", (string)list[0]["name"]);
            Assert.AreEqual("com.a", (string)list[0]["scopes"][0]);
        }

        [Test]
        public void AddRefusesADuplicateNameOrUrl()
        {
            PackageRegistries.Add(manifest, "A", "https://a", new[] { "x" });

            Assert.IsNotNull(PackageRegistries.Add(manifest, "a", "https://other", new[] { "x" }));
            Assert.IsNotNull(PackageRegistries.Add(manifest, "B", "HTTPS://A", new[] { "x" }));
        }

        [Test]
        public void RemoveTakesTheKeyAwayWhenTheLastRegistryGoes()
        {
            PackageRegistries.Add(manifest, "A", "https://a", new[] { "x" });

            var removed = PackageRegistries.Remove(manifest, "A", null, out var error);

            Assert.AreEqual("A", removed);
            Assert.IsNull(error);
            Assert.IsNull(JObject.Parse(File.ReadAllText(manifest))["scopedRegistries"]);
        }

        [Test]
        public void RemoveReportsWhatIsMissing()
        {
            Assert.IsNull(PackageRegistries.Remove(manifest, "A", null, out var none));
            PackageRegistries.Add(manifest, "A", "https://a", new[] { "x" });
            Assert.IsNull(PackageRegistries.Remove(manifest, null, "https://zzz", out var noMatch));

            Assert.AreEqual("No scoped registries configured.", none);
            Assert.AreEqual("No registry found matching URL 'https://zzz'.", noMatch);
        }
    }
}
