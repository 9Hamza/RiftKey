using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RiftKey
{
    /// <summary>
    /// Asks the stats sites the polite way: one question at a time for each site with a short pause after it,
    /// under RiftKey's own name. A site that says no is left alone until RiftKey starts again.
    /// </summary>
    internal sealed class Web : IDisposable
    {
        private const int TimeoutSeconds = 20, MaxAnswerBytes = 12 * 1024 * 1024, PauseMs = 150;
        private readonly HttpClient _http;
        private readonly object _gate = new object();
        private readonly Dictionary<string, SemaphoreSlim> _turns = new Dictionary<string, SemaphoreSlim>();
        private readonly HashSet<string> _refused = new HashSet<string>();

        public Web()
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(TimeoutSeconds), MaxResponseContentBufferSize = MaxAnswerBytes };
            _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"RiftKey/{Program.Version} (personal account switcher)");
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
        }

        public void Dispose() => _http.Dispose();

        /// <summary>Some file stores answer "forbidden" for a file that is not there yet, which is not a refusal.</summary>
        public Task<string> GetAsync(string url, bool forbiddenMeansMissing = false) =>
            Ask(url, () => _http.GetAsync(url), forbiddenMeansMissing);

        public Task<string> PostAsync(string url, object body) => Ask(url, async () =>
        {
            using (var content = new StringContent(Json.Compact(body), Encoding.UTF8, "application/json"))
                return await _http.PostAsync(url, content);
        }, false);

        private async Task<string> Ask(string url, Func<Task<HttpResponseMessage>> send, bool forbiddenMeansMissing)
        {
            var host = new Uri(url).Host;
            SemaphoreSlim turn;
            lock (_gate)
            {
                if (!_turns.TryGetValue(host, out turn)) turn = _turns[host] = new SemaphoreSlim(1);
            }
            await turn.WaitAsync();
            try
            {
                lock (_gate)
                {
                    if (_refused.Contains(host)) throw new SiteRefusedException(host);
                }
                using (var response = await send())
                {
                    var code = (int)response.StatusCode;
                    if (code == 429 || (code == 403 && !forbiddenMeansMissing))
                    {
                        lock (_gate) _refused.Add(host);
                        throw new SiteRefusedException(host);
                    }
                    response.EnsureSuccessStatusCode();
                    return await response.Content.ReadAsStringAsync();
                }
            }
            finally
            {
                await Task.Delay(PauseMs);
                turn.Release();
            }
        }
    }
}
