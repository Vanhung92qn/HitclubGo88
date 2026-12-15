using System.Text.Json.Nodes;
using Games.Slots;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Slots;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Games.Slots;

/// <summary>How one version tells a spin and a subscription: what its client reads, and no more.</summary>
internal interface ISlotWire
{
    /// <summary>The version this tells; its gid is the machine's, the canonical id the stores, the bans and the admin know it by.</summary>
    ISlotMachine Machine { get; }

    /// <summary>
    /// The gid this wire's client names the game by — in its requests, and in every frame of the game it reads: 1300, 1302, 1304, its
    /// rows of 10000. The machine's own, unless the client knows this version under another one: the generation-B Kim Cương is 202 to
    /// its client and runs as 2202 (docs/cong/README.md §5; docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.1).
    /// </summary>
    short ClientGameId => Machine.GameId;

    JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots);

    JsonArray Spun(SlotSpinTaken spin);

    /// <summary>1304 as this version's client reads it: a mini slot's rows name no gid (HOP-DONG-MINI-SLOT.md §2.3).</summary>
    JsonArray Jackpots(IReadOnlyList<SlotJackpotShown> jackpots) => SlotFrames.Jackpots(ClientGameId, jackpots);
}

/// <summary>
/// A big slot on the wire (docs/HOP-DONG-SLOT-LON.md): its subscription tells the player's free spins and open X2 too, it
/// answers a trial spin, and a version with X2 tells a pick.
/// </summary>
internal interface IBigSlotWire : ISlotWire
{
    JsonArray Subscribed(IReadOnlyList<SlotJackpotShown> jackpots, IReadOnlyList<SlotFreeSpinsLeft> freeSpins, SlotGamblePlaying? gambling);

    /// <summary>
    /// 1300's answer, its frames sent together: the subscription alone, unless this version's client reads the jackpots only from 1304
    /// and needs them told at once (the generation-B Thần Tài, docs/cong/go88/HOP-DONG-SLOT-LON.md §3.3).
    /// </summary>
    IReadOnlyList<JsonArray> SubscribedFrames(IReadOnlyList<SlotJackpotShown> jackpots, IReadOnlyList<SlotFreeSpinsLeft> freeSpins, SlotGamblePlaying? gambling) =>
        [Subscribed(jackpots, freeSpins, gambling)];

    /// <summary>
    /// A spin's answer, its frames sent together and in order: the spin alone, unless this version's client is told a pop's sum in a frame
    /// of its own before the spin (the generation-B Thần Tài's 1310, docs/cong/go88/HOP-DONG-SLOT-LON.md §3.3).
    /// </summary>
    IReadOnlyList<JsonArray> SpunFrames(SlotSpinTaken spin) => [Spun(spin)];

    /// <summary>
    /// The answer to X2's stop (1309), told on every way out of it; null when this version's client reads none (Sunwin's). The
    /// generation-B Thần Tài's X2 stays on screen until it is answered (docs/cong/go88/HOP-DONG-SLOT-LON.md §3.7).
    /// </summary>
    JsonArray? Stopped() => null;

    JsonArray Trial(SlotTrialSpin spin);

    JsonArray Picked(SlotGamblePicked picked);
}

/// <summary>
/// A spin of the trial stake (1307): read as a real one, but no money, no row and no X2 (docs/THIET-KE-SLOT-LON.md Q12); always a win
/// (§19, CT1). Its pop pays, on screen, the pool's seed; its free spins are the socket's (CT1b), <see cref="FreeSpinsLeft"/> after it.
/// </summary>
internal sealed record SlotTrialSpin(long Stake, IReadOnlyList<short> Symbols, IReadOnlyList<LineWin> Lines, long Won, long JackpotWon, PickBonusRound? Bonus, long BonusWon)
{
    public long Paid => Won + BonusWon + JackpotWon;

    /// <summary>The trial's free spins left at its stake once it is spun: 1307's fss.</summary>
    public int FreeSpinsLeft { get; init; }

    /// <summary>The free spins it awarded: none for one of the socket's free spins, which awards none.</summary>
    public int FreeSpinsWon { get; init; }
}

/// <summary>
/// The versions a host's wire serves, each under the gid its client names it by (docs/cong/go88/THIET-KE-SOCKET-MINI.md §3.1): chosen
/// ONCE, with the host's dialect, which registers it (<c>SocketDialects</c>). A request names the client's gid; the stores, the bans and
/// the admin know the canonical one (<see cref="ISlotWire.Machine"/>); every frame goes out under the client's
/// (<see cref="ISlotWire.ClientGameId"/>). A gid it has no wire for is no game of this wire: never served, never listed — except an
/// unwired one (<see cref="IsUnwired"/>).
/// </summary>
internal sealed class SlotWireTable
{
    private readonly Dictionary<long, ISlotWire> _byClient = [];
    private readonly Dictionary<short, ISlotWire> _byMachine = [];
    private readonly HashSet<long> _unwired = [];

    /// <param name="wires">The versions served, each under its client's gid.</param>
    /// <param name="unwired">
    /// The gids of games this client opens a scene for and spins, whose wire is not written yet: a spin of one is told the game is paused
    /// rather than left to turn forever (docs/cong/go88/HOP-DONG-SLOT-LON.md §2). None of them is served.
    /// </param>
    public SlotWireTable(IReadOnlyList<ISlotWire> wires, IReadOnlyList<short>? unwired = null)
    {
        ArgumentNullException.ThrowIfNull(wires);
        foreach (var wire in wires)
        {
            if (!_byClient.TryAdd(wire.ClientGameId, wire))
            {
                throw new ArgumentException($"Two wires name the client's gid {wire.ClientGameId}.", nameof(wires));
            }

            if (!_byMachine.TryAdd(wire.Machine.GameId, wire))
            {
                throw new ArgumentException($"Two wires serve the game {wire.Machine.GameId}.", nameof(wires));
            }
        }

        foreach (var gid in unwired ?? [])
        {
            if (_byClient.ContainsKey(gid) || !_unwired.Add(gid))
            {
                throw new ArgumentException($"The client's gid {gid} is unwired twice, or served.", nameof(unwired));
            }
        }

        All = wires;
    }

    /// <summary>Every wire, in the order given.</summary>
    public IReadOnlyList<ISlotWire> All { get; }

    /// <summary>The wire of the gid a request names; null for a gid this client does not play.</summary>
    public ISlotWire? Of(long clientGameId) => _byClient.GetValueOrDefault(clientGameId);

    /// <summary>Whether the gid a request names is a game of this client with no wire yet: its spin is answered, paused.</summary>
    public bool IsUnwired(long clientGameId) => _unwired.Contains(clientGameId);

    /// <summary>The wire that serves a canonical id; null for a game this wire does not serve (2202 on Sunwin's).</summary>
    public ISlotWire? Serving(short gameId) => _byMachine.GetValueOrDefault(gameId);

    /// <summary>The canonical id of the gid a request names — the game a ban is read for —; a gid with no wire is left as it is.</summary>
    public int CanonicalOf(int clientGameId) => Of(clientGameId) is { } wire ? wire.Machine.GameId : clientGameId;

    /// <summary>The gid a frame of a canonical id names; one with no wire is left as it is.</summary>
    public int ClientOf(int gameId) => gameId is >= short.MinValue and <= short.MaxValue && Serving((short)gameId) is { } wire ? wire.ClientGameId : gameId;
}

/// <summary>What the versions with lines tell alike: <c>wls</c>, one entry a line paid.</summary>
internal static class LineWires
{
    public static JsonArray Spun(SlotSpinTaken spin) => Spun(spin.GameId, spin, spinId: null);

    /// <summary>A spin as a client that names the game <paramref name="gameId"/> reads it, with the spin's id for one that reads it.</summary>
    public static JsonArray Spun(short gameId, SlotSpinTaken spin, long? spinId) =>
        SlotFrames.LinesSpun(gameId, spin.Paid, spin.Symbols, spin.Lines.Select(line => new SlotLineShown(line.Line, line.Jackpot)), spinId);
}

/// <summary>What the big slots tell alike: a spin with its lines' money, free spins, bonus round and X2.</summary>
internal static class BigSlotWires
{
    public static JsonArray Spun(ISlotMachine machine, SlotSpinTaken spin) => BigSlotFrames.Spun(
        SlotWire.Spin,
        spin.GameId,
        spin.Paid,
        spin.Symbols,
        Lines(spin.Lines, spin.JackpotWon),
        spin.FreeSpinsLeft,
        Bonus(machine, spin.Bonus, spin.BonusWon),
        machine.Gamble is not null && !spin.Jackpot && Gamble.CanGamble(spin.Paid, MoneyLimits.MaxAbsoluteAmount) ? spin.Paid : null);

    public static JsonArray Trial(ISlotMachine machine, SlotTrialSpin spin) => BigSlotFrames.Spun(
        BigSlotWire.Trial, machine.GameId, spin.Paid, spin.Symbols, Lines(spin.Lines, spin.JackpotWon), spin.FreeSpinsLeft, Bonus(machine, spin.Bonus, spin.BonusWon), null);

    public static JsonArray Subscribed(ISlotMachine machine, IReadOnlyList<SlotJackpotShown> jackpots, IReadOnlyList<SlotFreeSpinsLeft> freeSpins, SlotGamblePlaying? gambling) =>
        BigSlotFrames.Subscribed(
            machine.GameId,
            jackpots,
            machine.Lines,
            [.. freeSpins.Select(free => new BigSlotFreeSpinsShown(free.Stake, free.Left, free.Lines))],
            machine.Gamble is not null,
            gambling?.Credit);

    private static IEnumerable<BigSlotLineShown> Lines(IReadOnlyList<LineWin> lines, long jackpotWon) =>
        lines.Select(line => new BigSlotLineShown(line.Line, line.Jackpot, line.Jackpot ? jackpotWon : line.Amount));

    private static BigSlotBonusShown? Bonus(ISlotMachine machine, PickBonusRound? round, long won) =>
        round is null ? null : new BigSlotBonusShown(round.Multiplier, round.Items, (machine.Bonus ?? throw new InvalidOperationException($"Game {machine.GameId} told a bonus round it does not have.")).TableOf(round), won);
}
