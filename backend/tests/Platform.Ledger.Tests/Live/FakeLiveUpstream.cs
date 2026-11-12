using System.Net;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Platform.Ledger.Tests.Live;

/// <summary>
/// A live feed's upstream for the tests: a WebSocket server on loopback (Kestrel — the feeds open a real
/// <see cref="ClientWebSocket"/>), each connection served by the scenario, which says when the client has set it up.
/// </summary>
internal sealed class FakeLiveUpstream : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly StrongBox<int> _connections;
    private readonly StrongBox<int> _ready;

    private FakeLiveUpstream(WebApplication app, Uri url, StrongBox<int> connections, StrongBox<int> ready)
    {
        _app = app;
        Url = url;
        _connections = connections;
        _ready = ready;
    }

    public Uri Url { get; }

    public int Connections => Volatile.Read(ref _connections.Value);

    public static async Task<FakeLiveUpstream> StartAsync(Func<WebSocket, Action, CancellationToken, Task> serve)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0));
        builder.Logging.ClearProviders();
        builder.Services.Configure<HostOptions>(host => host.ShutdownTimeout = TimeSpan.FromSeconds(2));
        var app = builder.Build();
        app.UseWebSockets();
        var connections = new StrongBox<int>();
        var ready = new StrongBox<int>();
        app.Map("/ws", async (HttpContext http) =>
        {
            if (!http.WebSockets.IsWebSocketRequest)
            {
                http.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using var socket = await http.WebSockets.AcceptWebSocketAsync();
            Interlocked.Increment(ref connections.Value);
            try
            {
                await serve(socket, () => Interlocked.Increment(ref ready.Value), http.RequestAborted);
            }
            catch (Exception ended) when (ended is WebSocketException or OperationCanceledException or IOException)
            {
                // The client went away, or the upstream is stopping.
            }
        });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single();
        return new FakeLiveUpstream(app, new Uri($"ws{address["http".Length..]}/ws"), connections, ready);
    }

    /// <summary>Waits (real time) until <paramref name="count"/> connections have been set up by their clients.</summary>
    public async Task WaitUntilReadyAsync(int count)
    {
        for (var waited = 0; Volatile.Read(ref _ready.Value) < count; waited += 10)
        {
            if (waited > 10_000)
            {
                throw new TimeoutException($"The feed set up {Volatile.Read(ref _ready.Value)} of {count} connection(s) in 10 s.");
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    /// <summary>Sends one text message, one sender at a time.</summary>
    public static async Task SendAsync(SemaphoreSlim sending, WebSocket socket, string text, CancellationToken cancellationToken)
    {
        await sending.WaitAsync(cancellationToken);
        try
        {
            await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
        }
        finally
        {
            sending.Release();
        }
    }

    /// <summary>The next whole text message, or null once the socket closes.</summary>
    public static async Task<string?> ReceiveTextAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        using var message = new MemoryStream();
        while (true)
        {
            var received = await socket.ReceiveAsync(buffer, cancellationToken);
            if (received.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            message.Write(buffer, 0, received.Count);
            if (received.EndOfMessage)
            {
                return Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
            }
        }
    }
}
