using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol;
using Platform.Protocol.Tables;
using Platform.Protocol.XocDia.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The golden record of Sunwin's classic Xóc Đĩa (gid 9) taken BEFORE the host plays a second version of the classic tables — the
/// generation-B portals' seven gates, code 2009 (docs/cong/go88/HOP-DONG-XOC-DIA.md §18 H0) — and never edited after it: the split
/// must leave every byte of this record as it is.
/// <para>
/// The real game host, its production schedule, a fresh database, and the admin's set-cầu (sign-up closed, the lab gate) making
/// table 1's first two rounds 3 white and 0 white. Six players at the table, every other one on the MessagePack socket the client
/// opens by default, the rest on the JSON one: what they are told of the two rounds — the start, their bets taken and refused (a
/// seventh gate among them), the snapshot while bets are taken and after the bowl is lifted, the others' bets, the finish that pays,
/// and the game's closing — and what the database holds of the rounds, their bets and the wallets.
/// </para>
/// <para>
/// Each frame is held to the bytes its own codec gives its decoded self (so a frame's encoding is in the record too), then two
/// values that are not the game's are put in words: a player's id (its <c>uid</c>, and the avatar its id gives) by the player's
/// letter, and <c>rmT</c>, the milliseconds left of the bets, by 0. 901 is told at beats the clock places: the record keeps what all
/// of a round's 901 told, each player's last total on each gate and the gates' last totals.
/// </para>
/// </summary>
public sealed class XocDiaClassicGoldenTests(PostgresFixture fixture, ITestOutputHelper output)
{
    private const short ClassicGame = 9;
    private const short Table = 1;
    private const long Grant = 10_000_000;

    /// <summary>
    /// The record's digest, taken on the host as it stood at main d8280613 (three runs, the same). First taken at main d54f7ec8 when
    /// D and F joined without waiting for C and E to be seated: whether their 202 listed C and E was then the narrator's tick's to
    /// decide, and the record held one way only by luck. Taken again, once, when the joins were made to wait (<c>UntilSeatedAsync</c>);
    /// those two lists are the only lines that changed.
    /// </summary>
    private const string Golden = "df54d66f2e6a88a425ff42d3a974de5dbe1ebc059d65c0b904e4227b91b8e419";

    private static readonly TimeSpan Round = TimeSpan.FromSeconds(45);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_rounds_of_the_classic_game_are_told_settled_and_closed_as_the_record_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(ClassicGame, open: true, "the tests", "open for the golden record", Ct));
        await SetCoinsAsync(db, 1, 1, 1, 0);
        await using var host = new GoldenHost(db);
        var players = new Dictionary<char, SignedIn>();
        foreach (var letter in "ABCDEF")
        {
            players[letter] = await host.SignUpAsync($"xdgolden{letter}", $"xdgoldenshow{letter}");
        }

        var record = new Record(players);
        var room = XocDiaClassicWire.RoomOf(Table);

        // A in JSON, B in MessagePack: at the table in its first round, whatever its phase.
        await using var a = await host.LogInAsync(players['A'], json: true);
        await using var b = await host.LogInAsync(players['B'], json: false);
        await a.JoinWhenPlayingAsync(room);
        await b.JoinWhenPlayingAsync(room);

        // The first round's finish: 3 white, nobody bet.
        foreach (var (letter, client) in new[] { ('A', a), ('B', b) })
        {
            record.Add(letter, "r1.907", await client.NextAsync(XocDiaClassicWire.FinishGame, body => (long)body["rt"]! == 3, Round));
        }

        // The second round's coins set before it closes: 0 white.
        await SetCoinsAsync(db, 0, 0, 0, 0);
        record.Add('A', "r2.904", await a.NextAsync(XocDiaClassicWire.StartGame, within: Round));
        record.Add('B', "r2.904", await b.NextAsync(XocDiaClassicWire.StartGame, within: Round));
        var started = a.Count;
        var startedB = b.Count;
        await Task.Delay(TimeSpan.FromSeconds(3.5), Ct);

        // Bets taken: A on Chẵn and 4 Đỏ, B on Lẻ and 3 Trắng. Refused: a seventh gate, below the table's least, nothing.
        await BetAsync(a, room, 2, 1_000, record, 'A', "r2.900.chan");
        await BetAsync(a, room, 0, 1_000, record, 'A', "r2.900.4do");
        await BetAsync(b, room, 5, 5_000, record, 'B', "r2.900.le");
        await BetAsync(b, room, 3, 1_000, record, 'B', "r2.900.3trang");
        await RefusedAsync(a, room, 6, 1_000, record, 'A', "r2.1.gate6");
        await RefusedAsync(b, room, 6, 1_000, record, 'B', "r2.1.gate6");
        await RefusedAsync(a, room, 0, 500, record, 'A', "r2.1.below");
        await RefusedAsync(a, room, 5, 0, record, 'A', "r2.1.zero");

        // Each told the other's bets, so the table knows them all: then C in JSON, D in MessagePack join while bets are taken.
        await a.UntilOthersHoldAsync(started, players['B'], new() { [3] = 1_000, [5] = 5_000 });
        await b.UntilOthersHoldAsync(startedB, players['A'], new() { [0] = 1_000, [2] = 1_000 });
        await using var c = await host.LogInAsync(players['C'], json: true);
        record.Add('C', "r2.202.betting", await c.JoinAsync(room));
        await a.UntilSeatedAsync(players['C']);
        await using var d = await host.LogInAsync(players['D'], json: false);
        record.Add('D', "r2.202.betting", await d.JoinAsync(room));

        // The finish that pays: 0 white — 4 Đỏ and Chẵn win, Lẻ and 3 Trắng lose.
        foreach (var (letter, client) in new[] { ('A', a), ('B', b), ('C', c), ('D', d) })
        {
            record.Add(letter, "r2.907", await client.NextAsync(XocDiaClassicWire.FinishGame, body => (long)body["rt"]! == 0, Round));
        }

        record.AddOthers('A', "r2.901", a.Since(started, XocDiaClassicWire.OthersBet));
        record.AddOthers('B', "r2.901", b.Since(startedB, XocDiaClassicWire.OthersBet));

        // E in JSON, F in MessagePack join after the bowl is lifted: the road holds both rounds.
        await using var e = await host.LogInAsync(players['E'], json: true);
        record.Add('E', "r2.202.finished", await e.JoinAsync(room));
        await a.UntilSeatedAsync(players['E']);
        await using var f = await host.LogInAsync(players['F'], json: false);
        record.Add('F', "r2.202.finished", await f.JoinAsync(room));

        // The operator closes the game: the seated are told it is closing.
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(ClassicGame, open: false, "the tests", "closed for the golden record", Ct));
        record.Add('A', "closing.7", await a.NextAsync(XocDiaClassicWire.MessageInGame, within: Round));
        record.Add('B', "closing.7", await b.NextAsync(XocDiaClassicWire.MessageInGame, within: Round));

        // The database: table 1's two rounds, the second's bets, positions and gates, every wallet; the ledger reconciles.
        record.Line("db.rounds", await db.ScalarAsync<string>(
            $"""
            SELECT string_agg(format('%s/%s%s%s%s/%s', status, coin1, coin2, coin3, coin4, min_stake), ' ' ORDER BY opens_at)
              FROM (SELECT * FROM game.xocdia_round WHERE game_id = {ClassicGame} AND room = {Table} ORDER BY opens_at LIMIT 2) AS r
            """));
        var second = $"(SELECT id FROM game.xocdia_round WHERE game_id = {ClassicGame} AND room = {Table} ORDER BY opens_at OFFSET 1 LIMIT 1)";
        var letters = $"(VALUES {string.Join(", ", players.Select(pair => $"({pair.Value.PlayerId}, '{pair.Key}')"))}) AS l(id, letter)";
        record.Line("db.bets", await db.ScalarAsync<string>(
            $"SELECT string_agg(format('%s:%s:%s', l.letter, b.gate, b.amount), ' ' ORDER BY l.letter, b.gate, b.amount) FROM game.xocdia_bet AS b JOIN {letters} ON l.id = b.player_id WHERE b.round_id = {second}"));
        record.Line("db.positions", await db.ScalarAsync<string>(
            $"SELECT string_agg(format('%s:%s:%s', l.letter, p.stake, p.returned), ' ' ORDER BY l.letter) FROM game.xocdia_round_player AS p JOIN {letters} ON l.id = p.player_id WHERE p.round_id = {second}"));
        record.Line("db.gates", await db.ScalarAsync<string>(
            $"SELECT string_agg(format('%s:%s', gate, stake), ' ' ORDER BY gate) FROM game.xocdia_round_gate WHERE round_id = {second}"));
        foreach (var (letter, player) in players)
        {
            record.Line($"db.wallet.{letter}", (await db.ScalarAsync<long>(
                $"SELECT balance FROM ledger.account WHERE owner_id = {player.PlayerId} AND kind = 1")).ToString(CultureInfo.InvariantCulture));
        }

        await LedgerProbe.AssertReconciledAsync(db, (await LedgerProbe.SnapshotAsync(db, Ct)).Transactions, Ct);

        foreach (var line in record.Lines)
        {
            output.WriteLine(line);
        }

        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', record.Lines))));
        output.WriteLine($"digest {digest}");
        Assert.Equal(Golden, digest);
    }

    private static async Task BetAsync(GoldenClient client, long room, int gate, long amount, Record record, char letter, string what)
    {
        await client.SendAsync(ClientFrames.Room(room, XocDiaClassicWire.SelfBet, new JsonObject { ["eid"] = gate, ["v"] = amount }));
        record.Add(letter, what, await client.NextAsync(XocDiaClassicWire.SelfBet, within: Round));
    }

    private static async Task RefusedAsync(GoldenClient client, long room, int gate, long amount, Record record, char letter, string what)
    {
        await client.SendAsync(ClientFrames.Room(room, XocDiaClassicWire.SelfBet, new JsonObject { ["eid"] = gate, ["v"] = amount }));
        record.Add(letter, what, await client.NextAsync(TableWire.Error, within: Round));
    }

    /// <summary>A pending set-cầu of table 1, written as the owner: the next round of the table to close shows these coins (1 white).</summary>
    private static async Task SetCoinsAsync(TestDatabase db, int coin1, int coin2, int coin3, int coin4)
    {
        await using var insert = db.Admin.CreateCommand(
            $"INSERT INTO game.xocdia_result_override (game_id, room, coin1, coin2, coin3, coin4, created_by) VALUES ({ClassicGame}, {Table}, {coin1}, {coin2}, {coin3}, {coin4}, 'admin:golden')");
        await insert.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>The record: one line a frame or a fact, each player's id and avatar put as its letter.</summary>
    private sealed class Record(IReadOnlyDictionary<char, SignedIn> players)
    {
        public List<string> Lines { get; } = [];

        public void Line(string what, string value) => Lines.Add($"{what} {value}");

        /// <summary>A frame as its socket was told it: held to its own codec's bytes, then the ids and the time left put in words.</summary>
        public void Add(char letter, string what, Told told)
        {
            var again = told.Json ? WireCodec.EncodeJson(told.Frame) : WireCodec.EncodeMessagePack(told.Frame);
            Assert.True(again.AsSpan().SequenceEqual(told.Raw), $"{letter} {what}: the bytes told are not the frame's own codec's.");
            var shown = (JsonArray)Named(told.Frame.DeepClone())!;
            if (shown[1] is JsonObject body && body["rmT"] is not null)
            {
                body["rmT"] = 0;
            }

            var bytes = told.Json ? WireCodec.EncodeJson(shown) : WireCodec.EncodeMessagePack(shown);
            Lines.Add($"{letter} {what} {(told.Json ? "json" : "msgpack")} {shown.ToJsonString()} {Convert.ToHexStringLower(bytes)}");
        }

        /// <summary>What a round's 901 told one socket, all together: each player's last total on each gate, and the gates' last totals.</summary>
        public void AddOthers(char letter, string what, IReadOnlyList<Told> told)
        {
            Assert.NotEmpty(told);
            var held = new SortedDictionary<string, SortedDictionary<long, long>>(StringComparer.Ordinal);
            JsonNode? gates = null;
            foreach (var frame in told)
            {
                var body = (JsonObject)frame.Frame[1]!;
                gates = body["ets"]!.DeepClone();
                foreach (var row in body["ps"]!.AsArray())
                {
                    var stakes = held.TryGetValue((string)row!["uid"]!, out var known) ? known : held[(string)row["uid"]!] = new();
                    foreach (var stake in row["b"]!.AsArray())
                    {
                        stakes[(long)stake!["eid"]!] = (long)stake["v"]!;
                    }
                }
            }

            var rows = string.Join(' ', held.Select(row => $"{Named(JsonValue.Create(row.Key))!.GetValue<string>()}:{string.Join(',', row.Value.Select(stake => $"{stake.Key}={stake.Value}"))}"));
            Lines.Add($"{letter} {what} {rows} ets {gates!.ToJsonString()}");
        }

        /// <summary>
        /// The frame with every string that is a player's uid (<see cref="TableWire.Uid"/>) or the avatar its id gives
        /// (<see cref="Avatars.UrlFor"/>) put as the player's letter — a value, never a part of one.
        /// </summary>
        private JsonNode? Named(JsonNode? node)
        {
            switch (node)
            {
                case JsonArray array:
                    for (var i = 0; i < array.Count; i++)
                    {
                        array[i] = Named(array[i]?.DeepClone());
                    }

                    return array;
                case JsonObject body:
                    foreach (var key in body.Select(pair => pair.Key).ToList())
                    {
                        body[key] = Named(body[key]?.DeepClone());
                    }

                    return body;
                case JsonValue value when value.TryGetValue<string>(out var text):
                    foreach (var (letter, player) in players)
                    {
                        if (text == TableWire.Uid(player.PlayerId))
                        {
                            return JsonValue.Create($"<{letter}>");
                        }

                        if (text == Avatars.UrlFor(player.PlayerId))
                        {
                            return JsonValue.Create($"<avatar {letter}>");
                        }
                    }

                    return value;
                default:
                    return node;
            }
        }
    }

    /// <summary>A frame as a socket was told it: its bytes, the frame they are, and the codec.</summary>
    private sealed record Told(byte[] Raw, JsonArray Frame, bool Json);

    /// <summary>The real game host on an in-memory server, its own schedule, the lab gate closed (sign-up closed): the set-cầu holds.</summary>
    private sealed class GoldenHost(TestDatabase db) : GameHostFactory
    {
        private static readonly ClientInfo Device = new("device-xdgolden", 4, IPAddress.Loopback, "test-agent/1.0");

        public async Task<SignedIn> SignUpAsync(string username, string displayName)
        {
            var result = await Services.GetRequiredService<IIdentityService>().SignUpAsync(new SignupRequest(username, "secret123", displayName, null, Device), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        /// <summary>The lobby's socket — JSON, or MessagePack, the client's default —, its "Simms" zone logged in as the client does.</summary>
        public async Task<GoldenClient> LogInAsync(SignedIn player, bool json)
        {
            var path = json ? "/ws/cardgame-json?token=" : "/ws/cardgame?token=";
            var socket = await Server.CreateWebSocketClient().ConnectAsync(new Uri(Server.BaseAddress, path + Uri.EscapeDataString(player.Tokens.WsToken)), Ct);
            var client = new GoldenClient(socket, json);
            await client.SendAsync(ClientFrames.LogIn(TableWire.Zone, player.Tokens.Signature));
            Assert.Equal("[1,true]", (await client.ReceiveAsync(Round)).Frame.ToJsonString());
            await client.NextAsync(TableWire.UserInfo, within: Round);
            return client;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", Grant.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting(IdentityOptions.RegistrationOpenKey, "false");
        }
    }

    /// <summary>
    /// The client's side of the lobby's socket: every frame read as it comes (so the socket's keep-alive is answered while the test
    /// waits on another), kept with its bytes.
    /// </summary>
    private sealed class GoldenClient : IAsyncDisposable
    {
        private readonly WebSocket _socket;
        private readonly bool _json;
        private readonly Channel<Told> _frames = Channel.CreateUnbounded<Told>();
        private readonly List<Told> _seen = [];
        private readonly SemaphoreSlim _sending = new(1, 1);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _reading;

        public GoldenClient(WebSocket socket, bool json)
        {
            _socket = socket;
            _json = json;
            _reading = Task.Run(ReadAsync);
        }

        /// <summary>How many frames were taken so far: a mark for <see cref="Since"/>.</summary>
        public int Count => _seen.Count;

        public async Task SendAsync(JsonArray frame)
        {
            await _sending.WaitAsync(Ct);
            try
            {
                await (_json
                    ? _socket.SendAsync(WireCodec.EncodeJson(frame), WebSocketMessageType.Text, true, Ct)
                    : _socket.SendAsync(WireCodec.EncodeMessagePack(frame), WebSocketMessageType.Binary, true, Ct));
            }
            finally
            {
                _sending.Release();
            }
        }

        /// <summary>The frames of <paramref name="cmd"/> taken since <paramref name="mark"/>.</summary>
        public IReadOnlyList<Told> Since(int mark, long cmd) => [.. _seen.Skip(mark).Where(told => Command(told.Frame) == cmd)];

        /// <summary>
        /// Until the 901 taken since <paramref name="mark"/> told, all together, that <paramref name="player"/> holds <paramref name="totals"/>
        /// on its gates: a 901 names a player in the beat its bets came, each gate it holds with its total.
        /// </summary>
        public async Task UntilOthersHoldAsync(int mark, SignedIn player, Dictionary<long, long> totals)
        {
            var uid = TableWire.Uid(player.PlayerId);
            while (true)
            {
                var held = new Dictionary<long, long>();
                foreach (var told in Since(mark, XocDiaClassicWire.OthersBet))
                {
                    foreach (var row in told.Frame[1]!["ps"]!.AsArray().Where(row => (string)row!["uid"]! == uid))
                    {
                        foreach (var stake in row!["b"]!.AsArray())
                        {
                            held[(long)stake!["eid"]!] = (long)stake["v"]!;
                        }
                    }
                }

                if (totals.All(total => held.GetValueOrDefault(total.Key) == total.Value))
                {
                    return;
                }

                await NextAsync(XocDiaClassicWire.OthersBet, within: Round);
            }
        }

        /// <summary>
        /// Until this socket is told <paramref name="player"/> came (200, t 1): the table has seated it, so a snapshot read from now on
        /// lists it. The narrator seats a player at its next tick after the join, so without this wait the next socket's 202 lists
        /// the player or not as the tick falls.
        /// </summary>
        public async Task UntilSeatedAsync(SignedIn player) =>
            await NextAsync(TableWire.SeatChange, body => (long)body["t"]! == 1 && (string)body["p"]!["uid"]! == TableWire.Uid(player.PlayerId), Round);

        /// <summary>A JoinRoom of <paramref name="roomId"/>, answered and shown the table (202).</summary>
        public async Task<Told> JoinAsync(long roomId)
        {
            await SendAsync(ClientFrames.Join(roomId));
            var answer = await NextFrameAsync(frame => (long)frame[0]! == TableWire.JoinRoomResponse, Round);
            Assert.Equal($"[3,true,0,{roomId},\"\"]", answer.Frame.ToJsonString());
            return await NextAsync(TableWire.Snapshot, within: Round);
        }

        /// <summary>A JoinRoom of <paramref name="roomId"/>, sent again until the game plays (a closed game refuses it).</summary>
        public async Task JoinWhenPlayingAsync(long roomId)
        {
            var patience = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                await SendAsync(ClientFrames.Join(roomId));
                var answer = await NextFrameAsync(frame => (long)frame[0]! == TableWire.JoinRoomResponse, Round);
                if ((bool)answer.Frame[1]!)
                {
                    await NextAsync(TableWire.Snapshot, within: Round);
                    return;
                }

                Assert.True(patience.Elapsed < Round, $"The table never took a join: {answer.Frame.ToJsonString()}");
                await Task.Delay(200, Ct);
            }
        }

        public Task<Told> NextAsync(long cmd, Func<JsonObject, bool>? where = null, TimeSpan? within = null) =>
            NextFrameAsync(frame => Command(frame) == cmd && (where is null || where((JsonObject)frame[1]!)), within ?? Round);

        public Task<Told> ReceiveAsync(TimeSpan within) => NextFrameAsync(_ => true, within);

        private async Task<Told> NextFrameAsync(Func<JsonArray, bool> match, TimeSpan within)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(within);
            try
            {
                while (true)
                {
                    var told = await _frames.Reader.ReadAsync(timeout.Token);
                    _seen.Add(told);
                    if (match(told.Frame))
                    {
                        return told;
                    }
                }
            }
            catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
            {
                throw new Xunit.Sdk.XunitException($"No frame looked for came; read so far: {string.Join(" ", _seen.Select(seen => seen.Frame.ToJsonString()))}");
            }
            catch (ChannelClosedException closed)
            {
                throw new Xunit.Sdk.XunitException($"The socket closed: {closed.InnerException?.Message ?? _socket.CloseStatusDescription}.");
            }
        }

        private async Task ReadAsync()
        {
            var buffer = new byte[64 * 1024];
            try
            {
                while (true)
                {
                    var length = 0;
                    while (true)
                    {
                        if (length == buffer.Length)
                        {
                            Array.Resize(ref buffer, buffer.Length * 2);
                        }

                        var result = await _socket.ReceiveAsync(buffer.AsMemory(length), _stop.Token);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            _frames.Writer.TryComplete(new InvalidOperationException($"closed {_socket.CloseStatus} {_socket.CloseStatusDescription}"));
                            return;
                        }

                        length += result.Count;
                        if (result.EndOfMessage)
                        {
                            Assert.Equal(_json ? WebSocketMessageType.Text : WebSocketMessageType.Binary, result.MessageType);
                            break;
                        }
                    }

                    var raw = buffer.AsSpan(0, length).ToArray();
                    var frame = (JsonArray)(_json ? WireCodec.DecodeJson(raw, int.MaxValue) : WireCodec.DecodeMessagePack(raw, int.MaxValue))!;
                    await _frames.Writer.WriteAsync(new Told(raw, frame, _json));
                }
            }
            catch (Exception fault)
            {
                _frames.Writer.TryComplete(fault);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _socket.Abort();
            try
            {
                await _reading;
            }
            catch (OperationCanceledException)
            {
            }

            _socket.Dispose();
            _stop.Dispose();
            _sending.Dispose();
        }

        private static long? Command(JsonArray frame) =>
            frame.Count > 1 && (long)frame[0]! == TableWire.ExtensionResponse && frame[1] is JsonObject body && body["cmd"] is { } cmd ? (long)cmd : null;
    }
}
