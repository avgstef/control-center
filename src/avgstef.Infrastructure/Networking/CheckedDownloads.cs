using System.Net;

namespace avgstef.Infrastructure.Networking;

/// <summary>
/// Downloads that stay on known addresses: encrypted only, every redirect is checked like the first address, and nothing
/// grows larger than the caller allows.
/// </summary>
public sealed class CheckedDownloads : IDisposable
{
    private const int MostRedirects = 5;

    private readonly HttpClient _http;

    /// <param name="handler">Must not follow redirects by itself; see <see cref="CreateHandler"/>.</param>
    public CheckedDownloads(HttpMessageHandler handler, string product)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(product);
    }

    public static HttpMessageHandler CreateHandler() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        UseCookies = false,
    };

    /// <summary>True when an address is encrypted and on the list. An entry with a leading dot covers every host below it.</summary>
    public static bool IsAllowed(Uri uri, IReadOnlyList<string> hosts)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(hosts);
        return uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps
            && hosts.Any(h => h[0] == '.' ? uri.Host.EndsWith(h, StringComparison.OrdinalIgnoreCase) : uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The whole answer, or null when the server has nothing there.</summary>
    /// <exception cref="InvalidOperationException">An address is not allowed or the answer is too large.</exception>
    public async Task<byte[]?> GetAsync(Uri uri, IReadOnlyList<string> hosts, long mostBytes, CancellationToken cancellationToken = default)
    {
        for (var i = 0; i <= MostRedirects; i++)
        {
            if (!IsAllowed(uri, hosts))
            {
                throw new InvalidOperationException($"{(uri.IsAbsoluteUri ? uri.Host : uri)} is not an address avgstef uses.");
            }

            using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
            {
                uri = new Uri(uri, next);
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            if (response.Content.Headers.ContentLength > mostBytes)
            {
                throw new InvalidOperationException($"The answer of {uri.Host} is too large.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var whole = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                // The length a server announces can be wrong, so what really arrives is counted.
                if (whole.Length + read > mostBytes)
                {
                    throw new InvalidOperationException($"The answer of {uri.Host} is too large.");
                }

                whole.Write(buffer, 0, read);
            }

            return whole.ToArray();
        }

        throw new InvalidOperationException($"{uri.Host} redirects too often.");
    }

    public void Dispose() => _http.Dispose();
}
