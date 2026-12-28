using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace PkModManager.Core
{
    /// <summary>
    /// Downloads files from one GitHub repository, over HTTPS only. GitHub redirects downloads to its file servers, so
    /// each redirect is followed by hand and checked.
    /// </summary>
    public sealed class RepoHttp
    {
        private readonly HttpClient client;
        private readonly string repoUrl;
        private readonly TimeSpan timeout;

        public RepoHttp(string repoUrl, HttpMessageHandler handler = null, TimeSpan? timeout = null)
        {
            this.repoUrl = repoUrl;
            this.timeout = timeout ?? TimeSpan.FromSeconds(20);
            client = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("PortalKnightsModManager");
        }

        public static bool IsInRepo(string url, string prefix)
        {
            return Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps
                && uri.AbsoluteUri == url
                && url.IndexOf('%') < 0 && url.IndexOf('?') < 0 && url.IndexOf('#') < 0
                && url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private bool IsAllowedRedirect(Uri uri)
        {
            return uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0
                && (IsInRepo(uri.AbsoluteUri, repoUrl)
                    || uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));
        }

        public async Task<byte[]> GetAsync(string url, long maxSize, Action<long> onProgress = null)
        {
            if (!IsInRepo(url, repoUrl))
                throw new AppException(ErrorKind.Network, "A download link was refused because it is not on the mods page.");
            var uri = new Uri(url);
            using (var stop = new CancellationTokenSource())
            {
                try
                {
                    for (int hop = 0; hop < 6; hop++)
                    {
                        stop.CancelAfter(timeout);
                        using (var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, stop.Token).ConfigureAwait(false))
                        {
                            int code = (int)response.StatusCode;
                            if (code >= 300 && code < 400 && response.Headers.Location != null)
                            {
                                uri = new Uri(uri, response.Headers.Location);
                                if (!IsAllowedRedirect(uri)) throw new HttpRequestException("Redirect refused: " + uri.Host);
                                continue;
                            }
                            if (response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException("HTTP " + code + " for " + url);
                            return await ReadAsync(response, maxSize, onProgress, stop).ConfigureAwait(false);
                        }
                    }
                    throw new HttpRequestException("Too many redirects");
                }
                catch (Exception e) when (e is HttpRequestException || e is IOException || e is OperationCanceledException
                    || e is WebException || e is ObjectDisposedException || e is UriFormatException)
                {
                    throw new AppException(ErrorKind.Network,
                        "The download did not work. Check your internet connection, then try again.", e);
                }
            }
        }

        private async Task<byte[]> ReadAsync(HttpResponseMessage response, long maxSize, Action<long> onProgress, CancellationTokenSource stop)
        {
            // On .NET Framework a blocked read can ignore the token, so the response is closed as well.
            using (stop.Token.Register(response.Dispose))
            using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using (var output = new MemoryStream())
            {
                var buffer = new byte[64 * 1024];
                int count;
                while ((count = await input.ReadAsync(buffer, 0, buffer.Length, stop.Token).ConfigureAwait(false)) > 0)
                {
                    stop.CancelAfter(timeout);
                    output.Write(buffer, 0, count);
                    if (output.Length > maxSize)
                        throw new AppException(ErrorKind.BadDownload, "A downloaded file is not what we expected. Please try again later.");
                    onProgress?.Invoke(output.Length);
                }
                stop.Token.ThrowIfCancellationRequested();
                return output.ToArray();
            }
        }
    }
}
