using Platform.Core.Identity;
using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Realtime;

/// <summary>
/// Frames the server sends, each spelled exactly as the client reads it. Client sources live under Client/assets/;
/// abbreviations: GPM = lobby/_restored_scripts/r000/GamePlayManager.ts, LVC = lobby/_restored_scripts/r002/
/// LobbyViewController.ts, DEF = base/_restored_scripts/r000/Define.ts. Contract: docs/HOP-DONG-DANG-NHAP.md.
/// </summary>
internal static class ServerFrames
{
    // Response types (DEF:1139-1144).
    private const long LogInResponse = 1;
    private const long LogOutResponse = 2;
    private const long ExtensionResponse = 5;
    private const long PingResponse = 6;

    /// <summary>GPM:465: index 1 is the outcome, tested for truth — a real boolean, never a string.</summary>
    public static JsonArray LogInSucceeded() => new() { Int(LogInResponse), true };

    /// <summary>GPM:502-509: the client shows index 5 in an error popup; 2-4 are not read.</summary>
    public static JsonArray LogInFailed(string message) => new() { Int(LogInResponse), false, Int(0), "", "", message };

    /// <summary>GPM:519: index 2 is the reason — 0 a plain logout (1 and 2 kicked, 4 signed in elsewhere).</summary>
    public static JsonArray LoggedOut(long reason) => new() { Int(LogOutResponse), true, Int(reason) };

    /// <summary>GPM:626-628: the ping id comes back at index 1 (the client pings again with id + 1).</summary>
    public static JsonArray Pong(long id) => new() { Int(PingResponse), Int(id) };

    /// <summary>
    /// cmd 100 USER_INFO, pushed after a lobby LogIn (LVC:2046-2152). <c>As</c> is required (TypeError without it);
    /// <c>ph</c> must be a string (ProfilesPopup.ts:428-441 calls .length); <c>a</c> must be a same-origin image URL
    /// (LVC:2160, loadRemote). <c>lr</c>, last in the frame, makes the client join that room (LVC:2179-2197; inside a
    /// table, TienLenFullScreenGameView.ts:595-601): only for a player whose seat can be joined again (docs/
    /// HOP-DONG-TIEN-LEN.md §7). <c>lg</c>, which the client reads the same way, is never sent. <c>ph</c> is the verified number MASKED
    /// (<see cref="PhoneNumbers.Wire"/>, docs/THIET-KE-XAC-MINH-SDT.md §8): LobbyViewController.ts:2218 and TableViewController.ts:474 set
    /// the profile's number from it, so every cmd 100 that carries <c>ph</c> carries the same.
    /// </summary>
    public static JsonArray UserInfo(
        long playerId, string displayName, long gold, long safe, string avatarUrl, TableLastRoom? lastRoom = null, string? phone = null,
        string? email = null)
    {
        var info = new JsonObject
        {
            ["cmd"] = Int(100),
            ["As"] = Balances(gold, safe),
            ["id"] = Int(playerId),
            ["dn"] = displayName,
            ["uid"] = playerId.ToString(CultureInfo.InvariantCulture),
            ["ph"] = PhoneNumbers.Wire(phone),
            // Client patch #64 (LobbyViewController USER_INFO): the profile's email, masked as StringUtils.maskEmail does; "" for none.
            ["em"] = EmailAddresses.Wire(email),
            ["a"] = avatarUrl,
            ["vba"] = Int(0),
        };
        if (lastRoom is not null)
        {
            info["lr"] = TableFrames.LastRoom(lastRoom);
        }

        return Extension(info);
    }

    /// <summary>
    /// cmd 104 MESSAGES_AND_NEWS, after a lobby LogIn and pushed again whenever the ticker changes (docs/THIET-KE-P4.md
    /// §4.6): each one replaces the lines shown (LVC:2002-2021, client 7b774c83). <c>ur</c> unread mails (the badge),
    /// <c>bcm</c> the ticker lines — an array of strings, required (.length) — and <c>na</c> > 0 flags new news.
    /// </summary>
    public static JsonArray MessagesAndNews(long unread, IEnumerable<string> tickerLines, long newNews)
    {
        var lines = new JsonArray();
        foreach (var line in tickerLines)
        {
            lines.Add(line);
        }

        return Extension(new JsonObject { ["cmd"] = Int(104), ["ur"] = Int(unread), ["bcm"] = lines, ["na"] = Int(newNews) });
    }

    /// <summary>
    /// cmd 310 REFRESH_MONEY: the answer to [6,"Simms","channelPlugin",{cmd:310}], and pushed whenever the ledger moved the
    /// player's balances (docs/THIET-KE-P4.md §4.6). Read with or without a request, in the lobby and in the table list
    /// (LVC:2101-2110, TableViewController.ts:402-410, client 7b774c83): <c>As</c> always, with both balances (C12).
    /// </summary>
    public static JsonArray RefreshMoney(long gold, long safe) =>
        Extension(new JsonObject { ["cmd"] = Int(310), ["As"] = Balances(gold, safe) });

    /// <summary>
    /// cmd 300 GET_TABLES, the answer (TableViewController.ts:397-399, TableListView.ts:298-313): <c>rs</c> the rows —
    /// required: without it a TypeError, and the client never asks again. Any answer stops the client asking every 5 s
    /// (TableListView.ts:256-265, C13).
    /// </summary>
    public static JsonArray TableList(IEnumerable<TableRow> rows)
    {
        var list = new JsonArray();
        foreach (var row in rows)
        {
            list.Add(row.ToJson());
        }

        return Extension(new JsonObject { ["cmd"] = Int(300), ["rs"] = list });
    }

    /// <summary>
    /// cmd 307 QUICK_PLAY, 308 CREATE_TABLE or 313 QUICK_PLAY_WITH_BET answered without a room: no <c>ri</c>, so the client
    /// takes its overlay down and shows <c>mgs</c> (TableViewController.ts:418-441). The overlay has no deadline: these are
    /// always answered (C14).
    /// </summary>
    public static JsonArray NoTable(long command, string message) =>
        Extension(new JsonObject { ["cmd"] = Int(command), ["mgs"] = message });

    private static JsonObject Balances(long gold, long safe) => new() { ["gold"] = Int(gold), ["safe"] = Int(safe) };

    /// <summary>GPM:614-625, LVC:1899-1901: the payload object is at index 1.</summary>
    private static JsonArray Extension(JsonObject payload) => new() { Int(ExtensionResponse), payload };

    // Integers always as long: the codec writes a long in its smallest MessagePack form and as a JSON number.
    internal static JsonValue Int(long value) => JsonValue.Create(value);
}

/// <summary>
/// One row of the table list (cmd 300 <c>rs</c>), keyed as TableListView.ts:304-308 reads it. Every key is written out,
/// never derived by a naming policy: <c>MMBI</c> (the largest buy-in) and <c>mMBI</c> (the smallest) differ only in case
/// (C17). P4 sends no row; P6 fills them, and the golden frame pins every key from now on (docs/THIET-KE-P4.md §4.6).
/// </summary>
/// <param name="Inc">The client leaves out a row whose <c>inc</c> is 1 (TableListView.ts:304); what it stands for is settled
/// with P6's tables.</param>
/// <param name="MaxUsers">Seats at the table.</param>
/// <param name="UserCount">Players seated.</param>
/// <param name="MinMoney">The least balance that may sit down.</param>
/// <param name="ChanModes">Chắn's game modes (<c>rMt</c>), on its tables only.</param>
/// <param name="Jackpot">
/// A jackpot's meter (<c>jpa</c>), on the generation-B Xóc Đĩa's Phoenix row only while "Hũ Phụng" runs: a house row shows it in place of its least
/// money (TableCellRoomXocDia.ts:45-55). No other row carries it.
/// </param>
internal sealed record TableRow(
    long Inc,
    long GameId,
    long RoomId,
    long Bet,
    long ServerId,
    long MaxUsers,
    long UserCount,
    long MinMoney,
    long MinBuyIn,
    long MaxBuyIn,
    bool HasPassword,
    bool IsBigTable,
    ChanModes? ChanModes,
    long? Jackpot = null)
{
    public JsonObject ToJson()
    {
        var row = new JsonObject
        {
            ["inc"] = ServerFrames.Int(Inc),
            ["gid"] = ServerFrames.Int(GameId),
            ["rid"] = ServerFrames.Int(RoomId),
            ["b"] = ServerFrames.Int(Bet),
            ["sid"] = ServerFrames.Int(ServerId),
            ["Mu"] = ServerFrames.Int(MaxUsers),
            ["uC"] = ServerFrames.Int(UserCount),
            ["mM"] = ServerFrames.Int(MinMoney),
            ["mMBI"] = ServerFrames.Int(MinBuyIn),
            ["MMBI"] = ServerFrames.Int(MaxBuyIn),
            ["hpwd"] = HasPassword,
            ["hg"] = IsBigTable,
        };
        if (ChanModes is { } modes)
        {
            // TableListView.ts:305-308: read only when present.
            row["rMt"] = new JsonObject { ["gM"] = ServerFrames.Int(modes.GameMode), ["ckM"] = ServerFrames.Int(modes.ChickyMode) };
        }

        if (Jackpot is { } pot)
        {
            // TableCellRoomXocDia.ts:45, :49-52: read only when present.
            row["jpa"] = ServerFrames.Int(pot);
        }

        return row;
    }
}

/// <summary>Chắn's modes of a table (<c>rMt</c>: <c>gM</c>, <c>ckM</c>; TableListView.ts:306-308).</summary>
internal sealed record ChanModes(long GameMode, long ChickyMode);
