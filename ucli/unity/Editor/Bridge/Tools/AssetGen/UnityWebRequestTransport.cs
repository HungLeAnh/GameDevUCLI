using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.Networking;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>
    /// <see cref="IHttpTransport"/> on UnityWebRequest. Call it on the main thread; the returned task completes when the
    /// request's async operation does (an Editor tick later), so a handler must hand back a pending job instead of
    /// waiting on it. Cancellation aborts the request. Nothing about the request (URL, headers, body) is logged.
    /// Redirects are followed only when <see cref="GenHttpRequest.MayRedirect"/> (never with a key: `redirectLimit` 0, the
    /// 3xx comes back as the answer with its headers), and a body over <see cref="GenHttpRequest.MaxResponseBytes"/>
    /// aborts the request with a transport error.
    /// </summary>
    internal sealed class UnityWebRequestTransport : IHttpTransport
    {
        public const int DefaultTimeoutSeconds = 120;
        public const int DefaultRedirectLimit = 32;

        private readonly int _timeoutSeconds;

        public UnityWebRequestTransport(int timeoutSeconds = DefaultTimeoutSeconds)
        {
            _timeoutSeconds = timeoutSeconds;
        }

        public Task<GenHttpResponse> SendAsync(GenHttpRequest request, CancellationToken cancellation)
        {
            var completion = new TaskCompletionSource<GenHttpResponse>();
            if (cancellation.IsCancellationRequested)
            {
                completion.SetCanceled();
                return completion.Task;
            }
            var download = new CappedDownloadHandler(request.MaxResponseBytes);
            var web = new UnityWebRequest(request.Url, request.Method ?? "GET")
            {
                downloadHandler = download,
                timeout = _timeoutSeconds,
                redirectLimit = request.MayRedirect ? DefaultRedirectLimit : 0,
            };
            if (request.Body != null)
            {
                web.uploadHandler = new UploadHandlerRaw(request.Body) { contentType = request.ContentType ?? "application/octet-stream" };
            }
            foreach (var header in request.Headers) web.SetRequestHeader(header.Key, header.Value);

            var registration = cancellation.Register(() =>
            {
                try { web.Abort(); } catch (Exception) { /* finished meanwhile */ }
            });
            web.SendWebRequest().completed += _ =>
            {
                registration.Dispose();
                try
                {
                    if (cancellation.IsCancellationRequested)
                    {
                        completion.TrySetCanceled();
                        return;
                    }
                    completion.TrySetResult(ToResponse(web, download, request.MaxResponseBytes));
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
                finally
                {
                    web.Dispose();
                }
            };
            return completion.Task;
        }

        private static GenHttpResponse ToResponse(UnityWebRequest web, CappedDownloadHandler download, long maxBytes)
        {
            var response = new GenHttpResponse { Status = (int)web.responseCode, Body = download.Bytes };
            var headers = web.GetResponseHeaders();
            if (headers != null)
            {
                foreach (var header in headers) response.Headers[header.Key] = header.Value;
            }
            if (download.Exceeded)
            {
                response.Body = null;
                response.TransportError = $"the response is larger than {GenJobRunner.SizeText(maxBytes)}";
            }
            else if (web.result == UnityWebRequest.Result.ConnectionError || web.result == UnityWebRequest.Result.DataProcessingError)
            {
                // A redirect not followed (redirectLimit 0) is an answer for the caller to judge, not a failure.
                var isRedirect = response.Status >= 300 && response.Status < 400 && response.Headers.ContainsKey("Location");
                if (!isRedirect) response.TransportError = string.IsNullOrEmpty(web.error) ? "request failed" : web.error;
            }
            return response;
        }
    }
}
