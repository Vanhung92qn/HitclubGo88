using Games.LoDe;

namespace Platform.Infrastructure.Games.LoDe;

/// <summary>A draw's status: the numbers of game.lode_draw.status (V130, V680).</summary>
public enum LoDeDrawStatus : short
{
    /// <summary>
    /// Siêu Tốc MD5 (2303) alone: made for the tickets bought ahead of it (Nuôi số), not open yet, no sheet. It takes tickets as an
    /// open draw does; it opens with its sheet and commitment (1), or is voided — its tickets refunded — when it could not open (4).
    /// </summary>
    Scheduled = 0,
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
}

/// <summary>How a draw's sheet was decided: the numbers of game.lode_draw.sheet_from (V130).</summary>
public enum LoDeSheetSource : short
{
    /// <summary>Drawn by the cryptographic generator (Lô Đề Nhanh).</summary>
    Drawn = 1,

    /// <summary>Set by the admin for this draw (P8).</summary>
    Set = 2,

    /// <summary>Chosen by the auto-lose lever among drawn candidates (P8).</summary>
    AutoLose = 3,

    /// <summary>The state lottery's results, as two independent sources agreed on them (Lô Đề).</summary>
    Sources = 4,

    /// <summary>The state lottery's results, confirmed by hand by an operator when a source stayed down.</summary>
    Confirmed = 5,
}

/// <summary>The lease of one Lô Đề game as one process holds it: transitions name its game, holder and epoch.</summary>
public sealed record LoDeLease(short GameId, string Host, Guid HolderId, long Epoch);

/// <summary>A draw to open: its key in its game and stream, and the schedule it is played under.</summary>
/// <param name="Stream">303: the stream's period ("60", "180", "300"). 302: the station's code.</param>
/// <param name="DrawKey">303: "yyyyMMdd-NNNN" (<see cref="StreamDraw.Key"/>). 302: "yyyyMMdd".</param>
/// <param name="SettlesAt">Not before the client has shown the sheet: 303's reveal window ends there.</param>
public sealed record LoDeDrawPlan(
    string Stream,
    string DrawKey,
    DateOnly BusinessDay,
    Region Region,
    DateTimeOffset OpensAt,
    DateTimeOffset ClosesAt,
    DateTimeOffset SettlesAt);

/// <summary>A draw as its row has it. Its sheet, when it has one, fits its region's layout — or reading it throws.</summary>
public sealed record LoDeDrawRecord(
    long Id,
    short GameId,
    string Stream,
    string DrawKey,
    DateOnly BusinessDay,
    Region Region,
    LoDeDrawStatus Status,
    DateTimeOffset OpensAt,
    DateTimeOffset ClosesAt,
    DateTimeOffset SettlesAt,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    PrizeSheet? Sheet,
    LoDeSheetSource? SheetFrom,
    DateTimeOffset? DrawnAt)
{
    public SheetLayout Layout => SheetLayout.Of(Region);
}

/// <summary>A game's draws still to end, oldest first, and the database's clock as the statement that read them saw it.</summary>
public sealed record LoDeLiveDraws(DateTimeOffset Now, IReadOnlyList<LoDeDrawRecord> Draws);

/// <summary>A sub-mode a game sells in a region: what the client's /categories show and what a ticket is sold at.</summary>
public sealed record LoDeCategory(
    short GameId,
    Region Region,
    short Id,
    string Type,
    short TypeOrder,
    string GroupName,
    string Code,
    string Name,
    short Order,
    BetKind Kind,
    Price Price,
    string Guide,
    bool Enabled);

/// <summary>
/// One ticket the client asks for — one POST. <see cref="RequestId"/> is chosen by the server when the POST arrives (the
/// client sends none): the sale's ledger key is made of it, so a sale whose outcome was not known is asked again under the
/// SAME id, never under a new one (CLAUDE.md rule 10).
/// </summary>
/// <param name="GameId">The game whose endpoint the POST came to: a draw of another game is not sold through it.</param>
/// <param name="Numbers">As the client sent them, leading zeros kept.</param>
/// <param name="StatedTotal">The client's <c>amount</c>: what it showed the player and expects to be charged.</param>
public sealed record LoDeTicketOrder(
    Guid RequestId,
    short GameId,
    long DrawId,
    long PlayerId,
    long LoginId,
    short CategoryId,
    IReadOnlyList<string> Numbers,
    long UnitStake,
    long StatedTotal);

/// <summary>Why a sale was refused before anything was written.</summary>
public enum LoDeSaleRefusal
{
    /// <summary>No such draw, or a draw of another game.</summary>
    NoSuchDraw = 1,

    /// <summary>The draw no longer takes tickets: closed, settled, voided, or its close has come on the database's clock.</summary>
    Closed = 2,

    /// <summary>No sub-mode of that id is sold for the draw's game and region, or it is disabled.</summary>
    UnknownCategory = 3,

    /// <summary>The ticket itself breaks a rule (<see cref="LoDeSale.Ticket"/> says which).</summary>
    Ticket = 4,

    /// <summary>The login that asked has ended, or is not the buyer's.</summary>
    SessionEnded = 5,

    /// <summary>The buyer's main balance, read under lock, does not cover the ticket.</summary>
    InsufficientFunds = 6,
}

/// <summary>What a sale did: the ticket sold (or found sold under the same request id), or why it was refused.</summary>
/// <param name="TicketId">The ticket's id, when sold.</param>
/// <param name="Cost">What the ticket cost, when sold.</param>
/// <param name="BalanceAfter">The buyer's main balance right after the sale, when this call sold it; null when found sold.</param>
/// <param name="Ticket">The rule the ticket broke, for <see cref="LoDeSaleRefusal.Ticket"/>.</param>
/// <param name="Count">The count the client's message names, for <see cref="TicketRefusal.WrongCount"/> and <see cref="TicketRefusal.TooManyNumbers"/>.</param>
public sealed record LoDeSale(
    long? TicketId,
    long Cost,
    long? BalanceAfter,
    LoDeSaleRefusal? Refusal,
    TicketRefusal? Ticket,
    int Count)
{
    public bool IsSold => Refusal is null;

    public static LoDeSale Sold(long ticketId, long cost, long? balanceAfter) => new(ticketId, cost, balanceAfter, null, null, 0);

    public static LoDeSale Refused(LoDeSaleRefusal refusal, TicketRefusal? ticket = null, int count = 0) =>
        new(null, 0, null, refusal, ticket, count);
}

/// <summary>A ticket as its row has it, with its result once its draw is settled.</summary>
public sealed record LoDeTicketRecord(
    long Id,
    Guid RequestId,
    long DrawId,
    long PlayerId,
    long LoginId,
    short CategoryId,
    BetKind Kind,
    IReadOnlyList<string> Numbers,
    long UnitStake,
    Price Price,
    long Cost,
    DateTimeOffset PlacedAt,
    int? Hits,
    long? Returned)
{
    /// <summary>As the family's rules settle it.</summary>
    public Ticket ToTicket() => new(Id, PlayerId, Kind, Numbers, UnitStake, Price, Cost);
}

/// <summary>
/// Decides a draw's sheet at its close, with its tickets frozen (docs/THIET-KE-LO-DE.md §11): set by the admin, chosen by
/// the auto-lose lever, or drawn. Called inside the close's transaction: pure computation, no I/O.
/// </summary>
public interface ILoDeSheetChooser
{
    (PrizeSheet Sheet, LoDeSheetSource From) Choose(LoDeDrawRecord draw, IReadOnlyList<Ticket> tickets);
}

/// <summary>Draws every sheet from the cryptographic generator: Lô Đề Nhanh with no lever set.</summary>
public sealed class DrawnSheets(IRandomSource source) : ILoDeSheetChooser
{
    public (PrizeSheet Sheet, LoDeSheetSource From) Choose(LoDeDrawRecord draw, IReadOnlyList<Ticket> tickets)
    {
        ArgumentNullException.ThrowIfNull(draw);
        return (PrizeSheet.Draw(draw.Layout, source), LoDeSheetSource.Drawn);
    }
}

/// <summary>A pending set result of a Lô Đề Nhanh draw (game.lode_result_override, V133): its special prize, and its whole sheet when one was set.</summary>
public sealed record LoDeSetResult(long Id, string Special, IReadOnlyList<string>? Numbers);

/// <summary>
/// What the admin's levers say of a draw at its close, read in the close's transaction: its set result, when one is pending for
/// it, and the auto-lose lever's percent (game.result_control; read only when nothing is set and the draw has a ticket).
/// </summary>
public sealed record LoDeLevers(LoDeSetResult? SetResult, int AutoLosePercent);

/// <summary>
/// A chooser the admin's levers steer (docs/THIET-KE-LO-DE.md §11): the close reads <see cref="LoDeLevers"/> for it while its
/// levers are on (<see cref="LeversOn"/>), and hands them over — null when they could not be read: nothing is forced then.
/// </summary>
public interface ILoDeLeveredChooser : ILoDeSheetChooser
{
    bool LeversOn { get; }

    (PrizeSheet Sheet, LoDeSheetSource From) Choose(LoDeDrawRecord draw, IReadOnlyList<Ticket> tickets, LoDeLevers? levers);
}

/// <summary>
/// Lô Đề Nhanh's sheets with the admin's levers (docs/THIET-KE-LO-DE.md §11), in their order: a set result (its whole sheet, or
/// its special prize with every other number drawn) > the auto-lose lever, when it strikes (of <see cref="Candidates"/> drawn
/// sheets the one the house keeps most on) > the cryptographic generator. Levers are on only while public sign-up is closed (the
/// lab gate, as every game's set result); off, every sheet is drawn and nothing is read. A set sheet that does not read (its
/// numbers not the North's) is never laid: the draw is drawn, and the close cancels the set result.
/// </summary>
public sealed class LeveredSheets(IRandomSource source, bool leversOn) : ILoDeLeveredChooser
{
    /// <summary>How many drawn sheets the auto-lose lever chooses among: enough that the house's best of them is near its best of all.</summary>
    public const int Candidates = 200;

    public bool LeversOn => leversOn;

    public (PrizeSheet Sheet, LoDeSheetSource From) Choose(LoDeDrawRecord draw, IReadOnlyList<Ticket> tickets) => Choose(draw, tickets, null);

    public (PrizeSheet Sheet, LoDeSheetSource From) Choose(LoDeDrawRecord draw, IReadOnlyList<Ticket> tickets, LoDeLevers? levers)
    {
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(tickets);
        if (levers?.SetResult is { } set && SheetOf(draw.Layout, set) is { } sheet)
        {
            return (sheet, LoDeSheetSource.Set);
        }

        if (levers is { AutoLosePercent: > 0 } && tickets.Count > 0 && AutoLose.Strikes(levers.AutoLosePercent, source.NextBelow(100)))
        {
            return (AutoLose.Worst(draw.Layout, tickets, Candidates, source), LoDeSheetSource.AutoLose);
        }

        return (PrizeSheet.Draw(draw.Layout, source), LoDeSheetSource.Drawn);
    }

    private PrizeSheet? SheetOf(SheetLayout layout, LoDeSetResult set)
    {
        try
        {
            return set.Numbers is { } numbers ? new PrizeSheet(layout, numbers) : AutoLose.WithSpecial(layout, set.Special, source);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>A settlement or void found the escrow not adding up to the draw's tickets: nothing was paid (CLAUDE.md rule 16).</summary>
public sealed class LoDeEscrowMismatchException(long drawId, string detail)
    : Exception($"Lô Đề draw {drawId}: {detail}; nothing was paid.")
{
    public long DrawId { get; } = drawId;
}
