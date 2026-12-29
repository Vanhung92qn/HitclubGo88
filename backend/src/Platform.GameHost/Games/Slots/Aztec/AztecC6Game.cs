using System.Globalization;
using System.Text.Json.Serialization;
using Games.Slots;
using Games.Slots.Aztec;
using Games.Slots.Cc30;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.C6;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots.Cc30;

namespace Platform.GameHost.Games.Slots.Aztec;

/// <summary>
/// Kho Báu Aztec over the C6 wire (docs/cong/go88/HOP-DONG-AZTEC.md): the four REST calls its client makes, answered out of
/// the cc30 slot family's session store. 🔴 The MONEY is the family's and not a line of it is new here — one ledger
/// transaction a step, one idempotency key a step, the switch read inside it — and this class is the transport alone: it
/// reads which step the client is asking for, hands the store the order, and turns what came back into the client's frame.
/// </summary>
internal sealed class AztecC6Game(AztecC6Services services) : IC6Game
{
    private static readonly AztecGame Rules = new();

    /// <summary>The bets the client offers, in coins: the ladder's plain spin at every bet level (GM:489-496).</summary>
    private static readonly long[] BetAmounts =
        [.. AztecGame.Ladder.Coins.Select(coin => checked(coin * AztecGame.CoinsASpin))];

    /// <summary>What the bet selector starts on for a player who has never played (GM:495, <c>base_bet</c>).</summary>
    private static readonly long BaseBet =
        AztecGame.Ladder.At(AztecGame.DefaultBetLevel, AztecGame.PlainExtraLevel)!.Value.TotalBet;

    public string ServiceId => Rules.ServiceId;

    public short GameId => AztecGame.Gid;

    public async Task<object> GameInfoAsync(Session player, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (await services.Database.BoundedAsync(ct => services.Switches.ReadAsync(GameId, ct), cancellationToken)
            .ConfigureAwait(false) is not { Open: true })
        {
            throw C6RefusedException.GameClosed();
        }

        var wallet = await WalletAsync(player.PlayerId, cancellationToken).ConfigureAwait(false);
        var newest = await services.Database
            .BoundedAsync(ct => services.Sessions.NewestAsync(player.PlayerId, GameId, ct), cancellationToken)
            .ConfigureAwait(false);
        var at = services.Time.GetUtcNow();

        // 🔴 Even a player who has never spun is given a whole frame: the client throws on a last_state with no board
        // (AD:7-11) and would never leave its loading scene.
        var last = newest is null
            ? AztecFrames.Idle(
                player.PlayerId,
                0,
                AztecGame.Ladder.At(AztecGame.DefaultBetLevel, AztecGame.PlainExtraLevel)!.Value,
                wallet,
                services.Random,
                at)
            : AztecFrames.Of(player.PlayerId, newest, wallet, at);

        return new C6AztecGameInfo(
            new C6AztecUser(C6Wire.Currency, player.DisplayName, wallet),
            new C6AztecGameBlock(last, new C6AztecConfig(BetAmounts, BaseBet)));
    }

    public async Task<object> SpinAsync(Session player, C6SpinAsk ask, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(ask);

        // 🔴 Trap 1. The client sends the SAME spin id on every retry of a call it lost the answer to (AC:311, :430), so the
        // first thing asked is whether this id has already been played: it is answered from its step, and nothing is played
        // a second time and nothing charged a second time.
        if (await services.Database
                .BoundedAsync(ct => services.Sessions.FindAsync(player.PlayerId, ask.SpinId, ct), cancellationToken)
                .ConfigureAwait(false) is { } answered)
        {
            if (answered.GameId != GameId)
            {
                throw C6RefusedException.Protocol("that spin id was played at another game");
            }

            // The same key with ANOTHER bet is another spin, and answering the first one would hide it. Only the spin that
            // OPENS a session carries a bet: a cascade step and a free spin are staked by the session, and the bet_amount
            // the client sends with them says nothing (trap 2).
            if (answered.Command == PlayCommand.NormalSpin)
            {
                var wanted = BetOf(ask) ?? throw C6RefusedException.Protocol("the bet is not one of the game's");
                if (wanted.BetLevel != answered.BetLevel || wanted.ExtraLevel != answered.ExtraLevel)
                {
                    throw C6RefusedException.Protocol("that spin id was played at another bet");
                }
            }

            return await FrameAsync(player, answered, cancellationToken).ConfigureAwait(false);
        }

        var open = await services.Database
            .BoundedAsync(ct => services.Sessions.OpenSessionOfAsync(player.PlayerId, GameId, ct), cancellationToken)
            .ConfigureAwait(false);
        Cc30SlotResult result;
        if (open is not null)
        {
            if (!string.Equals(ask.SpinId, AztecIds.Step(open.SessionId, open.Version + 1), StringComparison.Ordinal))
            {
                throw C6RefusedException.Protocol("the spin id is not the one the open session waits for");
            }

            // 🔴 Trap 2. A buy while a session is open would charge fifty bets for a step the player already owns.
            if (ask.FeatureBuy != 0)
            {
                throw C6RefusedException.Protocol("a free round cannot be bought while a session is open");
            }

            // Straight to the store, NOT through the query budget: a money transaction is never cut off part-way.
            result = await services.Sessions.AdvanceAsync(
                new Cc30StepOrder(GameId, player.PlayerId, ask.SpinId, open.Next, 0),
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // A person the admin banned from this game opens no session (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, gate G7); one that is
            // open goes on to its end, above (Q5). A host that cannot tell says "busy": the client asks again with this same spin id.
            if (services.Restrictions?.Check(player.PlayerId, GameId) is { IsAllowed: false } access)
            {
                throw access.Kind == GameAccessKind.Banned ? C6RefusedException.Banned() : C6RefusedException.Busy();
            }

            var newest = await services.Database
                .BoundedAsync(ct => services.Sessions.NewestAsync(player.PlayerId, GameId, ct), cancellationToken)
                .ConfigureAwait(false);
            if (!string.Equals(ask.SpinId, AztecIds.Open(player.PlayerId, newest?.SessionId ?? 0), StringComparison.Ordinal))
            {
                throw C6RefusedException.Protocol("the spin id is not the one that opens the next session");
            }

            var bet = BetOf(ask) ?? throw C6RefusedException.Protocol("the bet is not one of the game's");
            var sessionId = await services.Database
                .BoundedAsync(ct => services.Sessions.NextSessionIdAsync(ct), cancellationToken)
                .ConfigureAwait(false);
            result = await services.Sessions.SpinAsync(
                new Cc30SpinOrder(sessionId, Guid.NewGuid(), GameId, player.PlayerId, player.LoginId, bet.Id, ask.SpinId),
                cancellationToken).ConfigureAwait(false);
        }

        if (result.Refusal is { } refusal)
        {
            throw Refused(refusal);
        }

        return await FrameAsync(
            player,
            result.Played ?? throw new InvalidOperationException("A step of Kho Báu Aztec that is neither played nor refused."),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<object> TicketsAsync(Session player, int page, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(player);
        var read = await services.Database
            .BoundedAsync(ct => services.History.SessionsAsync(player.PlayerId, GameId, (page - 1) * limit, limit, ct), cancellationToken)
            .ConfigureAwait(false);
        var items = read.Lines
            .Select(line => new C6AztecTicket(
                TicketOf(line.PublicId),
                line.FreeSpins > 0,
                line.OpenedAt.ToUnixTimeMilliseconds(),
                line.TotalBet,
                checked(line.Won - line.TotalBet)))
            .ToList();
        return new C6AztecTickets(
            items,
            limit,
            page,
            read.Total,
            // The page's own sums: the client's two totals sit over the ten rows it is showing.
            items.Sum(item => item.TotalBet),
            items.Sum(item => item.Profit));
    }

    public async Task<object> TicketAsync(Session player, string ticket, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(player);
        var publicId = PublicIdOf(ticket) ?? throw C6RefusedException.Protocol("that is not a ticket of this game");
        var record = await services.Database
            .BoundedAsync(ct => services.History.SessionAsync(player.PlayerId, GameId, publicId, ct), cancellationToken)
            .ConfigureAwait(false)
            ?? throw C6RefusedException.Protocol("no such ticket");
        var balances = await services.Database
            .BoundedAsync(ct => services.Balances.OfSessionAsync(player.PlayerId, SessionIdOf(record), ct), cancellationToken)
            .ConfigureAwait(false);

        // When the player staked it: the ledger's own stamp on the first step that moved money. A session that moved none
        // has no stamp at all, and the client shows the epoch rather than a time we made up.
        var opened = Cc30SlotStepBalances.OpenedAt(balances) ?? DateTimeOffset.UnixEpoch;
        return new C6AztecTicketDetail(
            TicketOf(record.PublicId),
            opened.ToUnixTimeMilliseconds(),
            record.TotalBet,
            checked(record.Won - record.TotalBet),
            [.. record.Steps.Select(step => AztecFrames.Of(
                player.PlayerId,
                step,
                Cc30SlotStepBalances.Of(balances, step.Version),
                opened))]);
    }

    /// <summary>The wallet as it now stands; what every live frame's <c>current_balance</c> is.</summary>
    private async Task<long> WalletAsync(long playerId, CancellationToken cancellationToken)
    {
        var balances = await services.Database
            .BoundedAsync(ct => services.Ledger.ReadPlayerBalancesAsync([playerId], ct), cancellationToken)
            .ConfigureAwait(false);
        return balances.Count == 1
            ? balances[0].Gold
            : throw new InvalidOperationException($"Player {playerId} has no ledger accounts.");
    }

    /// <summary>
    /// The step's frame, with the wallet read AFTER it committed. 🔴 Read, not worked out: the wallet moved for reasons of
    /// its own between the client's calls, and a number we computed would be a plausible lie.
    /// <para>
    /// The sockets are told to hold the step's own win back until the client has played it out
    /// (<see cref="C6Sockets.Stepped"/>): the label follows the push alone and snaps to it, and this step committed before
    /// the reels have begun to turn. Every frame this builds is one the client is about to play -- a frame out of the
    /// history is built straight from <see cref="AztecFrames.Of"/>, and holds nothing.
    /// </para>
    /// </summary>
    private async Task<object> FrameAsync(Session player, Cc30SlotPlayed played, CancellationToken cancellationToken)
    {
        var frame = AztecFrames.Of(
            player.PlayerId,
            played,
            await WalletAsync(player.PlayerId, cancellationToken).ConfigureAwait(false),
            services.Time.GetUtcNow());
        if (frame.SpinInfo.CurrentBalance is { } wallet)
        {
            services.Sockets.Stepped(
                player.PlayerId,
                checked(wallet - frame.SpinInfo.SingleStepAmountWon),
                wallet);
        }

        return frame;
    }

    /// <summary>The bet the ask names: its coins at the plain extra level, or at the buy's. Null for a bet the ladder has not got.</summary>
    private static CoinBet? BetOf(C6SpinAsk ask)
    {
        if (ask.BetAmount <= 0 || ask.BetAmount % AztecGame.CoinsASpin != 0)
        {
            return null;
        }

        var coin = ask.BetAmount / AztecGame.CoinsASpin;
        var extra = ask.FeatureBuy == 0 ? AztecGame.PlainExtraLevel : AztecGame.BuyExtraLevel;
        for (var level = 1; level <= AztecGame.Ladder.Coins.Count; level++)
        {
            if (AztecGame.Ladder.Coins[level - 1] == coin)
            {
                return AztecGame.Ladder.At(level, extra);
            }
        }

        return null;
    }

    /// <summary>
    /// The ticket id the client lists and asks the detail by. Its first part up to the underscore is what the detail popup
    /// shows as the transaction id (T778/C6_AZTEC_HistoryApiAdapter.ts:15, :39), so the session's public id is split in two:
    /// the client shows the head and we read the whole of it back.
    /// </summary>
    private static string TicketOf(Guid publicId)
    {
        var text = publicId.ToString("N", CultureInfo.InvariantCulture);
        return string.Concat(text.AsSpan(0, 8), "_", text.AsSpan(8));
    }

    private static Guid? PublicIdOf(string ticket) =>
        ticket is not null && ticket.Length == 33 && ticket[8] == '_'
        && Guid.TryParseExact(string.Concat(ticket.AsSpan(0, 8), ticket.AsSpan(9)), "N", out var publicId)
            ? publicId
            : null;

    /// <summary>The session's id, for the ledger read: its steps all carry it.</summary>
    private static long SessionIdOf(Cc30SessionRecord record) => record.Steps.Count > 0 ? record.Steps[0].SessionId : 0;

    /// <summary>A refusal of the store as a code the client knows (<see cref="C6Wire"/>).</summary>
    private static C6RefusedException Refused(Cc30SlotRefusal refusal) => refusal switch
    {
        Cc30SlotRefusal.GameClosed => C6RefusedException.GameClosed(),
        Cc30SlotRefusal.SessionEnded => C6RefusedException.LoginEnded(),
        Cc30SlotRefusal.InsufficientFunds => C6RefusedException.NotEnoughMoney(),
        // Say it again with the same id: the session moved under this call and the next one reads where it stands.
        Cc30SlotRefusal.Busy => C6RefusedException.Busy(),
        _ => C6RefusedException.Protocol(string.Create(CultureInfo.InvariantCulture, $"the step was refused ({refusal})")),
    };
}

/// <summary>What Kho Báu Aztec's C6 answers are built from.</summary>
internal sealed record AztecC6Services(
    Cc30SlotSessionStore Sessions,
    Cc30SlotHistoryStore History,
    Cc30SlotStepBalances Balances,
    IGameSwitches Switches,
    ILedgerAccounts Ledger,
    DatabaseWork Database,
    C6Sockets Sockets,
    TimeProvider Time,
    IRandomSource Random,
    PlayerRestrictions? Restrictions);

// ---------------------------------------------------------------------------------------------------------------------
// What the three calls that are not a spin answer. Names as the client reads them (GM:197-205, T778/C6_AZTEC_HistoryApiAdapter.ts).
// ---------------------------------------------------------------------------------------------------------------------

/// <summary>GM:197-205: <c>data.user</c> and <c>data.game</c>.</summary>
internal sealed record C6AztecGameInfo(
    [property: JsonPropertyName("user")] C6AztecUser User,
    [property: JsonPropertyName("game")] C6AztecGameBlock Game);

/// <summary>GM:207, :217, :968-977 — the currency the amounts are shown in, the name over the avatar, and the wallet.</summary>
internal sealed record C6AztecUser(
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("fullname")] string Fullname,
    [property: JsonPropertyName("main_balance")] long MainBalance);

internal sealed record C6AztecGameBlock(
    [property: JsonPropertyName("last_state")] C6AztecFrame LastState,
    [property: JsonPropertyName("config")] C6AztecConfig Config);

/// <summary>GM:489-496: the bets the selector offers, and the one it starts on.</summary>
internal sealed record C6AztecConfig(
    [property: JsonPropertyName("bet_amounts")] IReadOnlyList<long> BetAmounts,
    [property: JsonPropertyName("base_bet")] long BaseBet);

/// <summary>HistoryApiAdapter:7-18 — one finished round in the player's list.</summary>
internal sealed record C6AztecTicket(
    [property: JsonPropertyName("ticket_id")] string TicketId,
    [property: JsonPropertyName("has_free_spin")] bool HasFreeSpin,
    [property: JsonPropertyName("bet_time")] long BetTime,
    [property: JsonPropertyName("total_bet")] long TotalBet,
    [property: JsonPropertyName("profit")] long Profit);

/// <summary>
/// HistoryApiAdapter:6-25. 🔴 <c>items</c> is always sent: the adapter calls <c>.map</c> on it without a guard, and a
/// missing one throws inside the popup.
/// </summary>
internal sealed record C6AztecTickets(
    [property: JsonPropertyName("items")] IReadOnlyList<C6AztecTicket> Items,
    [property: JsonPropertyName("limit")] int Limit,
    [property: JsonPropertyName("page")] int Page,
    [property: JsonPropertyName("total")] long Total,
    [property: JsonPropertyName("ticket_total_bet")] long TicketTotalBet,
    [property: JsonPropertyName("ticket_total_profit")] long TicketTotalProfit);

/// <summary>HistoryApiAdapter:28-44 — one round with every step of it.</summary>
internal sealed record C6AztecTicketDetail(
    [property: JsonPropertyName("ticket_id")] string TicketId,
    [property: JsonPropertyName("bet_time")] long BetTime,
    [property: JsonPropertyName("total_bet")] long TotalBet,
    [property: JsonPropertyName("profit")] long Profit,
    [property: JsonPropertyName("spins")] IReadOnlyList<C6AztecFrame> Spins);
