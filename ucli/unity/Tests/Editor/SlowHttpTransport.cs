using System.Threading;
using System.Threading.Tasks;
using Ucli.Editor.Bridge.Tools;

namespace Ucli.Tests
{
    /// <summary>A transport whose answer arrives when the test says so, as UnityWebRequest's arrives on a later tick.</summary>
    internal sealed class SlowHttpTransport : IHttpTransport
    {
        private readonly Task<GenHttpResponse> _answer;

        public SlowHttpTransport(Task<GenHttpResponse> answer)
        {
            _answer = answer;
        }

        public Task<GenHttpResponse> SendAsync(GenHttpRequest request, CancellationToken cancellation) => _answer;
    }
}
