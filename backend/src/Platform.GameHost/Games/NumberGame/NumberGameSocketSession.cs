using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.NumberGame;
using Platform.Core.Ledger;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Games.NumberGame;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Persistence;

namespace Platform.GameHost.Games.NumberGame;

/// <summary>
/// One page's socket conversation (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §5): it answers <c>getOdds</c>, <c>bet</c> and
/// <c>getBallsResult</c>, and passes over the two frames nothing calls (<c>getBalance</c>, <c>getTotalBetMoney</c>) without closing the
/// socket. 🔴 Nothing of a frame's body is logged: it carries the session token (§2.3). The session is read again for every bet, and
/// only cached for the read-only frames, a few seconds at a time (the lead, 2026-12-27): a logout or a locked account stops the betting
/// at once — and so does the admin's ban of the person from this game, asked at every bet too (gate G7).
/// </summary>
internal sealed partial class NumberGameSocketSession(
    INumberGameRoundStore store,
    NumberGameHistoryStore history,
    IIdentityService identity,
    NumberGameChat chat,
    NumberGameMetrics metrics,
    BusinessCalendar calendar,
    TimeProvider time,
    Func<long, string?> banned,
    ILogger logger)
{
    /// <summary>How many times one bet is sent — with the SAME request id — when the database could not answer (CLAUDE.md rule 10).</summary>
    public const int BetAttempts = 3;

    /// <summary>How long a read-only frame may use the session read for the last one, on this connection alone.</summary>
    public static readonly TimeSpan SessionHeld = TimeSpan.FromSeconds(5);

    /// <summary>What the client waits before asking a resting table again (§3.3): never 0, or it would ask in a tight loop.</summary>
    public const int LeastSeconds = 1;

    private Session? _seen;
    private string? _seenToken;
    private long _seenAt;

    /// <summary>Answers one frame of the page, or returns null to pass it over.</summary>
    public async Task<JsonObject?> AnswerAsync(string command, JsonElement body, CancellationToken cancellationToken)
    {
        try
        {
            switch (command)
            {
                case "getOdds":
                    metrics.Answered("getOdds");
                    return await OddsAsync(body, cancellationToken).ConfigureAwait(false);
                case "bet":
                    metrics.Answered("bet");
                    return await BetAsync(body, cancellationToken).ConfigureAwait(false);
                case "getBallsResult":
                    metrics.Answered("getBallsResult");
                    return await BallsAsync(body, cancellationToken).ConfigureAwait(false);
                default:
                    // Not served (§5): the page is left alone and the socket stays open.
                    return null;
            }
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            Log.CouldNotAnswer(logger, command, ex);
            return command switch
            {
                "bet" => NumberGameBodies.BetRefused(NumberGameBodies.Busy),
                "getOdds" => TableOf(body) is { } table ? NumberGameBodies.Resting(table.TableId, LeastSeconds) : null,
                _ => null,
            };
        }
    }

    /// <summary>
    /// <c>getOdds</c> <c>{operator_id, table_id}</c> (§5.1): the table's open window with its whole rates row, or — between two rounds,
    /// and while a window is closed and not yet paid — how long to wait before asking again. A table we do not have gets a 404 frame
    /// that still names the id it asked with, which the client needs to find its table (NGC:760).
    /// </summary>
    private async Task<JsonObject?> OddsAsync(JsonElement body, CancellationToken cancellationToken)
    {
        if (TableOf(body) is not { } table)
        {
            return body.TryGetProperty("table_id", out var asked) && asked.ValueKind == JsonValueKind.Number && asked.TryGetInt64(out var id)
                ? NumberGameBodies.NoSuchTable(id)
                : null;
        }

        var state = await store.ReadLatestRoundAsync(table.TableId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        if (state?.Open is { } window && now < window.ClosesAt)
        {
            return NumberGameBodies.Odds(state, window, Seconds(window.ClosesAt - now), calendar);
        }

        // Between two rounds, or a breath while a window is closed and its money is being paid: the client waits and asks again.
        var next = state is null ? now : state.Round.IsLive ? now : state.Round.EndsAt;
        return NumberGameBodies.Resting(table.TableId, Seconds(next - now));
    }

    /// <summary>
    /// <c>getBallsResult</c> <c>{operator_id, round_id}</c> (§5.3): the round's three balls once every window of it has run, and the
    /// word "playing" with no balls at all before that.
    /// </summary>
    private async Task<JsonObject?> BallsAsync(JsonElement body, CancellationToken cancellationToken)
    {
        if (!body.TryGetProperty("round_id", out var asked) || asked.ValueKind != JsonValueKind.Number || !asked.TryGetInt64(out var roundId))
        {
            return NumberGameBodies.NoSuchRound();
        }

        var read = await history.ReadBallsAsync(roundId, cancellationToken).ConfigureAwait(false);
        return read is null ? NumberGameBodies.NoSuchRound() : NumberGameBodies.Balls(roundId, read);
    }

    /// <summary>
    /// <c>bet</c> <c>{amount, session_id, odds_id, rate, bet_type, bet_desc, bet_number}</c> (§5.2). Every bet gets a fresh request id —
    /// the client sends none — and that id is kept across every resend, so an attempt whose outcome was not known is never told refused
    /// (CLAUDE.md rule 10). The gate is read for the version and the window the <c>odds_id</c> names; the rate is only ever COMPARED. A
    /// bet taken is told to the chat (1312) after its COMMIT. <c>bet_number</c> is not read: the server knows the ball before.
    /// </summary>
    private async Task<JsonObject?> BetAsync(JsonElement body, CancellationToken cancellationToken)
    {
        if (!body.TryGetProperty("session_id", out var named) || named.ValueKind != JsonValueKind.String
            || await SessionAsync(named.GetString(), live: true, cancellationToken).ConfigureAwait(false) is not { } session)
        {
            metrics.Bet("no-session");
            return NumberGameBodies.BetRefused(NumberGameBodies.SessionEnded);
        }

        // A person the admin banned from this game bets nothing (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, gate G7); the page shows the words.
        if (banned(session.PlayerId) is { } words)
        {
            metrics.Bet("banned");
            return NumberGameBodies.BetRefused(words);
        }

        if (!TryLong(body, "odds_id", out var segmentId) || !TryLong(body, "amount", out var amount))
        {
            metrics.Bet("malformed");
            return NumberGameBodies.BetRefused(NumberGameBodies.Malformed);
        }

        if (!NumberGameRules.IsStakeCoins(amount))
        {
            metrics.Bet("stake-invalid");
            return NumberGameBodies.BetRefused(NumberGameBodies.StakeInvalid);
        }

        var state = await store.ReadRoundOfSegmentAsync(segmentId, cancellationToken).ConfigureAwait(false);
        if (state?.Segments.SingleOrDefault(window => window.Id == segmentId) is not { } segment)
        {
            metrics.Bet("no-window");
            return NumberGameBodies.BetRefused(NumberGameBodies.BetsClosed);
        }

        var note = body.TryGetProperty("bet_desc", out var described) && described.ValueKind == JsonValueKind.String
            ? described.GetString() ?? string.Empty
            : string.Empty;
        if (note.Length > NumberGameBetRequest.MostNoteLength)
        {
            metrics.Bet("malformed");
            return NumberGameBodies.BetRefused(NumberGameBodies.Malformed);
        }

        var gate = body.TryGetProperty("bet_type", out var gateNamed) && gateNamed.ValueKind == JsonValueKind.String
            ? gateNamed.GetString()
            : null;
        if (!NumberGameBetTypes.TryParse(gate, state.Round.Table.Variant, segment.Segment, WarriorLabel(note), out var bet))
        {
            metrics.Bet("gate-invalid");
            return NumberGameBodies.BetRefused(NumberGameBodies.GateInvalid);
        }

        // The rate the client shows, × 100 and rounded, must be the one the server has for that gate in that window; the money pays the
        // server's, never the client's (§5.2). The store works it out again under the window's lock and refuses a gate that is shut.
        if (!body.TryGetProperty("rate", out var shown) || !TryHundredths(shown, out var rate))
        {
            metrics.Bet("malformed");
            return NumberGameBodies.BetRefused(NumberGameBodies.Malformed);
        }

        var request = new NumberGameBetRequest(Guid.NewGuid(), segmentId, session.LoginId, session.PlayerId, bet, amount, rate, note);
        return await TakeAsync(request, state.Round.TableId, session, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends the bet, and sends it again under the SAME id while the database cannot say what became of it.</summary>
    private async Task<JsonObject> TakeAsync(
        NumberGameBetRequest request, short tableId, Session session, CancellationToken cancellationToken)
    {
        var mayBeTaken = false;
        for (var attempt = 1; ; attempt++)
        {
            NumberGameBetOutcome outcome;
            try
            {
                // Not the frame's token: a bet sent is decided whether or not the page still waits. After an attempt whose outcome was
                // not known, the ledger's key decides — a look before it could tell "closed" of a bet still committing.
                outcome = mayBeTaken
                    ? await store.PlaceBetAgainAsync(request, CancellationToken.None).ConfigureAwait(false)
                    : await store.PlaceBetAsync(request, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseErrors.IsTransient(ex))
            {
                mayBeTaken |= ex is LedgerOutcomeUnknownException;
                if (attempt < BetAttempts)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt), time, CancellationToken.None).ConfigureAwait(false);
                    continue;
                }

                Log.BetUnanswered(logger, request.RequestId, request.SegmentId, session.PlayerId, ex);
                metrics.Bet(mayBeTaken ? "unknown" : "unavailable");
                return NumberGameBodies.BetRefused(mayBeTaken ? NumberGameBodies.BetUnknown : NumberGameBodies.Busy);
            }

            switch (outcome)
            {
                case { Verdict: NumberGameBetVerdict.Taken or NumberGameBetVerdict.AlreadyTaken, Bet: { } taken }:
                    metrics.Bet("taken");
                    chat.Tell(new NumberGameTicket(
                        taken.Id,
                        session.DisplayName,
                        tableId,
                        NumberGameTicket.LabelOf(taken.ClientNote),
                        taken.Amount,
                        taken.PlacedAt));
                    return NumberGameBodies.BetTaken(taken);
                case { Refusal: NumberGameBetRefusal.NotEnoughCoins }:
                    metrics.Bet("not-enough");
                    return NumberGameBodies.BetRefused(NumberGameBodies.NotEnoughCoins);
                case { Refusal: NumberGameBetRefusal.LoginNotLive }:
                    metrics.Bet("login-not-live");
                    return NumberGameBodies.BetRefused(NumberGameBodies.SessionEnded);
                case { Refusal: NumberGameBetRefusal.RateMoved }:
                    metrics.Bet("rate-moved");
                    return NumberGameBodies.BetRefused(NumberGameBodies.RateChanged);
                case { Refusal: NumberGameBetRefusal.GateNotOnOffer }:
                    metrics.Bet("gate-invalid");
                    return NumberGameBodies.BetRefused(NumberGameBodies.GateInvalid);
                default:
                    metrics.Bet("not-open");
                    return NumberGameBodies.BetRefused(NumberGameBodies.BetsClosed);
            }
        }
    }

    /// <summary>
    /// The login the frame names (§2.3): the session token itself. A bet always asks the database; a read-only frame may use what the
    /// last one found, for <see cref="SessionHeld"/>, on this connection and for that same string only.
    /// </summary>
    private async Task<Session?> SessionAsync(string? token, bool live, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        if (!live && _seen is { } held && string.Equals(_seenToken, token, StringComparison.Ordinal)
            && time.GetElapsedTime(_seenAt) < SessionHeld)
        {
            return held;
        }

        var session = await identity.AuthenticateSessionAsync(token, cancellationToken).ConfigureAwait(false);
        (_seen, _seenToken, _seenAt) = (session, session is null ? null : token, time.GetTimestamp());
        return session;
    }

    /// <summary>
    /// 🔴 The ONE place <c>bet_desc</c> decides anything (§4.4): on a Mini table's first window both Warrior buttons send
    /// <c>next_l</c> (defect N4), so the label the client wrote — part [1] of the line — tells the second ball from the third. Everywhere
    /// else it is data. An unknown label is no Warrior at all and the bet is refused, never guessed (the lead, 2026-12-27).
    /// </summary>
    private static string? WarriorLabel(string note)
    {
        var parts = note.Split(';');
        return parts.Length > 1 ? parts[1] : null;
    }

    /// <summary>The table the frame names, or null.</summary>
    private static NumberGameTable? TableOf(JsonElement body) =>
        TryLong(body, "table_id", out var tableId) ? NumberGameTable.Find(tableId) : null;

    /// <summary>Whole seconds left, rounded DOWN but never below one (§2.4): the page's own countdown ends before the real close.</summary>
    private static int Seconds(TimeSpan left) => left <= TimeSpan.Zero ? LeastSeconds : Math.Max(LeastSeconds, (int)left.TotalSeconds);

    /// <summary>A rate the client shows, as the server counts them: a number — or the string of one — times a hundred, rounded.</summary>
    private static bool TryHundredths(JsonElement shown, out int hundredths)
    {
        hundredths = 0;
        decimal rate;
        switch (shown.ValueKind)
        {
            case JsonValueKind.Number when shown.TryGetDecimal(out rate):
                break;
            case JsonValueKind.String when decimal.TryParse(shown.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out rate):
                break;
            default:
                return false;
        }

        if (rate is < 0 or > 1_000)
        {
            return false;
        }

        hundredths = (int)Math.Round(rate * 100, MidpointRounding.AwayFromZero);
        return true;
    }

    private static bool TryLong(JsonElement body, string name, out long value)
    {
        value = 0;
        return body.TryGetProperty(name, out var member) && member.ValueKind == JsonValueKind.Number && member.TryGetInt64(out value);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Number game 609: the frame {Command} could not be answered now")]
        public static partial void CouldNotAnswer(ILogger logger, string command, Exception exception);

        [LoggerMessage(Level = LogLevel.Error,
            Message = "Number game 609: bet {RequestId} on window {SegmentId} of player {PlayerId} got no answer after every attempt; its fate is the ledger's to tell")]
        public static partial void BetUnanswered(ILogger logger, Guid requestId, long segmentId, long playerId, Exception exception);
    }
}
