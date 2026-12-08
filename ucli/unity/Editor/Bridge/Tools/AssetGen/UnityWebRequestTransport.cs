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
    /// </summary>
    internal sealed class UnityWebRequestTransport : IHttpTransport
    {
        public const int DefaultTimeoutSeconds = 120;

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
            var web = new UnityWebRequest(request.Url, request.Method ?? "GET")
            {
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = _timeoutSeconds,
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
                    completion.TrySetResult(ToResponse(web));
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

        private static GenHttpResponse ToResponse(UnityWebRequest web)
        {
            var response = new GenHttpResponse { Status = (int)web.responseCode, Body = web.downloadHandler?.data };
            if (web.result == UnityWebRequest.Result.ConnectionError || web.result == UnityWebRequest.Result.DataProcessingError)
            {
                response.TransportError = string.IsNullOrEmpty(web.error) ? "request failed" : web.error;
            }
            return response;
        }
    }
}
