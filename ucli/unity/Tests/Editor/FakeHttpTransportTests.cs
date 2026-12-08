using System.Threading;
using NUnit.Framework;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>The fake transport the provider tests will run on: scripted answers, recorded requests, no network.</summary>
    public class FakeHttpTransportTests
    {
        [Test]
        public void ScriptedAnswersComeInOrderAndTheLastRepeats()
        {
            var http = new FakeHttpTransport()
                .Answer("GET", "https://api.meshy.ai/openapi/v2/tasks/t1", 200, "{\"status\":\"IN_PROGRESS\"}")
                .Answer("GET", "https://api.meshy.ai/openapi/v2/tasks/t1", 200, "{\"status\":\"SUCCEEDED\"}");
            var request = GenHttpRequest.Get("https://api.meshy.ai/openapi/v2/tasks/t1");

            Assert.AreEqual("{\"status\":\"IN_PROGRESS\"}", http.SendAsync(request, CancellationToken.None).Result.Text);
            Assert.AreEqual("{\"status\":\"SUCCEEDED\"}", http.SendAsync(request, CancellationToken.None).Result.Text);
            Assert.AreEqual("{\"status\":\"SUCCEEDED\"}", http.SendAsync(request, CancellationToken.None).Result.Text);
        }

        [Test]
        public void AnUnscriptedRequestIsATransportErrorNotANetworkCall()
        {
            var response = new FakeHttpTransport().SendAsync(GenHttpRequest.PostJson("https://queue.fal.run/fal-ai/flux-2", "{}"), CancellationToken.None).Result;

            Assert.IsFalse(response.IsSuccess);
            StringAssert.StartsWith("FakeHttpTransport: no answer scripted", response.TransportError);
        }

        [Test]
        public void RequestsAreRecordedWithTheirAuthorization()
        {
            var http = new FakeHttpTransport();
            var request = GenHttpRequest.Get("https://api.sketchfab.com/v3/models/u1");
            request.Headers["Authorization"] = "Token fake";
            http.SendAsync(request, CancellationToken.None).Wait();
            http.SendAsync(GenHttpRequest.Get("https://media.sketchfab.com/u1.zip"), CancellationToken.None).Wait();

            CollectionAssert.AreEqual(new[] { "Token fake" }, http.AuthorizationsTo("api.sketchfab.com"));
            CollectionAssert.AreEqual(new string[] { null }, http.AuthorizationsTo("media.sketchfab.com"));
        }

        [Test]
        public void AnHttpErrorIsAnAnswerNotATransportError()
        {
            var response = new FakeHttpTransport().Answer("GET", "https://x.example/a", 401, "{\"detail\":\"no\"}")
                .SendAsync(GenHttpRequest.Get("https://x.example/a"), CancellationToken.None).Result;

            Assert.IsFalse(response.IsSuccess);
            Assert.IsNull(response.TransportError);
            Assert.AreEqual(401, response.Status);
        }
    }
}
