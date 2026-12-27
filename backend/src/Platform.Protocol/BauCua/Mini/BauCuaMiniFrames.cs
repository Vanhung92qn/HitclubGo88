using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Platform.Protocol.BauCua.Mini;

/// <summary>What one cell of the board holds in the round so far, as the table frame tells it: the coins on it and how many players put them there.</summary>
/// <param name="Coins">The coins every player together holds on the cell.</param>
/// <param name="People">How many players hold them.</param>
public readonly record struct BauCuaMiniCellBets(long Coins, int People);

/// <summary>
/// A pop the round announces to everybody (MAIN:754-768 <c>showJackPotAlert</c>): who won it, for how much, and the round's
/// lucky number.
/// </summary>
/// <param name="DisplayName">The winner's name, drawn on the alert.</param>
/// <param name="Amount">The coins the pool paid them.</param>
/// <param name="LuckyNumber">The round's lucky number, 0 to 999999 — the client pads it to six digits.</param>
public sealed record BauCuaMiniPop(string DisplayName, long Amount, int LuckyNumber);

/// <summary>What one player is told of a pop they won (MAIN:461-480 <c>checkJackPot</c>).</summary>
/// <param name="Amount">The coins the pool paid them.</param>
/// <param name="LuckyNumber">The round's lucky number.</param>
public sealed record BauCuaMiniWin(long Amount, int LuckyNumber);

/// <summary>
/// The round as everybody sees it — the frame on the presence channel (DIR:160-210 <c>roomStateUpdate</c>, MAIN:261-300
/// <c>reStartGame</c>).
/// </summary>
/// <param name="Phase">The phase, one of <see cref="BauCuaMiniWire.PhaseStart"/> and its four fellows.</param>
/// <param name="Version">A number above every one sent before: the client drops a frame that does not raise it (GS:393-400).</param>
/// <param name="StateIndex">
/// <c>csi</c>: one more than the frame before it. On a reconnection the client compares it with the last it saw and, where frames
/// went missing, forgets that its bet went through (DIR:218-222).
/// </param>
/// <param name="Round">The round's number.</param>
/// <param name="StartsAt">When the phase began, on the server's clock, in milliseconds.</param>
/// <param name="EndsAt">
/// When the phase ends. The client counts the phase as <c>nt − svt</c> (MAIN:301-310) and panics if the next phase has not
/// arrived <c>nt − svt + 1000</c> ms later (GS <c>_waitForSwitchGameState</c>): every phase carries its own end.
/// </param>
/// <param name="ServerTime">Now, on the same clock.</param>
/// <param name="Bets">What each of the six cells holds, cell 1 first.</param>
/// <param name="Dice">The three cells the dice show, once the dish is open; null before that.</param>
/// <param name="Maintenance">True once the game takes no more rounds: the client shows its maintenance board.</param>
/// <param name="Pop">The pop this round announces, or null — told only on the finishing frame.</param>
public sealed record BauCuaMiniTableFrame(
    string Phase,
    long Version,
    long StateIndex,
    long Round,
    long StartsAt,
    long EndsAt,
    long ServerTime,
    IReadOnlyList<BauCuaMiniCellBets> Bets,
    IReadOnlyList<int>? Dice = null,
    bool Maintenance = false,
    BauCuaMiniPop? Pop = null);

/// <summary>
/// One player's own frame — the frame on their socket (DIR:136-159 <c>callbackStateUpdate</c>, DIR:245-260
/// <c>updatePlayerBetting</c>). Either it tells their bets of the running round, or it tells what the finished round returned:
/// never both, because the client reads a frame carrying <c>bds</c> as a bet that went through (DIR:138-141).
/// </summary>
/// <param name="Phase">The phase the frame belongs to.</param>
/// <param name="Version">A number above every one sent to this player before, for this round (GS:412-420).</param>
/// <param name="Round">The round's number: the client drops a frame whose round is not the table's (GS:410-412).</param>
/// <param name="EndsAt">When the phase ends, as the table frame tells it.</param>
/// <param name="ServerTime">Now, on the server's clock.</param>
/// <param name="Bets">The player's bets of the running round, cell 1 first, or null on a finishing frame.</param>
/// <param name="Returned">
/// The player's bets of the finished round, cell 1 first, or null while it runs. The client lights the cells it names.
/// </param>
/// <param name="Won">What the finished round returned them, stake and profit and any pop together; 0 where they won nothing.</param>
/// <param name="Pop">The pop this player won, or null.</param>
public sealed record BauCuaMiniPlayerFrame(
    string Phase,
    long Version,
    long Round,
    long EndsAt,
    long ServerTime,
    IReadOnlyList<long>? Bets = null,
    IReadOnlyList<long>? Returned = null,
    long Won = 0,
    BauCuaMiniWin? Pop = null);

/// <summary>
/// Bầu Cua Mini's frames, each built as the client reads it. The sources are cited as <see cref="BauCuaMiniWire"/> cites them.
/// <para>
/// Every frame of the round goes on the presence channel and every frame of one player on their own socket, both under the
/// event <see cref="BauCuaMiniWire.StateUpdated"/> and both nested twice — <c>data["5998"].data</c> (GS:390-425). The join's
/// answer is nested once instead: <c>data["5998"]</c> beside <c>data[userId]</c> (GS:309-320).
/// </para>
/// </summary>
public static class BauCuaMiniFrames
{
    /// <summary>
    /// The round's number as the client reads it: <c>"#"</c> and the digits, never a bare number (SicboFrames.GameNumber,
    /// XiDachAutoDrawTo21Frames.GameNumber). The client puts <c>gn</c> straight into <c>InfoMyResultMatch.matchId</c>
    /// (BGL:21-24, its own default being "#1333" at IM:16) and the statistics popup then calls
    /// <c>matchId.replace("#", "")</c> (SPC:107): a number there throws inside the reveal, so the clock never stops.
    /// A bet echoes the value back (GS:819, GS:876), so <c>NamesTheRound</c> compares against this same text.
    /// </summary>
    public static string GameNumber(long gn) => "#" + gn.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The chips, as <c>rob</c>: their values joined by "," (chipHolder5998 <c>setUp</c> splits on it and drops a value that is
    /// not above zero).
    /// </summary>
    public static string Chips(ImmutableArray<long> chips)
    {
        if (chips.IsDefaultOrEmpty)
        {
            throw new ArgumentException("A board with no chips cannot be bet on.", nameof(chips));
        }

        var text = new StringBuilder();
        foreach (var chip in chips)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chip);
            if (text.Length > 0)
            {
                text.Append(',');
            }

            text.Append(chip.ToString(CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    /// <summary>
    /// The board as <c>bds</c>: "cell:coins:people" for each of the six cells, joined by "," (MAIN:312-325
    /// <c>bettingResult</c>, MAIN:568-582 <c>updateRoomBetting</c>). Every cell is named, a cell with nothing on it as zeros,
    /// so a cell cleared by the round's turning does not keep the coins the frame before it drew.
    /// </summary>
    public static string TableBets(IReadOnlyList<BauCuaMiniCellBets> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Count != BauCuaMiniWire.Gates)
        {
            throw new ArgumentException($"A board has {BauCuaMiniWire.Gates} cells, not {cells.Count}.", nameof(cells));
        }

        var text = new StringBuilder();
        for (var i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            ArgumentOutOfRangeException.ThrowIfNegative(cell.Coins, nameof(cells));
            ArgumentOutOfRangeException.ThrowIfNegative(cell.People, nameof(cells));
            if (i > 0)
            {
                text.Append(',');
            }

            text.Append(CultureInfo.InvariantCulture, $"{i + 1}:{cell.Coins}:{cell.People}");
        }

        return text.ToString();
    }

    /// <summary>
    /// One player's cells as <c>bds</c> or <c>brs</c>: "cell:coins" for each of the six, joined by "," (MAIN:495-520
    /// <c>updateBDR</c>, MAIN:521-547 <c>updateBettingResult</c>). Every cell is named here too.
    /// </summary>
    public static string PlayerBets(IReadOnlyList<long> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (cells.Count != BauCuaMiniWire.Gates)
        {
            throw new ArgumentException($"A board has {BauCuaMiniWire.Gates} cells, not {cells.Count}.", nameof(cells));
        }

        var text = new StringBuilder();
        for (var i = 0; i < cells.Count; i++)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(cells[i], nameof(cells));
            if (i > 0)
            {
                text.Append(',');
            }

            text.Append(CultureInfo.InvariantCulture, $"{i + 1}:{cells[i]}");
        }

        return text.ToString();
    }

    /// <summary>
    /// The three dice as <c>dr</c>: their cells joined by "," (MAIN:409-437 <c>finishGame</c> splits it, MAIN:439-443
    /// <c>showDiceResult</c> reads each as a cell).
    /// </summary>
    public static string Dice(IReadOnlyList<int> dice)
    {
        ArgumentNullException.ThrowIfNull(dice);
        if (dice.Count != BauCuaMiniGates.DiceInARound)
        {
            throw new ArgumentException($"A round shows {BauCuaMiniGates.DiceInARound} dice, not {dice.Count}.", nameof(dice));
        }

        var text = new StringBuilder();
        for (var i = 0; i < dice.Count; i++)
        {
            if (!BauCuaMiniGates.IsCell(dice[i]))
            {
                throw new ArgumentOutOfRangeException(nameof(dice), dice[i], "A die shows a cell, 1 to 6.");
            }

            if (i > 0)
            {
                text.Append(',');
            }

            text.Append(dice[i].ToString(CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    /// <summary>
    /// The pop as <c>jpwin</c>, four fields joined by "|" (MAIN:754-768 reads the third as the name and the fourth as the
    /// lucky number; the first two it does not read, so they carry the pool's name and the coins to keep the frame readable).
    /// </summary>
    public static string Pop(BauCuaMiniPop pop)
    {
        ArgumentNullException.ThrowIfNull(pop);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{BauCuaMiniWire.PopType}|{pop.Amount}|{Clean(pop.DisplayName)}|{LuckyNumber(pop.LuckyNumber)}");
    }

    /// <summary>
    /// What one winner is told, as <c>jpdlam</c>: "coins|luckyNumber" (MAIN:461-480 splits it and draws the second as the
    /// lucky number). <c>jpdliw</c> beside it says the pool paid; this game keeps no second pool, so <c>jpdcam</c> and
    /// <c>jpdciw</c> are never sent.
    /// </summary>
    public static string Win(BauCuaMiniWin win)
    {
        ArgumentNullException.ThrowIfNull(win);
        return string.Create(CultureInfo.InvariantCulture, $"{win.Amount}|{LuckyNumber(win.LuckyNumber)}");
    }

    /// <summary>
    /// The pools, as the client floors them on their way in (GS <c>_emitJackpotUpdate</c>) and as the lobby tile draws them.
    /// The second key is told as 0: see <see cref="BauCuaMiniWire.SecondJackpotKey"/>.
    /// </summary>
    public static JsonObject Jackpot(long pool)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pool);
        return new JsonObject
        {
            [BauCuaMiniWire.JackpotKey] = pool,
            [BauCuaMiniWire.SecondJackpotKey] = 0L,
        };
    }

    /// <summary>
    /// The round's frame (DIR:160-210). <c>le</c> repeats <c>st</c>, <c>nt</c> and <c>gn</c> because a frame the client did not
    /// ask for is read from there and a frame answering a reconnection from the top level (DIR:171-180) — and because the log
    /// line above that reads <c>le.nt</c> whichever it is: a frame without <c>le</c> throws inside the client.
    /// </summary>
    public static JsonObject Table(BauCuaMiniTableFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentException.ThrowIfNullOrEmpty(frame.Phase);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frame.Round);

        var json = new JsonObject
        {
            ["cs"] = frame.Phase,
            ["version"] = frame.Version,
            ["csi"] = frame.StateIndex,
            ["gn"] = GameNumber(frame.Round),
            ["st"] = frame.StartsAt,
            ["nt"] = frame.EndsAt,
            ["svt"] = frame.ServerTime,
            ["rob"] = Chips(BauCuaMiniWire.Chips),
            ["bds"] = TableBets(frame.Bets),
            ["le"] = new JsonObject
            {
                ["st"] = frame.StartsAt,
                ["nt"] = frame.EndsAt,
                ["gn"] = GameNumber(frame.Round),
            },
        };

        if (frame.Dice is { } dice)
        {
            json["dr"] = Dice(dice);
        }

        if (frame.Maintenance)
        {
            json["gmt"] = true;
        }

        if (frame.Pop is { } pop)
        {
            json["jpwin"] = Pop(pop);
        }

        return json;
    }

    /// <summary>
    /// One player's frame (DIR:136-159, DIR:245-260). Every field is sent twice, inside <c>le</c> and at the top level, for the
    /// same reason the table frame repeats three: a frame the client did not ask for is read from <c>le</c>, a frame answering
    /// a reconnection from the top level, and <c>le</c> is dereferenced either way.
    /// </summary>
    public static JsonObject Player(BauCuaMiniPlayerFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentException.ThrowIfNullOrEmpty(frame.Phase);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frame.Round);
        ArgumentOutOfRangeException.ThrowIfNegative(frame.Won);
        if (frame.Bets is not null && (frame.Returned is not null || frame.Won > 0 || frame.Pop is not null))
        {
            throw new ArgumentException(
                "A frame carrying bds is read as a bet that went through: what a round returned goes in a frame of its own.",
                nameof(frame));
        }

        var state = new JsonObject
        {
            ["nt"] = frame.EndsAt,
            ["svt"] = frame.ServerTime,
        };

        if (frame.Bets is { } bets)
        {
            state["bds"] = PlayerBets(bets);
        }

        if (frame.Returned is { } returned)
        {
            state["brs"] = PlayerBets(returned);
            state["wam"] = frame.Won;
        }

        if (frame.Pop is { } pop)
        {
            state["jpdliw"] = true;
            state["jpdlam"] = Win(pop);
        }

        var json = new JsonObject
        {
            ["cs"] = frame.Phase,
            ["version"] = frame.Version,
            ["gn"] = GameNumber(frame.Round),
        };

        foreach (var field in state)
        {
            json[field.Key] = field.Value?.DeepClone();
        }

        json["le"] = state;
        return json;
    }

    /// <summary>
    /// A state pushed, <see cref="BauCuaMiniWire.StateUpdated"/> (GS:390-425): the state under the service id and under
    /// <c>data</c> again. Which of the two frames it is the envelope's <c>channelType</c> says — presence for the round,
    /// private for one player.
    /// </summary>
    public static JsonObject Pushed(JsonObject state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new JsonObject { [BauCuaMiniWire.ServiceId] = new JsonObject { ["data"] = state } };
    }

    /// <summary>
    /// A command's answer: a player's frame naming the command it answers (GS:823-830, 877-884 — the client splits
    /// <c>commandId</c> on ";" and looks for the one it sent, so several asks may be answered at once).
    /// </summary>
    public static JsonObject Answer(JsonObject player, string commandId)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentException.ThrowIfNullOrEmpty(commandId);
        player["commandId"] = commandId;
        return Pushed(player);
    }

    /// <summary>
    /// <c>client-join-game-result</c> (GS:309-320): the round's frame under the service id, the asking player's under their
    /// user id, the pools under <c>jackpot</c>, and the build the server runs under <c>extendData.gv</c>. Nested once, not
    /// twice. A player who holds nothing in the round gets no frame of their own: the client reads its absence (DIR:57-66).
    /// </summary>
    public static JsonObject JoinGameResult(
        string userId,
        JsonObject table,
        JsonObject? player,
        string build,
        long pool,
        string? commandId)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(build);
        if (userId == BauCuaMiniWire.ServiceId)
        {
            throw new ArgumentException("A user id cannot be the service id: one answer holds both.", nameof(userId));
        }

        var json = new JsonObject
        {
            [BauCuaMiniWire.ServiceId] = table,
            ["extendData"] = new JsonObject { ["gv"] = Clean(build) },
            ["jackpot"] = Jackpot(pool),
        };

        if (player is not null)
        {
            json[userId] = player;
        }

        if (commandId is not null)
        {
            json["commandId"] = commandId;
        }

        return json;
    }

    /// <summary>
    /// A chat line as the popup reads it (ChatPopupController5998): who wrote it and what they wrote. The client keeps no
    /// history of its own and never asks for one.
    /// </summary>
    public static JsonObject Chat(string senderId, string senderName, string content)
    {
        ArgumentException.ThrowIfNullOrEmpty(senderId);
        ArgumentException.ThrowIfNullOrEmpty(senderName);
        ArgumentException.ThrowIfNullOrEmpty(content);
        return new JsonObject
        {
            ["sender"] = senderId,
            ["senderName"] = Clean(senderName),
            ["content"] = Clean(content),
            ["groupId"] = BauCuaMiniWire.ServiceId,
            ["chatServiceId"] = BauCuaMiniWire.ServiceId,
        };
    }

    /// <summary>The round's lucky number on the wire: the client pads it to six digits (RNGBaseUtil:214-222).</summary>
    private static string LuckyNumber(int number)
    {
        if (number is < 0 or > BauCuaMiniWire.MostLuckyNumber)
        {
            throw new ArgumentOutOfRangeException(nameof(number), number, "A lucky number runs from 0 to 999999.");
        }

        return number.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Text going into a field the client splits: the separators are taken out, so a name holding one cannot shift the fields
    /// after it.
    /// </summary>
    private static string Clean(string text) =>
        text.AsSpan().IndexOfAny(":,|") < 0 ? text : new string([.. text.Where(c => c is not (':' or ',' or '|'))]);
}
