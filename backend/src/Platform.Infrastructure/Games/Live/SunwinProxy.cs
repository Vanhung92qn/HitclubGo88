using System.Net;

namespace Platform.Infrastructure.Games.Live;

/// <summary>
/// The optional outbound proxy the Live lane's HTTP and WebSocket traffic goes through
/// (docs/NHIEM-VU-GAME-LIVESTREAM.md §6): on a host whose own IP the upstream does not allow, everything — the login
/// capture, auth-stream, and the feed — must leave through the SAME clean VN proxy so the IP the upstream sees matches the
/// one the token was issued to. A SOCKS5 or HTTP URL, with optional user:pass, e.g. <c>socks5://user:pass@host:port</c>.
/// <see cref="None"/> (no proxy) when the host's own IP is allowed.
/// </summary>
public sealed class SunwinProxy
{
    private SunwinProxy(IWebProxy? proxy) => Proxy = proxy;

    /// <summary>The proxy to route through, or null to go out directly.</summary>
    public IWebProxy? Proxy { get; }

    public static SunwinProxy None { get; } = new(null);

    /// <summary>Builds the proxy from a URL (empty/whitespace → <see cref="None"/>). Credentials come from its user info.</summary>
    public static SunwinProxy From(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return None;
        }

        var uri = new Uri(url, UriKind.Absolute);
        var proxy = new WebProxy(new Uri($"{uri.Scheme}://{uri.Host}:{uri.Port}"));
        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            var at = uri.UserInfo.IndexOf(':', StringComparison.Ordinal);
            var user = Uri.UnescapeDataString(at < 0 ? uri.UserInfo : uri.UserInfo[..at]);
            var pass = at < 0 ? "" : Uri.UnescapeDataString(uri.UserInfo[(at + 1)..]);
            proxy.Credentials = new NetworkCredential(user, pass);
        }

        return new SunwinProxy(proxy);
    }
}
