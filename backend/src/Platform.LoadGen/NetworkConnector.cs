using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace Platform.LoadGen;

/// <summary>
/// Real network sockets to the gateway behind Caddy, opened as a browser opens them: <c>wss://</c>, an Origin header,
/// no keep-alive pings of their own (a browser only answers the server's). TLS is verified — against the staging
/// stack's own CA when one is given (the certificate must chain to it AND name the host), else against the system's
/// trust store. Nothing here turns verification off.
/// </summary>
internal static class NetworkConnector
{
    public static SocketConnector For(Uri origin, X509Certificate2? trustedRoot)
    {
        ArgumentNullException.ThrowIfNull(origin);

        var socketBase = new UriBuilder(origin) { Scheme = origin.Scheme == Uri.UriSchemeHttps ? "wss" : "ws" }.Uri;
        var originHeader = origin.GetLeftPart(UriPartial.Authority);
        return async (pathAndQuery, cancellationToken) =>
        {
            var socket = new ClientWebSocket();
            try
            {
                socket.Options.KeepAliveInterval = TimeSpan.Zero;
                socket.Options.CollectHttpResponseDetails = true;
                socket.Options.SetRequestHeader("Origin", originHeader);
                if (trustedRoot is not null)
                {
                    socket.Options.RemoteCertificateValidationCallback =
                        (_, certificate, chain, errors) => ChainsTo(trustedRoot, certificate, chain, errors);
                }

                await socket.ConnectAsync(new Uri(socketBase, pathAndQuery), cancellationToken);
                return socket;
            }
            catch (Exception ex) when (ex is WebSocketException or HttpRequestException or IOException or AuthenticationException)
            {
                var kind = socket.HttpStatusCode != 0 ? "http-" + (int)socket.HttpStatusCode : KindOf(ex);
                socket.Dispose();
                throw new ConnectFailedException(kind, ex);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        };
    }

    /// <summary>
    /// The staging CA's root from its PEM file — a certificate alone. (<c>X509Certificate2.CreateFromPemFile(path)</c> looks
    /// for a private key in the same file and throws without one: the first staging load run died on it.)
    /// </summary>
    public static X509Certificate2 LoadTrustedRoot(string pemPath) => X509Certificate2.CreateFromPem(File.ReadAllText(pemPath));

    /// <summary>
    /// Accepts a certificate the system does not trust only when its sole fault is an unknown root and it chains to
    /// <paramref name="root"/>: a name mismatch or a missing certificate is never forgiven.
    /// </summary>
    internal static bool ChainsTo(X509Certificate2 root, X509Certificate? certificate, X509Chain? presented, SslPolicyErrors errors)
    {
        ArgumentNullException.ThrowIfNull(root);

        if (errors == SslPolicyErrors.None)
        {
            return true;
        }

        if (errors != SslPolicyErrors.RemoteCertificateChainErrors || certificate is not X509Certificate2 leaf)
        {
            return false;
        }

        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(root);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        if (presented is not null)
        {
            foreach (var element in presented.ChainElements)
            {
                chain.ChainPolicy.ExtraStore.Add(element.Certificate);
            }
        }

        return chain.Build(leaf);
    }

    private static string KindOf(Exception exception)
    {
        for (var inner = exception; inner is not null; inner = inner.InnerException)
        {
            switch (inner)
            {
                case AuthenticationException:
                    return "tls";
                case SocketException socketError:
                    return "socket-" + socketError.SocketErrorCode;
            }
        }

        return exception.GetType().Name;
    }
}
