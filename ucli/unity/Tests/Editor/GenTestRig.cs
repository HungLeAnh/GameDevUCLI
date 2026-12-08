using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Newtonsoft.Json.Linq;
using Ucli.Editor;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>
    /// What the provider tests share: <see cref="GenStartOps"/> over made-up keys, a <see cref="FakeHttpTransport"/> (no
    /// socket, so no real provider is ever reached), stores without persistence and a temp folder standing in for the
    /// project. Waits between polls take no time, so a scripted job runs to its end inside the start call.
    /// </summary>
    internal sealed class GenTestRig : IDisposable
    {
        public GenTestRig(params (string provider, string key)[] keys)
        {
            Keys = keys;
            Root = Path.Combine(Path.GetTempPath(), "ucli-gen-rig-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(Root, "Assets"));
            Backend = new FakeModelImportBackend(Root);
        }

        public (string provider, string key)[] Keys { get; }

        public string Root { get; }

        public FakeModelImportBackend Backend { get; }

        public GenJobStore Jobs { get; } = new GenJobStore();

        public GenQueryStore Queries { get; } = new GenQueryStore();

        public FakeHttpTransport Http { get; } = new FakeHttpTransport();

        /// <summary>Replaces the instant wait between polls (a test can cancel the job from here).</summary>
        public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = (span, token) => Task.CompletedTask;

        /// <summary>Seconds the clock moves on every reading (0: time stands still).</summary>
        public double SecondsPerReading { get; set; }

        private DateTime _clock = new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);

        public GenStartOps Ops() => new GenStartOps(() => new KeyStore(new FakeKeySource(Keys)), () => Jobs, () => Queries, Backend,
            () => Http, (span, token) => Delay(span, token), Now);

        public DateTime Now()
        {
            var reading = _clock;
            _clock = _clock.AddSeconds(SecondsPerReading);
            return reading;
        }

        public GenJob JobOf(UcliToolResult started)
        {
            Assert.IsNotNull(started.PendingJob, started.Error ?? started.Message);
            return Jobs.Get(started.PendingJob.JobId);
        }

        /// <summary>The JSON body of the request sent to <paramref name="url"/> with <paramref name="method"/>.</summary>
        public JObject BodySentTo(string method, string url)
        {
            var request = Http.Requests.LastOrDefault(r => r.Method == method && r.Url == url);
            Assert.IsNotNull(request, $"no {method} {url}; sent: {string.Join(", ", Http.Requests.Select(r => r.Method + " " + r.Url))}");
            return JObject.Parse(Encoding.UTF8.GetString(request.Body));
        }

        /// <summary>Asserts that no request carried <paramref name="key"/> anywhere but its provider's host.</summary>
        public void AssertKeyOnlyWentTo(string key, string host)
        {
            foreach (var request in Http.Requests)
            {
                var carries = request.Headers.Values.Any(v => v.Contains(key)) || request.Url.Contains(key)
                              || (request.Body != null && Encoding.UTF8.GetString(request.Body).Contains(key));
                if (carries) Assert.AreEqual(host, new Uri(request.Url).Host, "the key went to " + request.Url);
            }
        }

        /// <summary>The newest job's id (the one a start call just made).</summary>
        public string LatestJobId() => (string)JObject.Parse(Jobs.ToJson())["jobs"].Last["job_id"];

        /// <summary>The first wait between polls cancels the newest job, as `gen <family>-cancel` would mid-run.</summary>
        public void CancelOnFirstWait()
        {
            Delay = (span, token) =>
            {
                Jobs.RequestCancel(LatestJobId());
                return token.IsCancellationRequested ? Task.FromCanceled(token) : Task.CompletedTask;
            };
        }

        public string File(string projectPath) => Path.Combine(Root, projectPath);

        public static byte[] Zip(params (string name, string text)[] entries)
        {
            using (var stream = new MemoryStream())
            {
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
                {
                    foreach (var (name, text) in entries)
                    {
                        using (var writer = new StreamWriter(archive.CreateEntry(name).Open())) writer.Write(text);
                    }
                }
                return stream.ToArray();
            }
        }

        public void Dispose()
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
        }
    }
}
