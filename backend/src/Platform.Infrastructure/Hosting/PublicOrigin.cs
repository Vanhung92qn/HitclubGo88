namespace Platform.Infrastructure.Hosting;

/// <summary>
/// The public origin of the site, configured as <c>Platform:PublicOrigin</c> (for example
/// <c>https://varder4.online</c>). The client release itself only carries relative URLs; the absolute URLs the
/// client needs (WebSocket endpoints, service bases) are built from this origin by the get-bid reply. The game hosts read
/// its <see cref="Host"/> for the lobby ticker's DOMAIN.COM (News &amp; Mail lane, "Notify") — one parser for every host.
/// </summary>
/// <remarks>
/// Parsed when the host starts and refused unless it is exactly <c>https://host[:port]</c>: a trailing slash or a path
/// would be pasted into every URL built from it (<c>…//ws/…</c>), and a wrong scheme breaks the client silently.
/// </remarks>
public sealed class PublicOrigin
{
    public const string ConfigurationKey = "Platform:PublicOrigin";

    private PublicOrigin(string value, string authority, string host)
    {
        Value = value;
        Authority = authority;
        Host = host;
    }

    /// <summary><c>https://host[:port]</c>, no trailing slash.</summary>
    public string Value { get; }

    /// <summary><c>host[:port]</c>.</summary>
    public string Authority { get; }

    /// <summary><c>host</c>, lower-case, no port.</summary>
    public string Host { get; }

    /// <summary>An absolute https URL on this origin; <paramref name="path"/> starts with '/'.</summary>
    public string Https(string path) => Value + RequirePath(path);

    /// <summary>An absolute wss URL on this origin; <paramref name="path"/> starts with '/'.</summary>
    public string Wss(string path) => "wss://" + Authority + RequirePath(path);

    /// <exception cref="InvalidOperationException">The value is missing or not exactly <c>https://host[:port]</c>.</exception>
    public static PublicOrigin Parse(string? configured)
    {
        if (string.IsNullOrEmpty(configured))
        {
            throw Invalid(configured, "it is not set");
        }

        if (!Uri.TryCreate(configured, UriKind.Absolute, out var uri))
        {
            throw Invalid(configured, "it is not an absolute URL");
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal))
        {
            throw Invalid(configured, "the scheme must be https");
        }

        if (uri.UserInfo.Length != 0)
        {
            throw Invalid(configured, "it must not carry user information");
        }

        // Uri normalizes (lower-case host, default port dropped); the configured text must already be that form,
        // with nothing after the authority — no path, no trailing slash, no query, no fragment.
        var canonical = uri.GetLeftPart(UriPartial.Authority);
        if (!string.Equals(configured, canonical, StringComparison.Ordinal))
        {
            throw Invalid(configured, $"it must be exactly scheme://host[:port], e.g. '{canonical}'");
        }

        return new PublicOrigin(canonical, uri.Authority, uri.Host);
    }

    private static string RequirePath(string path) =>
        path.StartsWith('/') ? path : throw new ArgumentException($"Path '{path}' must start with '/'.", nameof(path));

    private static InvalidOperationException Invalid(string? configured, string reason) =>
        new($"{ConfigurationKey} '{configured}' is invalid: {reason}. Refusing to start.");
}
