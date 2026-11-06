using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Infrastructure.Games.Chan;
using Platform.Protocol.Chan;

namespace Platform.GameHost.Games.Chan;

/// <summary>The lobby as one read saw it: its hall entries, its groups and its open tables.</summary>
internal sealed record ChanLobbyRead(IReadOnlyList<ChanHall> Halls, IReadOnlyList<ChanGroup> Groups, IReadOnlyList<ChanOpenTable> Tables);

/// <summary>
/// Chắn's lobby on the wire (docs/HOP-DONG-CHAN.md §11.3; Director7992.ts:387-596 = DIR): the hall entries (<c>rln</c>), the stakes of
/// the create box (<c>bln</c>), the group tiles (<c>grn</c>), the tables in play (<c>ts</c>), the sizes (<c>cp</c>), the help box's
/// entry ranges (<c>hiln</c>).
/// </summary>
internal static class ChanLobby
{
    /// <summary>The room under the service id: what the join, a leave, and a <c>glt</c> from the lobby carry.</summary>
    public static JsonObject Room(ChanLobbyRead lobby)
    {
        ArgumentNullException.ThrowIfNull(lobby);
        return new JsonObject
        {
            ["rln"] = Halls(lobby),
            ["bln"] = Stakes(lobby),
            ["grn"] = Groups(lobby),
            ["ts"] = Playing(lobby),
            ["cp"] = string.Join(',', lobby.Halls.SelectMany(hall => hall.Rules).Select(rule => rule.Capacity).Distinct().Order()
                .Select(capacity => capacity.ToString(CultureInfo.InvariantCulture))),
        };
    }

    /// <summary><c>hiln</c> answering <c>glr</c> (DIR:408-424): "hall:rule|size|least|most|đền làng;…,…" — the help box's "xMin – xMax".</summary>
    public static string Help(ChanLobbyRead lobby)
    {
        ArgumentNullException.ThrowIfNull(lobby);
        return string.Join(',', lobby.Halls.Select(hall => string.Create(
            CultureInfo.InvariantCulture,
            $"{hall.Id}:{string.Join(';', hall.Rules.Select(rule => $"{(int)rule.Rule}|{rule.Capacity}|{rule.EntryLeast}|{rule.EntryMost}|{hall.DenLang}"))}")));
    }

    /// <summary>
    /// <c>rln</c> (DIR:493-522): "hall:enabled:rule|size|most points|1|least points;…:đền làng:players,…" — the create box finds a hall
    /// entry by its đền làng and rule (PopupCreateTable7992.ts:354-365).
    /// </summary>
    private static string Halls(ChanLobbyRead lobby) =>
        string.Join(',', lobby.Halls.Select(hall =>
        {
            var players = lobby.Groups.Where(group => group.HallId == hall.Id).Sum(group => group.Seated);
            var rules = string.Join(';', hall.Rules.Select(rule =>
                string.Create(CultureInfo.InvariantCulture, $"{(int)rule.Rule}|{rule.Capacity}|{rule.MostPoints}|1|{rule.LeastPoints}")));
            return string.Create(CultureInfo.InvariantCulture, $"{hall.Id}:{(hall.Enabled ? 1 : 0)}:{rules}:{hall.DenLang}:{players}");
        }));

    /// <summary>
    /// <c>bln</c> (DataStore7992.ts:106-122): "rule|đền làng:s;s|đền làng:s;s,…", each s the stake in hundreds — every stake a rule and đền
    /// làng have in any hall: the create box offers them all, and the server finds the hall of the one chosen.
    /// </summary>
    private static string Stakes(ChanLobbyRead lobby)
    {
        var byRule = lobby.Halls.Where(hall => hall.Enabled)
            .SelectMany(hall => hall.Rules.Select(rule => (rule.Rule, hall.DenLang, hall.Stakes)))
            .GroupBy(entry => entry.Rule)
            .OrderBy(rule => (int)rule.Key);
        return string.Join(',', byRule.Select(rule =>
        {
            var denLangs = rule.GroupBy(entry => entry.DenLang).OrderBy(denLang => denLang.Key).Select(denLang =>
                $"{denLang.Key}:{string.Join(';', denLang.SelectMany(entry => entry.Stakes).Distinct().Order().Select(stake => (stake / 100).ToString(CultureInfo.InvariantCulture)))}");
            return $"{(int)rule.Key}|{string.Join('|', denLangs)}";
        }));
    }

    /// <summary>
    /// <c>grn</c> (DIR:544-565): "group:rule:seats:stake/1000:most/1000:players:size:players:0 on:least/1000:đền làng:0" per tile — the
    /// eighth field is 0 for a tile that is on (the opposite of the hall's flag, CFG:400).
    /// </summary>
    private static string Groups(ChanLobbyRead lobby) =>
        string.Join(',', lobby.Groups.Select(group => string.Create(
            CultureInfo.InvariantCulture,
            $"{group.Id}:{(int)group.Rule}:{group.Capacity}:{ChanWire.Thousandths(group.Stake)}:{ChanWire.Thousandths(group.EntryMost * group.Stake)}:{group.Seated}:{group.Capacity}:{group.Seated}:{(group.Enabled ? 0 : 1)}:{ChanWire.Thousandths(group.EntryLeast * group.Stake)}:{group.DenLang}:0")));

    /// <summary><c>ts</c> (RoomItem7992.ts:321-323): "group|table:players;…,…" — a group's tables with a round in play.</summary>
    public static string Playing(ChanLobbyRead lobby)
    {
        ArgumentNullException.ThrowIfNull(lobby);
        return string.Join(',', lobby.Tables.Where(table => table is { GroupId: not null, Playing: true })
            .GroupBy(table => table.GroupId!.Value)
            .OrderBy(group => group.Key)
            .Select(group => string.Create(
                CultureInfo.InvariantCulture,
                $"{group.Key}|{string.Join(';', group.Select(table => $"{ChanWire.TableId(table.Id)}:{table.Seated}"))}")));
    }
}
