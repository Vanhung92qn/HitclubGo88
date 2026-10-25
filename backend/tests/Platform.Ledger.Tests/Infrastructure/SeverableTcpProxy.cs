using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Npgsql;

namespace Platform.Ledger.Tests.Infrastructure;

/// <summary>
/// A TCP pass-through between Npgsql and PostgreSQL that a test can cut at an exact moment. It produces the one
/// failure a terminated backend cannot: the connection dies and NO reply ever arrives (a terminated backend always
/// answers FATAL 57P01 first). That is the honest "did my COMMIT happen?" case, in both of its forms: cut before the
/// COMMIT reaches the server, or after the server committed but before its reply reaches the client.
/// </summary>
internal sealed class SeverableTcpProxy : IAsyncDisposable
{
    private readonly Socket _listener;
    private readonly IPEndPoint _target;
    private readonly CancellationTokenSource _stopping = new();
    private readonly ConcurrentDictionary<Link, byte> _open = new();
    private readonly ConcurrentBag<Task> _serving = [];
    private readonly Task _accepting;

    private SeverableTcpProxy(IPEndPoint target)
    {
        _target = target;
        _listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        _listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        _listener.Listen();
        _accepting = AcceptAsync();
    }

    /// <summary>Client connections currently relayed.</summary>
    public int OpenLinks => _open.Count;

    /// <summary>Starts a proxy in front of the server that <paramref name="connectionString"/> points at.</summary>
    public static async Task<SeverableTcpProxy> StartAsync(string connectionString, CancellationToken cancellationToken)
    {
        var server = new NpgsqlConnectionStringBuilder(connectionString);
        var addresses = await Dns.GetHostAddressesAsync(server.Host!, AddressFamily.InterNetwork, cancellationToken);
        return new SeverableTcpProxy(new IPEndPoint(addresses[0], server.Port));
    }

    /// <summary>Points a connection string at this proxy instead of the server.</summary>
    public void Route(NpgsqlConnectionStringBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Host = IPAddress.Loopback.ToString();
        builder.Port = ((IPEndPoint)_listener.LocalEndPoint!).Port;
    }

    /// <summary>Cuts every relayed connection now: nothing more is forwarded either way, the server sees its client vanish.</summary>
    public void SeverNow()
    {
        foreach (var link in _open.Keys)
        {
            link.Sever();
        }
    }

    /// <summary>
    /// Keeps forwarding what the client sends, but cuts every relayed connection the moment the server answers — and
    /// drops that answer. The server did the work; the client never learns it.
    /// </summary>
    public void SeverOnNextReply()
    {
        foreach (var link in _open.Keys)
        {
            link.SeverOnNextReply = true;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync();
        _listener.Dispose();
        SeverNow();
        await _accepting;
        await Task.WhenAll(_serving);
        _stopping.Dispose();
    }

    private static bool IsCut(Exception exception) =>
        exception is OperationCanceledException or SocketException or ObjectDisposedException;

    private async Task AcceptAsync()
    {
        while (true)
        {
            Socket client;
            try
            {
                client = await _listener.AcceptAsync(_stopping.Token);
            }
            catch (Exception ex) when (IsCut(ex))
            {
                return;
            }

            _serving.Add(ServeAsync(client));
        }
    }

    private async Task ServeAsync(Socket client)
    {
        using var link = new Link(client, new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp));
        _open[link] = 0;
        try
        {
            await link.Server.ConnectAsync(_target, _stopping.Token);
            await Task.WhenAll(
                PumpAsync(link, link.Client, link.Server, isReply: false),
                PumpAsync(link, link.Server, link.Client, isReply: true));
        }
        catch (Exception ex) when (IsCut(ex))
        {
            // Cut by the test or by DisposeAsync: that is the point of this class.
        }
        finally
        {
            _open.TryRemove(link, out _);
        }
    }

    private async Task PumpAsync(Link link, Socket from, Socket to, bool isReply)
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (true)
            {
                var read = await from.ReceiveAsync(buffer, SocketFlags.None, _stopping.Token);
                if (read == 0 || (isReply && link.SeverOnNextReply))
                {
                    // End of stream, or the reply to drop: the finally below cuts both directions.
                    return;
                }

                await to.SendAsync(buffer.AsMemory(0, read), SocketFlags.None, _stopping.Token);
            }
        }
        catch (Exception ex) when (IsCut(ex))
        {
            // The other direction, the test or DisposeAsync cut the link.
        }
        finally
        {
            // A crashed peer never half-closes: one direction ending ends both.
            link.Sever();
        }
    }

    private sealed class Link(Socket client, Socket server) : IDisposable
    {
        private int _severed;
        private int _severOnNextReply;

        public Socket Client { get; } = client;

        public Socket Server { get; } = server;

        public bool SeverOnNextReply
        {
            get => Volatile.Read(ref _severOnNextReply) == 1;
            set => Volatile.Write(ref _severOnNextReply, value ? 1 : 0);
        }

        public void Sever()
        {
            if (Interlocked.Exchange(ref _severed, 1) == 0)
            {
                Client.Dispose();
                Server.Dispose();
            }
        }

        public void Dispose() => Sever();
    }
}
