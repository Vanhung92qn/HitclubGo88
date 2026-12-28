using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.C6;

namespace Platform.GameHost.Tests;

/// <summary>
/// The wallet a C6 client is SHOWN while a step of its own plays out (docs/cong/go88/HOP-DONG-AZTEC.md §3.1). The label
/// follows the pushed figure and nothing else, and snaps to it the moment it lands -- <c>setBalance</c> emits
/// <c>BALANCE_CHANGED</c> (GM:503-509), the hud takes it straight (HUD:30), and the counter writes the label with no tween
/// and no gate (CC:28-37). A step commits BEFORE the client has begun to turn the reels, so the whole wallet pushed then
/// tells the player the result of a spin they are about to watch. Held: the stake goes out at once, the win follows.
/// <para>Every push here is read off a real <see cref="C6Socket"/> that connected and subscribed, not off a stub.</para>
/// </summary>
public sealed class C6WalletHoldTests
{
    private const long PlayerId = 7;
    private const long LoginId = 71;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>🔴 The win of a step reaches the label only once the client has had the step's play-out to show it.</summary>
    [Fact]
    public async Task The_win_of_a_step_reaches_the_label_only_when_the_reels_have_had_time_to_show_it()
    {
        await using var door = await Door.OpenAsync();

        // A spin of 100 that won 200: the ledger holds 1,100, the player has watched 900 of it.
        door.Sockets.Stepped(PlayerId, watched: 900, whole: 1_100);
        Assert.Equal("900", await door.PushesAsync(1));

        door.Clock.Advance(C6Sockets.PlayOut);
        Assert.Equal("900, 1100", await door.PushesAsync(2));
    }

    /// <summary>
    /// A wallet that moved for a reason of its own -- a deposit, another game -- is held down to what the player has
    /// watched while a step of theirs plays out. Held DOWN only: a wallet that fell is shown at once and whole.
    /// </summary>
    [Fact]
    public async Task A_wallet_told_while_a_step_plays_out_is_held_down_to_what_the_player_has_watched()
    {
        await using var door = await Door.OpenAsync();
        door.Sockets.Stepped(PlayerId, watched: 900, whole: 1_100);
        Assert.Equal("900", await door.PushesAsync(1));

        door.Sockets.Tell(Wallet(1_100));                       // the step's own event, off the outbox
        Assert.Equal("900, 900", await door.PushesAsync(2));

        door.Sockets.Tell(Wallet(1_400));                       // a deposit landing mid-cascade
        Assert.Equal("900, 900, 900", await door.PushesAsync(3));

        door.Sockets.Tell(Wallet(500));                         // and a wallet that FELL is never held back
        Assert.Equal("900, 900, 900, 500", await door.PushesAsync(4));
    }

    /// <summary>
    /// And a deposit that landed while the step played out is in the label once the hold lapses: the hold pushes the newest
    /// wallet it was told, not the one the step left. Otherwise the money would wait for the player's next move.
    /// </summary>
    [Fact]
    public async Task A_deposit_that_landed_while_the_step_played_out_is_in_the_label_when_the_hold_lapses()
    {
        await using var door = await Door.OpenAsync();
        door.Sockets.Stepped(PlayerId, watched: 900, whole: 1_100);
        door.Sockets.Tell(Wallet(6_100));                       // 5,000 deposited a moment after the step committed
        Assert.Equal("900, 900", await door.PushesAsync(2));

        door.Clock.Advance(C6Sockets.PlayOut);
        Assert.Equal("900, 900, 6100", await door.PushesAsync(3));
    }

    /// <summary>
    /// The next step takes the hold over, and the step before it pushes nothing more: the client asking for a step is proof
    /// it played the one before, so that step's win is already inside the new <c>watched</c>.
    /// </summary>
    [Fact]
    public async Task The_next_step_takes_the_hold_over_and_the_step_before_it_pushes_nothing_more()
    {
        await using var door = await Door.OpenAsync();
        door.Sockets.Stepped(PlayerId, watched: 900, whole: 1_100);
        Assert.Equal("900", await door.PushesAsync(1));

        // The cascade step, asked for before the first one's hold had lapsed.
        door.Clock.Advance(TimeSpan.FromSeconds(1));
        door.Sockets.Stepped(PlayerId, watched: 1_100, whole: 1_300);
        Assert.Equal("900, 1100", await door.PushesAsync(2));

        // The first hold lapses here and says nothing; the second lapses a second later and pushes the whole wallet.
        door.Clock.Advance(C6Sockets.PlayOut);
        Assert.Equal("900, 1100, 1300", await door.PushesAsync(3));
        await Task.Delay(50, Ct);
        Assert.Equal("900, 1100, 1300", door.Pushes());
    }

    /// <summary>A step that won nothing holds nothing back: the stake is the whole of what it did, and it shows at once.</summary>
    [Fact]
    public async Task A_step_that_won_nothing_shows_the_whole_wallet_at_once()
    {
        await using var door = await Door.OpenAsync();
        door.Sockets.Stepped(PlayerId, watched: 900, whole: 900);
        Assert.Equal("900", await door.PushesAsync(1));

        // And nothing is held: the next wallet told goes out whole, without waiting for a lapse.
        door.Sockets.Tell(Wallet(1_400));
        Assert.Equal("900, 1400", await door.PushesAsync(2));
    }

    /// <summary>A step of one player's holds nothing back from another's.</summary>
    [Fact]
    public async Task A_step_of_one_players_holds_nothing_back_from_another_player()
    {
        await using var door = await Door.OpenAsync();
        door.Sockets.Stepped(PlayerId, watched: 900, whole: 1_100);
        Assert.Equal("900", await door.PushesAsync(1));

        door.Sockets.Tell(new PlayerBalances(PlayerId + 1, 5_000, 1, 0, 0));
        await Task.Delay(50, Ct);
        Assert.Equal("900", door.Pushes());                     // not this socket's channel
    }

    private static PlayerBalances Wallet(long gold) => new(PlayerId, gold, 1, 0, 0);

    /// <summary>A C6 socket of one player, connected and subscribed, with every push it was sent.</summary>
    private sealed class Door : IAsyncDisposable
    {
        private readonly TalkingSocket _wire;
        private readonly C6Socket _socket;
        private readonly IDisposable _membership;
        private readonly Task _running;
        private readonly CancellationTokenSource _stopping = new();

        private Door(TalkingSocket wire, C6Socket socket, C6Sockets sockets, FakeTimeProvider clock)
        {
            _wire = wire;
            _socket = socket;
            Sockets = sockets;
            Clock = clock;
            _membership = sockets.Join(socket);
            _running = socket.RunAsync(
                (token, _) => Task.FromResult<C6Connected?>(
                    new C6Connected(new Session(PlayerId, LoginId, "leadqa", "Lead QA"), "102", 1_000)),
                _stopping.Token);
        }

        public C6Sockets Sockets { get; }

        public FakeTimeProvider Clock { get; }

        public static async Task<Door> OpenAsync()
        {
            var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
            var wire = new TalkingSocket();
            var door = new Door(
                wire,
                new C6Socket(wire, clock, NullLogger.Instance),
                new C6Sockets(clock, NullLogger<C6Sockets>.Instance),
                clock);

            wire.Say("""{"id":1,"connect":{"token":"a token the dialect takes"}}""");
            wire.Say("{\"id\":2,\"subscribe\":{\"channel\":\"" + PlayerId + "\"}}");

            // Both answered before a push can reach the channel; the replies are not pushes and are not counted.
            await door.AnsweredAsync(2);
            return door;
        }

        /// <summary>The <c>main_balance</c> of every push sent, in order, as one line.</summary>
        public string Pushes() => string.Join(", ", Pushed());

        /// <summary>The pushes, once there are <paramref name="count"/> of them -- or what there was when the wait ran out.</summary>
        public async Task<string> PushesAsync(int count)
        {
            // Real time, not the fake clock: what is waited for here is a continuation on the thread pool, not a timer.
            for (var tries = 0; tries < 200 && Pushed().Count < count; tries++)
            {
                await Task.Delay(10, Ct);
            }

            return Pushes();
        }

        private List<long> Pushed() =>
            [.. _wire.Said()
                .Select(sent => JsonNode.Parse(sent))
                .Select(sent => sent?["push"]?["pub"]?["data"]?["main_balance"])
                .Where(balance => balance is not null)
                .Select(balance => balance!.GetValue<long>())];

        public async ValueTask DisposeAsync()
        {
            await _stopping.CancelAsync();
            _socket.Close();
            try
            {
                await _running;
            }
            catch (OperationCanceledException)
            {
            }

            _membership.Dispose();
            _socket.Dispose();
            _stopping.Dispose();
        }

        private async Task AnsweredAsync(int count)
        {
            for (var tries = 0; tries < 200 && _wire.Said().Count < count; tries++)
            {
                await Task.Delay(10, Ct);
            }

            Assert.True(_wire.Said().Count >= count, $"the socket answered {_wire.Said().Count} of {count} commands");
        }
    }

    /// <summary>A web socket that says what it is told to and keeps everything written to it.</summary>
    private sealed class TalkingSocket : WebSocket
    {
        private readonly Channel<string> _inbound = Channel.CreateUnbounded<string>();
        private readonly Lock _lock = new();
        private readonly List<string> _outbound = [];

        public override WebSocketCloseStatus? CloseStatus => null;

        public override string? CloseStatusDescription => null;

        public override WebSocketState State => WebSocketState.Open;

        public override string? SubProtocol => null;

        public void Say(string message) => _inbound.Writer.TryWrite(message);

        public IReadOnlyList<string> Said()
        {
            lock (_lock)
            {
                return [.. _outbound];
            }
        }

        public override void Abort() => _inbound.Writer.TryComplete();

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public override void Dispose() => _inbound.Writer.TryComplete();

        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            var message = await _inbound.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            var bytes = Encoding.UTF8.GetBytes(message);
            bytes.CopyTo(buffer.Array!, buffer.Offset);
            return new WebSocketReceiveResult(bytes.Length, WebSocketMessageType.Text, endOfMessage: true);
        }

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
        {
            var sent = Encoding.UTF8.GetString(buffer.Array!, buffer.Offset, buffer.Count);
            lock (_lock)
            {
                foreach (var line in sent.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    _outbound.Add(line);
                }
            }

            return Task.CompletedTask;
        }
    }
}
