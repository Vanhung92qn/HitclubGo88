using System.Text.Json.Nodes;
using Platform.Protocol.House;

namespace Platform.Protocol.Tables;

/// <summary>
/// The frames every card table sends, whatever game is played at it, each spelled exactly as the client reads it.
/// Contract: docs/HOP-DONG-TIEN-LEN.md. Client sources under Client/assets/: TLFS = tlmn/_restored_scripts/r000/
/// TienLenFullScreenGameView.ts (the table), TVC = base-tableview/_restored_scripts/r000/TableViewController.ts (the table
/// list), LVC = lobby/_restored_scripts/r002/LobbyViewController.ts, BFS = base/_restored_scripts/r001/
/// BaseFullScreenGameView.ts, CUIP = base-card-game/_restored_scripts/r000/CardGameUserInvitePopup.ts.
/// Every name is written out — no naming policy: <c>Mu</c>, <c>gS</c>, <c>C</c> are case-exact.
/// </summary>
/// <remarks>
/// Nothing here can carry a card: a frame with cards belongs to its game (<c>Platform.Protocol.TienLen</c>). These
/// builders only shape frames; who may receive one is decided where the frame is sent from.
/// </remarks>
public static class TableFrames
{
    private const long NoReason = 0;

    /// <summary><c>gS</c> of a running round on the generation-B wire (GameBaseController.ts:33-36): Sunwin's is 3.</summary>
    public const long GenerationBRunning = 4;

    // Index 2 of a [4] whose words the generation-B client shows (MainGameViewModel.ts:178-200).
    private const long GenerationBWordsShown = 2;

    /// <summary>CREATE_TABLE_RESPONSE of the generation-B client (MessageCardGameHandler.ts:228): the stakes a new table may take.</summary>
    public const long GenerationBCreateTable = 311;

    /// <summary>
    /// JoinRoom accepted: <c>[3, true, 0, rid, ""]</c>. The table list stores index 3 as the room every later room frame
    /// names (TVC:499; LVC:1993-1996) — the table's REAL id, also when the request named a pool. Inside a table the answer
    /// is not read at all (BFS:158-160). A snapshot (202) always follows: the table opens on it, not on this (TVC:395-397).
    /// </summary>
    public static JsonArray JoinAccepted(long roomId)
    {
        if (roomId is <= 0 or >= TableWire.FirstPoolNumber)
        {
            throw new ArgumentOutOfRangeException(nameof(roomId), roomId, "The answer names a table's own id, never a pool number.");
        }

        return [Int(TableWire.JoinRoomResponse), true, Int(0), Int(roomId), ""];
    }

    /// <summary>
    /// JoinRoom refused: <c>[3, false, 0, 0, message]</c>. The table list toasts index 4 and reconnects the lobby socket
    /// (TVC:499-506). Never sent to a socket whose page is already at the table: there it shows nothing and the table
    /// stays blank (BFS:158-160) — such a join is ended by closing the socket.
    /// </summary>
    public static JsonArray JoinRefused(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return [Int(TableWire.JoinRoomResponse), false, Int(0), Int(0), message];
    }

    /// <summary>
    /// LeaveRoom accepted: <c>[4, true, 0, 0, 0, ""]</c> — the client goes back to the table list at once (TLFS:536-544).
    /// Six elements always: index 4 is the reason (3 would only arm "leave after this game", TLFS:541 — never sent) and
    /// index 5 a string, pushed as a toast unless it is <c>""</c> (TLFS:542; a missing one is pushed as <c>undefined</c>).
    /// </summary>
    public static JsonArray LeaveAccepted() => Leave(accepted: true, "");

    /// <summary>
    /// LeaveRoom refused in the middle of a game: <c>[4, false, 0, 0, 0, "Bạn không thể rời phòng khi đang chơi"]</c>. The
    /// client compares index 5 with exactly that text, then reconnects and resumes (TLFS:540).
    /// </summary>
    public static JsonArray LeaveRefusedWhilePlaying() => Leave(accepted: false, TableWire.CannotLeaveWhilePlaying);

    /// <summary>
    /// The server takes the seat away: <c>[4, true, 0, 0, 0, words]</c>, not asked for. The client leaves at once and shows
    /// <paramref name="words"/> on the table list half a second after it opens (TLFS:541-542; TVC:98-104). Sent ONCE and
    /// only to a page still at the table: at the table list the same frame throws the player out to the main lobby with
    /// no words (GamePlayManager.ts:709-719; BFS:162-164, 126-128).
    /// </summary>
    public static JsonArray SeatTaken(string words) => SeatTaken(words, TableWireKind.Sunwin);

    /// <summary>
    /// <see cref="SeatTaken(string)"/> on <paramref name="wire"/>: the generation-B client shows the words only when index 2 is 2 (and
    /// then reads index 5 as a string, MainGameViewModel.ts:178-200; docs/cong/go88/HOP-DONG-BAN-CHOI.md §2.9) —
    /// <c>[4, true, 2, 0, 0, words]</c>. Sunwin's: <c>[4, true, 0, 0, 0, words]</c>.
    /// </summary>
    public static JsonArray SeatTaken(string words, TableWireKind wire)
    {
        ArgumentException.ThrowIfNullOrEmpty(words);
        return wire == TableWireKind.GenerationB
            ? [Int(TableWire.LeaveRoomResponse), true, Int(GenerationBWordsShown), Int(0), Int(NoReason), words]
            : Leave(accepted: true, words);
    }

    /// <summary>
    /// 202, the table as it stands: what a page draws its seats from (TLFS:658-714). Sent after every accepted JoinRoom.
    /// <c>ps</c> is required (TypeError without it), and the receiver must be one of its rows: the client places every
    /// other seat relative to its own (TLFS:676-678, 1385-1387). <c>tfeg</c> is required: every later result is shown for
    /// that long (TLFS:671-673). <c>rmT</c> is what is left of a countdown to a round (0 when none runs, and always at
    /// Tiến Lên's tables) and <c>hpwd</c> false; a game that resumes a seat adds what its own client reads to this frame
    /// (<c>re</c>, <c>rmT</c>, and its cards — Platform.Protocol.TienLen).
    /// </summary>
    public static JsonArray Snapshot(TableSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return Snapshot(snapshot, (long)snapshot.Phase, extras: null);
    }

    /// <summary>
    /// 202 for a game that names its own table state (<c>gS</c>) and adds its own fields (docs/THIET-KE-P6.md §5.10):
    /// the frame's plain data, <paramref name="gameState"/> as <c>gS</c> in place of the coarse phase's number, and
    /// <paramref name="extras"/> merged in after the standard fields (a game's key overwrites a standard one — Mậu Binh's
    /// <c>rmT</c> by phase; Sâm's <c>tfbs</c>). <see cref="TableSnapshot.Phase"/> still says whether a round is on; this is
    /// only the wire number. Pure.
    /// <para>On the generation-B wire (<see cref="TableSnapshot.Wire"/>) the coarse number of a running round is 4: its client takes
    /// 4 alone for a round on — every other number is a waiting table whose countdown it starts (GameBaseController.ts:33-36, 70-71;
    /// docs/cong/go88/HOP-DONG-BAN-CHOI.md §3.2). A game's own number other than the coarse one is the game's to say.</para>
    /// </summary>
    public static JsonArray Snapshot(TableSnapshot snapshot, long gameState, JsonObject? extras)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!Enum.IsDefined(snapshot.Phase))
        {
            throw new ArgumentOutOfRangeException(nameof(snapshot), snapshot.Phase, "gS is 1 (waiting) or 3 (playing).");
        }

        if (snapshot.Stake <= 0 || snapshot.Seats < 2 || snapshot.ResultMilliseconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(snapshot), "A table has a stake, two seats or more and a result time.");
        }

        if (snapshot.CountdownMilliseconds < 0 || (snapshot.CountdownMilliseconds > 0 && snapshot.Phase != TablePhase.Waiting))
        {
            throw new ArgumentOutOfRangeException(nameof(snapshot), snapshot.CountdownMilliseconds, "A countdown runs only at a waiting table, and has no time below zero.");
        }

        var players = new JsonArray();
        var seats = new HashSet<int>();
        var ids = new HashSet<long>();
        foreach (var player in snapshot.Players)
        {
            if (player.Seat < 0 || player.Seat >= snapshot.Seats || !seats.Add(player.Seat) || !ids.Add(player.PlayerId))
            {
                throw new ArgumentException($"Seat {player.Seat} is outside the table, or a seat or a player is given twice.", nameof(snapshot));
            }

            players.Add(Seat(player, snapshot.Wire));
        }

        var running = snapshot.Wire == TableWireKind.GenerationB && snapshot.Phase == TablePhase.Playing && gameState == (long)TablePhase.Playing;
        var body = new JsonObject
        {
            ["cmd"] = Int(TableWire.Snapshot),
            ["b"] = Int(snapshot.Stake),
            ["gS"] = Int(running ? GenerationBRunning : gameState),
            ["rmT"] = Int(snapshot.CountdownMilliseconds),
            ["aid"] = Int(TableWire.Asset),
            ["Mu"] = Int(snapshot.Seats),
            ["hpwd"] = false,
            ["tfeg"] = Int(snapshot.ResultMilliseconds),
            ["ps"] = players,
        };
        if (snapshot.Wire == TableWireKind.GenerationB && snapshot.Chat is { Count: > 0 } said)
        {
            body["cH"] = ChatHistory(said);
        }

        if (extras is not null)
        {
            foreach (var field in extras)
            {
                body[field.Key] = field.Value?.DeepClone();
            }
        }

        return Extension(body);
    }

    /// <summary>
    /// 200 with <c>t: 1</c>, somebody sat down: <c>p</c> is the seat as a snapshot row (TLFS:715-731). <c>p</c> is required
    /// (TypeError without it).
    /// </summary>
    public static JsonArray SeatJoined(TableSeat player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return SeatJoined(Seat(player, TableWireKind.Sunwin));
    }

    /// <summary>
    /// <c>re</c> of a 202 that resumes a running round, as the table's wire spells it: Sunwin's client reads the number 1
    /// (TienLenFullScreenGameView.ts:805); the generation-B client resumes only on <c>true</c>, compared strictly, and otherwise shows
    /// "the table is playing, please wait" (GameBaseController.ts:63-69; docs/cong/go88/HOP-DONG-BAN-CHOI.md §3.2).
    /// </summary>
    public static JsonNode ResumeMark(TableSnapshot table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return table.Wire == TableWireKind.GenerationB ? JsonValue.Create(true) : Int(1);
    }

    /// <summary>
    /// 200 with <c>t: 1</c> from the row a GAME draws for the seat in its own snapshot (202): a page of the family
    /// <c>BaseBettingGame</c> reads the same fields in both (Liêng's <c>As</c>, <c>rM</c> — AloneLiengMessageManager.ts:132-149).
    /// For a game that draws the plain row it is <see cref="SeatJoined(TableSeat)"/>, byte for byte.
    /// </summary>
    public static JsonArray SeatJoined(JsonObject row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row["uid"] is null)
        {
            throw new ArgumentException("A seat's row names its player.", nameof(row));
        }

        return Extension(new JsonObject { ["cmd"] = Int(TableWire.SeatChange), ["t"] = Int(1), ["p"] = row.DeepClone() });
    }

    /// <summary>
    /// 699 to the table: a seat's chips after a buy-in, as its transaction wrote them (<c>m</c>, absolute) — or, to its sender
    /// alone, the chips it HAS for a buy-in the table did not take: one its page sent by itself while a round is on (probe
    /// L7; docs/THIET-KE-VI-BAN.md §11 Q-C). No toast either way.
    /// </summary>
    public static JsonArray BoughtIn(long playerId, long chips)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(chips);
        return Extension(new JsonObject { ["cmd"] = Int(TableWire.BuyIn), ["uid"] = TableWire.Uid(playerId), ["m"] = Int(chips) });
    }

    /// <summary>
    /// 200 with <c>t: 2</c>, a seat is empty again: only <c>p.uid</c> is read (TLFS:732-735). Never for a seat that still
    /// holds cards in a running game: at a four-seat table the client clears its table one pass early (TLFS:1449-1457).
    /// </summary>
    public static JsonArray SeatLeft(long playerId) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(TableWire.SeatChange),
            ["t"] = Int(2),
            ["p"] = new JsonObject { ["uid"] = TableWire.Uid(playerId) },
        });

    /// <summary>
    /// 203, the table has a new owner (TLFS:568-570, 614-626). EVERY 203 hides the "SẴN SÀNG" button of every page that is
    /// not the owner (TLFS:622): a fresh snapshot and the ready frames of the seats that are ready must follow it.
    /// </summary>
    public static JsonArray OwnerChanged(long playerId) =>
        Extension(new JsonObject { ["cmd"] = Int(TableWire.OwnerChange), ["uid"] = TableWire.Uid(playerId) });

    /// <summary>
    /// 5, a seat is ready (TLFS:565-567, 628-633) — told to everybody, the seat itself included: its own ready mark is what
    /// makes a page take part in the next deal (TLFS:1184, 1226-1228), and only this frame sets it.
    /// </summary>
    public static JsonArray Ready(long playerId) =>
        Extension(new JsonObject { ["cmd"] = Int(TableWire.Ready), ["uid"] = TableWire.Uid(playerId) });

    /// <summary>
    /// 204, the invitation to say "ready" at a table of the family <c>BaseBettingGame</c> (<see cref="TableWire.ReadyInvite"/>):
    /// no field is read. A seated page answers with cmd 5 by itself (the owner's, or "auto ready") or shows its ready
    /// button, and clears the round before. A Liêng page counts each one its player answered with nothing pressed as a
    /// round not played, and LEAVES by itself at the fourth (AloneLiengMessageManager.ts:178;
    /// AlonePokerFullScreenGameView.ts:1308-1314) — so it is sent once a round, and otherwise only to a seat whose page
    /// has no other way to show its button.
    /// </summary>
    public static JsonArray ReadyInvite() => Extension(new JsonObject { ["cmd"] = Int(TableWire.ReadyInvite) });

    /// <summary>
    /// The countdown to a round, <c>{cmd: START_BETTING, T}</c>: <c>T</c> in MILLISECONDS — every page of the family reads
    /// <c>startBetting(T / 1000)</c> and nothing else of it (AloneBinhMessageManager.ts:136; AloneLiengMessageManager.ts:174;
    /// AlonePokerMessageManager.ts:194; AloneXitoMessageManager.ts:185). A page that sees one seat or none stops its
    /// countdown instead (AlonePokerFullScreenGameView.ts:677-689). No frame takes a countdown back: a fresh 202 does.
    /// </summary>
    /// <param name="command">The game's START_BETTING (Mậu Binh 607, Liêng 708).</param>
    /// <param name="left">What is left of the countdown: above zero.</param>
    public static JsonArray Countdown(long command, TimeSpan left)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(command);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(left, TimeSpan.Zero);
        return Extension(new JsonObject { ["cmd"] = Int(command), ["T"] = Int(Milliseconds(left)) });
    }

    /// <summary>A span on the wire: whole milliseconds, rounded UP — a countdown that is still running never reads 0, which every page takes for "none".</summary>
    public static long Milliseconds(TimeSpan span) => span <= TimeSpan.Zero ? 0 : (span.Ticks + TimeSpan.TicksPerMillisecond - 1) / TimeSpan.TicksPerMillisecond;

    /// <summary>
    /// 102, a chat line of a seat (TLFS:560-564) — to everybody, the writer included: the client shows nothing of its own
    /// until it comes back. <c>emo_1</c> … <c>emo_16</c> play an emoticon.
    /// </summary>
    public static JsonArray Chat(long playerId, string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(TableWire.Chat), ["uid"] = TableWire.Uid(playerId), ["mgs"] = message });
    }

    /// <summary>
    /// 102 on <paramref name="wire"/>: the generation-B client writes <c>dn</c> beside the line in its chat log, an empty name without it
    /// (GameController.ts:863-881; docs/cong/go88/HOP-DONG-BAN-CHOI.md §3.4). Sunwin's is <see cref="Chat(long, string)"/>.
    /// </summary>
    public static JsonArray Chat(long playerId, string message, string displayName, TableWireKind wire)
    {
        ArgumentNullException.ThrowIfNull(displayName);
        var frame = Chat(playerId, message);
        if (wire == TableWireKind.GenerationB)
        {
            ((JsonObject)frame[1]!)["dn"] = displayName;
        }

        return frame;
    }

    /// <summary>
    /// <c>cH</c> of a generation-B room's 202: the room's last lines, oldest first — <c>uid</c>, <c>tst</c> (ms since 1970), <c>mgs</c> and
    /// <c>fu</c>, the writer's name (ChatController.ts:201-307, creatChatHistory). The client empties its chat box at every 202 and fills it
    /// with these (GameController.ts:352-359 Hitclub, :354-361 Go88): without them every join and every reconnection wipes the chat. A line
    /// whose writer has no name is left out: the client would show an empty row for it. The chat box of Xóc Đĩa and Bầu Cua holds 50 lines
    /// (ChatInGamePopupBauCua.prefab, <c>totalChatItem</c>).
    /// </summary>
    public static JsonArray ChatHistory(IEnumerable<TableChatLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var history = new JsonArray();
        foreach (var line in lines)
        {
            if (line.DisplayName.Length > 0 && line.Text.Length > 0)
            {
                history.Add(new JsonObject
                {
                    ["uid"] = TableWire.Uid(line.WriterId),
                    ["tst"] = Int(line.At.ToUnixTimeMilliseconds()),
                    ["mgs"] = line.Text,
                    ["fu"] = line.DisplayName,
                });
            }
        }

        return history;
    }

    /// <summary>106, the answer to "Báo quây": the client shows <c>mgs</c> in a popup (TLFS:793-798).</summary>
    public static JsonArray ReportAnswer(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(TableWire.Report), ["mgs"] = message });
    }

    /// <summary>
    /// 1, words for one player: a toast at the table (TLFS:790-792), at the table list (TVC:445) and in the lobby
    /// (LVC:2131-2143). <c>mgs</c> is required in all three (<c>.length</c> of nothing is a TypeError); an empty one shows
    /// nothing.
    /// </summary>
    public static JsonArray Error(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return Extension(new JsonObject { ["cmd"] = Int(TableWire.Error), ["mgs"] = message });
    }

    /// <summary>
    /// 307, 308 or 313 answered with a room: <c>ri</c>, from which the client sends JoinRoom(<c>ri.rid</c>, <c>ri.sid</c>,
    /// <c>ri.pwd ?? ""</c>) (TVC:418-434). <c>gid</c> must be a number: the client tests it with <c>===</c> for a buy-in game
    /// (GameInfo.ts:36-38). <c>sid</c> must be the socket's own server (0 on the lobby endpoint) or an id of get-bid's
    /// <c>servers[]</c>: any other does nothing at all (GamePlayManager.ts:94-134).
    /// </summary>
    public static JsonArray TableFound(long command, TableTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        if (command is not (TableWire.QuickPlay or TableWire.CreateTable or TableWire.QuickPlayWithBet))
        {
            throw new ArgumentOutOfRangeException(nameof(command), command, "A room is the answer to 307, 308 or 313.");
        }

        var ri = new JsonObject
        {
            ["rid"] = Int(ticket.RoomId),
            ["sid"] = Int(ticket.ServerId),
            ["gid"] = Int(ticket.GameId),
            ["b"] = Int(ticket.Stake),
            ["Mu"] = Int(ticket.Seats),
        };
        if (ticket.MostBuyIn > 0)
        {
            // A game that buys in BOOKS the room first, with min(MMBI, its balance) as its buy-in (TVC:426-431).
            ri["mMBI"] = Int(ticket.LeastBuyIn);
            ri["MMBI"] = Int(ticket.MostBuyIn);
        }

        return Extension(new JsonObject { ["cmd"] = Int(command), ["ri"] = ri });
    }

    /// <summary>
    /// 315, a place BOOKED at a table of a game that buys in: the client opens its slider from <c>mMBI</c> to <c>MMBI</c> in
    /// steps of <c>b</c> for <c>tfb</c> ms, and "VÀO BÀN" sends JoinRoom(<c>rid</c>, <c>sid</c>) — the table's own id, whatever
    /// the 315 named (TableViewController.ts:446-460; AloneBookRoomView.ts:96-160). <c>mMBI</c> and <c>MMBI</c> above 0.
    /// </summary>
    public static JsonArray Booked(TableTicket ticket, TimeSpan booking)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        if (ticket.RoomId <= 0 || ticket.RoomId >= TableWire.FirstPoolNumber || ticket.LeastBuyIn <= 0 || ticket.MostBuyIn < ticket.LeastBuyIn)
        {
            throw new ArgumentOutOfRangeException(nameof(ticket), "A booking names a table's own id, and a game that buys in.");
        }

        return Extension(new JsonObject
        {
            ["cmd"] = Int(TableWire.BookRoom),
            ["tfb"] = Int(Milliseconds(booking)),
            ["rid"] = Int(ticket.RoomId),
            ["b"] = Int(ticket.Stake),
            ["MMBI"] = Int(ticket.MostBuyIn),
            ["mMBI"] = Int(ticket.LeastBuyIn),
            ["sid"] = Int(ticket.ServerId),
            ["hpwd"] = false,
        });
    }

    /// <summary>
    /// 303, the players that could be invited: none (CUIP:78-89; TLFS:571-573). <c>us</c> is required — without it a
    /// TypeError, and the overlay the client put up stays for good (CUIP:61-64); empty, the client says "Không có người ở
    /// sảnh chờ!".
    /// </summary>
    public static JsonArray NobodyToInvite() =>
        Extension(new JsonObject { ["cmd"] = Int(TableWire.PlayersToInvite), ["us"] = new JsonArray() });

    /// <summary>
    /// 311 of the generation-B client, the stakes its "create a table" popup offers (BaseScene.ts:417-426; docs/cong/go88/
    /// HOP-DONG-BAN-CHOI.md §2.4): <c>b</c> is required — its <c>.length</c> is read —, and empty the client says "not enough money to
    /// create a table". Ascending, each once.
    /// </summary>
    public static JsonArray StakesToCreate(IReadOnlyList<long> stakes)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        var list = new JsonArray();
        var last = 0L;
        foreach (var stake in stakes)
        {
            if (stake <= last)
            {
                throw new ArgumentException("The stakes are above 0, ascending, each once.", nameof(stakes));
            }

            last = stake;
            list.Add(Int(stake));
        }

        return Extension(new JsonObject { ["cmd"] = Int(GenerationBCreateTable), ["b"] = list });
    }

    /// <summary>
    /// <c>lr</c> of cmd 100: the room the player still has a seat in — or a house room its page lost the socket at
    /// (IHouseRoomGame.AwayRoom). Present, it makes the client join it — from the lobby scene (LVC:2179-2197) and from inside a
    /// table after every login (TLFS:595-601; XocDiaFullScreenGameView.ts:663-675); absent, a page at a table gives the table
    /// up (TLFS:609). <c>sid</c> is required, as for <see cref="TableFound"/>.
    /// </summary>
    public static JsonObject LastRoom(TableLastRoom room)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (room.RoomId <= 0 || (room.RoomId >= TableWire.FirstPoolNumber && !HouseRoomId.Is(room.RoomId)))
        {
            throw new ArgumentOutOfRangeException(nameof(room), room.RoomId, "lr names a table's or a house room's own id, never a pool number.");
        }

        return new JsonObject { ["rid"] = Int(room.RoomId), ["sid"] = Int(room.ServerId), ["gid"] = Int(room.GameId) };
    }

    /// <summary>
    /// A seat's row as <paramref name="wire"/> draws it. The generation-B client hands <c>As</c> to every seat it adds and reads
    /// <c>As.rM</c> (GameController.ts:427-433; PlayerView.ts:185): without it the first row throws and the table stays blank. It counts
    /// a seat in the running round by <c>pi</c> (GameController.ts:435), and draws <c>a</c> as a frame of its atlas, "Avatar0" to "Avatar59"
    /// (PlayerView.ts:194-214): with "" there, every seat wore the first (docs/cong/go88/HOP-DONG-BAN-CHOI.md §3.3).
    /// </summary>
    private static JsonObject Seat(TableSeat player, TableWireKind wire)
    {
        ArgumentNullException.ThrowIfNull(player.DisplayName);
        ArgumentException.ThrowIfNullOrEmpty(player.Avatar);
        var row = new JsonObject
        {
            ["uid"] = TableWire.Uid(player.PlayerId),
            ["sit"] = Int(player.Seat),
            ["dn"] = player.DisplayName,
            ["m"] = Int(player.Balance),
            ["C"] = player.IsOwner,
            ["a"] = player.Avatar,
            ["r"] = player.IsReady,
        };
        if (wire == TableWireKind.GenerationB)
        {
            row["As"] = new JsonObject();
            row["pi"] = player.Dealt;
        }

        return row;
    }

    private static JsonArray Leave(bool accepted, string words) =>
        [Int(TableWire.LeaveRoomResponse), accepted, Int(0), Int(0), Int(NoReason), words];

    private static JsonArray Extension(JsonObject payload) => [Int(TableWire.ExtensionResponse), payload];

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    private static JsonValue Int(long value) => JsonValue.Create(value);
}

/// <summary>
/// A seat of a table as every page draws it — a row of <c>ps</c> in 202, and <c>p</c> of 200 (TLFS:675-698, 1427-1443):
/// <c>uid</c>, <c>sit</c>, <c>dn</c>, <c>m</c>, <c>C</c>, <c>a</c>, <c>r</c>. Real values also at a four-seat table: the client
/// itself hides names until the deal and shows the stored row then (BaseGameBaiPlayerView.ts:185-188, 198-205).
/// </summary>
/// <param name="Seat"><c>sit</c>, from 0: ascending seats are the order of play.</param>
/// <param name="DisplayName"><c>dn</c>: a string (the client reads its <c>.length</c>).</param>
/// <param name="Balance"><c>m</c>: the number under the name.</param>
/// <param name="IsOwner"><c>C</c>: the table's owner, who starts a game.</param>
/// <param name="Avatar"><c>a</c>: what the page of the wire draws beside the name — an image's address on Sunwin's, a frame of the client's own atlas on the generation-B one.</param>
/// <param name="IsReady"><c>r</c>: stored by the client and never shown — its ready marks come from cmd 5 alone (TLFS:1433).</param>
/// <param name="Chips">
/// At a table of the table stack: the seat's chips as the table last learnt them (<c>m</c> of the family
/// <c>BaseBettingGame</c>; the game draws it — <see cref="Balance"/> is then the MAIN balance, and Liêng's <c>rM</c> is the
/// two together). 0 at a table that holds per round.
/// </param>
/// <param name="Dealt">The seat is dealt into the round in progress, or the one whose result is shown (<c>pi</c>).</param>
public sealed record TableSeat(long PlayerId, int Seat, string DisplayName, long Balance, bool IsOwner, string Avatar, bool IsReady, long Chips = 0, bool Dealt = false);

/// <summary>Everything a plain 202 carries (TLFS:658-698).</summary>
/// <param name="Stake"><c>b</c>.</param>
/// <param name="Phase"><c>gS</c>.</param>
/// <param name="Seats"><c>Mu</c>: 2 draws one opponent and no "Báo quây" button (TLFS:1366-1370).</param>
/// <param name="ResultMilliseconds"><c>tfeg</c>: how long the client shows a result (TLFS:671-673, 996).</param>
/// <param name="Players"><c>ps</c>: everybody seated, the receiver among them.</param>
/// <param name="CountdownMilliseconds">
/// <c>rmT</c> of a waiting table: what is left of its countdown to a round, 0 when none runs. A page of the family
/// <c>BaseBettingGame</c> restarts its countdown from it (AloneBinhMessageManager.ts:103; AloneLiengMessageManager.ts:130).
/// </param>
/// <param name="Result">
/// In a RESULT PHASE: the frame that told the round's result (Tiến Lên's 252, Mậu Binh's 602), as everybody read it — the
/// phase is told as waiting, and a game whose page can replay a result draws it from this (Mậu Binh: <c>gS 5</c>, <c>fi</c>).
/// Null otherwise. Public: every seat of the table read it.
/// </param>
/// <param name="ResultLeftMilliseconds">With <see cref="Result"/>: what is left of the result phase, in milliseconds.</param>
/// <param name="Wire">Which client family's frames the table's host speaks (<see cref="TableWireKind"/>): Sunwin's unless the host says.</param>
/// <param name="Chat">
/// The table's last chat lines, oldest first, for the page of a generation-B client (<c>cH</c>, <see cref="TableFrames.ChatHistory"/>): every
/// 202 is its whole history of the table's talk. The builds of today keep it and draw none of it at a card table
/// (docs/THIET-KE-BOT-GAME-BAI.md §13.3). Null where nothing was said, or where the snapshot is no page's.
/// </param>
public sealed record TableSnapshot(
    long Stake,
    TablePhase Phase,
    int Seats,
    long ResultMilliseconds,
    IReadOnlyList<TableSeat> Players,
    long CountdownMilliseconds = 0,
    JsonArray? Result = null,
    long ResultLeftMilliseconds = 0,
    TableWireKind Wire = TableWireKind.Sunwin,
    IReadOnlyList<TableChatLine>? Chat = null);

/// <summary><c>ri</c> of 307 / 308 / 313: where to join (TVC:420-424).</summary>
/// <param name="RoomId"><c>rid</c>: a pool number, or the id of the table the player already sits at.</param>
/// <param name="ServerId"><c>sid</c>: the table server's slot.</param>
/// <param name="LeastBuyIn"><c>mMBI</c> of a game that buys in (Liêng); 0 for one that holds per round.</param>
/// <param name="MostBuyIn"><c>MMBI</c> of a game that buys in; 0 for one that holds per round — and then <c>ri</c> names neither.</param>
public sealed record TableTicket(long RoomId, long ServerId, long GameId, long Stake, long Seats, long LeastBuyIn = 0, long MostBuyIn = 0);

/// <summary><c>lr</c> of cmd 100: the table a player has a seat at, and the table server that holds it.</summary>
public sealed record TableLastRoom(long RoomId, long ServerId, long GameId);

/// <summary>A line a room's chat box shows a joiner (<see cref="TableFrames.ChatHistory"/>): its writer, the name it was said under, its words, its time.</summary>
public readonly record struct TableChatLine(long WriterId, string DisplayName, string Text, DateTimeOffset At);
