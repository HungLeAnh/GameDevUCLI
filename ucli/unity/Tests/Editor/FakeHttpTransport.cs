using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>
    /// The only transport `gen` tests use: answers from canned responses keyed by "METHOD url", records every request
    /// (headers included, so a test can assert where a key went), and answers anything unscripted with a transport error.
    /// It opens no socket, so no test can reach a real (paid) provider.
    /// </summary>
    internal sealed class FakeHttpTransport : IHttpTransport
    {
        private readonly Dictionary<string, Queue<GenHttpResponse>> _answers = new Dictionary<string, Queue<GenHttpResponse>>();

        public List<GenHttpRequest> Requests { get; } = new List<GenHttpRequest>();

        /// <summary>Successive requests to the same method + URL get successive answers; the last one repeats.</summary>
        public FakeHttpTransport Answer(string method, string url, int status, string body)
        {
            var key = method + " " + url;
            if (!_answers.TryGetValue(key, out var queue)) _answers[key] = queue = new Queue<GenHttpResponse>();
            queue.Enqueue(new GenHttpResponse { Status = status, Body = body == null ? null : Encoding.UTF8.GetBytes(body) });
            return this;
        }

        public FakeHttpTransport AnswerBytes(string method, string url, int status, byte[] body)
        {
            var key = method + " " + url;
            if (!_answers.TryGetValue(key, out var queue)) _answers[key] = queue = new Queue<GenHttpResponse>();
            queue.Enqueue(new GenHttpResponse { Status = status, Body = body });
            return this;
        }

        /// <summary>A redirect answer: <paramref name="status"/> (3xx) with a `Location` header.</summary>
        public FakeHttpTransport AnswerRedirect(string method, string url, int status, string location)
        {
            var key = method + " " + url;
            if (!_answers.TryGetValue(key, out var queue)) _answers[key] = queue = new Queue<GenHttpResponse>();
            var response = new GenHttpResponse { Status = status };
            response.Headers["Location"] = location;
            queue.Enqueue(response);
            return this;
        }

        public Task<GenHttpResponse> SendAsync(GenHttpRequest request, CancellationToken cancellation)
        {
            Requests.Add(request);
            if (cancellation.IsCancellationRequested) return Task.FromCanceled<GenHttpResponse>(cancellation);
            if (!_answers.TryGetValue(request.Method + " " + request.Url, out var queue) || queue.Count == 0)
            {
                return Task.FromResult(new GenHttpResponse { TransportError = "FakeHttpTransport: no answer scripted for " + request.Method + " " + request.Url });
            }
            return Task.FromResult(queue.Count > 1 ? queue.Dequeue() : queue.Peek());
        }

        /// <summary>The Authorization header of every request sent to <paramref name="host"/> (null where none was sent).</summary>
        public List<string> AuthorizationsTo(string host)
        {
            var found = new List<string>();
            foreach (var request in Requests)
            {
                if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var uri) || uri.Host != host) continue;
                found.Add(request.Headers.TryGetValue("Authorization", out var value) ? value : null);
            }
            return found;
        }
    }
}
