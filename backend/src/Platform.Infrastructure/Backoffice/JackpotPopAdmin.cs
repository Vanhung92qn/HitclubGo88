using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Games.Aviator;
using Games.BatMon;
using Games.HacHong;
using Games.RussianRoulette;
using Games.TamHoa;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Games.XocDia.SevenGates;
using Platform.Infrastructure.Identity;

namespace Platform.Infrastructure.Backoffice;

public enum JackpotPopAskResult
{
    /// <summary>The ask was written; the game's next empty-round close pops it (Model A, LAB).</summary>
    Asked,

    /// <summary>No open round, or a pop was already asked/popped for the open round.</summary>
    NotAsked,

    /// <summary>Sign-up is open, or the game's jackpot switch is off (JackpotSwitch): the jackpot pop (LAB) is off.</summary>
    Disabled,

    /// <summary>
    /// No game this panel pops has the gid — or has it with a room when the gid's ask takes none, or without one when it takes one:
    /// refused before any read, with its audit row alone (<see cref="JackpotPopAdmin.Pops"/>).
    /// </summary>
    UnknownGame,
}

/// <summary>
/// What an ask came to. An ask answered in jsonb — Tài Xỉu's (V577) and Aviator's (V203) — says why it was not asked
/// (<paramref name="Refused"/>): <c>closed</c> (no round taking bets), <c>forced</c> (the round's result is set), <c>standing</c>
/// (the round has an ask), <c>gate</c>, <c>no_pool</c>, and Aviator's own; <paramref name="Gn"/> the round, when there is one.
/// </summary>
public sealed record JackpotPopAsked(JackpotPopAskResult Result, string? Refused = null, long? Gn = null);

/// <summary>
/// The admin panel's "nổ hũ" (jackpot pop, P8, Model A LAB) for the jackpot games <see cref="Pops"/> names, connected as
/// backoffice_app. It asks a pop of the game's open round through the narrow SECURITY DEFINER function
/// <c>game.admin_ask_baucua_jackpot</c> (so this role never reads game.baucua_round or writes game.jackpot_pop itself); the
/// game's next close with no wallet bet decides it and divides the pool to the virtual table's names. Refused while public
/// sign-up is open, and for a game whose jackpot switch is off (JackpotSwitch, the setting its host reads); before either, for a gid
/// of no game it pops (UnknownGame). Every ask writes an audit.event row.
/// </summary>
public sealed class JackpotPopAdmin(NpgsqlDataSource dataSource, IConfiguration configuration)
{
    /// <summary>
    /// Asks a pop. <paramref name="room"/> present routes to Xóc Đĩa's per-room ask (only its jackpot room pops); null is
    /// Bầu Cua's per-game ask. Both are narrow SECURITY DEFINER functions — this role reads no round and writes no
    /// jackpot_pop itself. Returns NotAsked when there is no open round or a pop was already asked/popped for it.
    /// </summary>
    /// <summary>Tài Xỉu's gid: its pops go through its own ask function (V577), on a side, gates 1 Tài and 2 Xỉu.</summary>
    public const short TaiXiuGameId = 100;

    /// <summary>
    /// Bầu Cua's versions that keep a jackpot — a row in game.jackpot_pool —, asked through the family's ask function (V047): FourReels
    /// 2012 (V640_baucua_four_reels.sql:44-45) and Mini 4012 (V910_baucua_mini.sql); their gids are the wires'
    /// (BauCuaFourReelsWire.cs:20, BauCuaMiniWire.cs:24). Bonus (3012) keeps none: never asked.
    /// A new version with a jackpot is added here on purpose (JackpotPopAdminSwitchTests pins the list against the pools).
    /// </summary>
    public static ImmutableArray<short> BauCuaGameIds { get; } = [2012, 4012];

    /// <summary>Whether this panel pops the game <paramref name="gameId"/>, asked with a room (Xóc Đĩa's jackpot rooms) or without.</summary>
    public static bool Pops(short gameId, bool room) => AskOf(gameId, room) is not null;

    /// <summary>
    /// The ask function of the game <paramref name="gameId"/>, with a room or without: null when no game this panel pops is that one.
    /// Every Aviator version (<see cref="AviatorVersions"/>) through Aviator's own (V203), on gate 0 alone. Bát Môn 601 through its own
    /// (V752), on a gate 0..7. Tam Hoa 602 through its own (V792), on a gate 1..3. Hắc Hồng 610 through its own (V922), on a SUIT entry
    /// 5..8 alone — a pop deals a straight flush of the suit asked, which pays four entries at once (contract §8.4). Cò Quay Nga 611 through
    /// its own (V932), on a chamber 1..6. Xóc Đĩa 2009 with a room through its own (V803), its
    /// Phoenix room 9 on gate 7 alone — "the bowl's gate" —, answered in jsonb. Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 through theirs (V811),
    /// on gates 1..2 and 1..7.
    /// </summary>
    private static string? AskOf(short gameId, bool room) => room
        ? gameId switch
        {
            XocDiaJackpotRoom.GameId => "SELECT game.admin_ask_xocdia_jackpot($1, $2, $3, $4, $5)",
            XocDiaSevenGatesJackpotRoom.GameId => "SELECT game.admin_ask_xocdia_seven_gates_jackpot($1, $2, $3, $4, $5)::text",
            _ => null,
        }
        : gameId switch
        {
            TaiXiuGameId => "SELECT game.admin_ask_taixiu_jackpot($1, $2, $3, $4)::text",
            BatMonGame.GameId => "SELECT game.admin_ask_batmon_jackpot($1, $2, $3, $4)::text",
            TamHoaGame.GameId => "SELECT game.admin_ask_tamhoa_jackpot($1, $2, $3, $4)::text",
            HacHongGame.GameId => "SELECT game.admin_ask_hachong_jackpot($1, $2, $3, $4)::text",
            RussianRouletteGame.GameId => "SELECT game.admin_ask_russianroulette_jackpot($1, $2, $3, $4)::text",
            LiveJackpotAdmin.TaiXiuGameId or LiveJackpotAdmin.XocDiaGameId => "SELECT game.admin_ask_live_jackpot($1, $2, $3, $4)::text",
            _ when AviatorVersions.Find(gameId) is not null => "SELECT game.admin_ask_aviator_jackpot($1, $2, $3, $4)::text",
            _ when BauCuaGameIds.Contains(gameId) => "SELECT game.admin_ask_baucua_jackpot($1, $2, $3, $4)",
            _ => null,
        };

    public async Task<JackpotPopAsked> AskAsync(
        short gameId, int gate, int? room, long actorUserId, string actorUsername, string? note, IPAddress? ip, CancellationToken cancellationToken)
    {
        var by = $"admin:{actorUsername}";
        var askOf = AskOf(gameId, room is not null);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken).ConfigureAwait(false);

        // 🔴 A game this panel does not pop is refused first, whatever the configuration says, with nothing read and its audit row
        // alone; an audit that cannot be written throws, and nothing was asked (a brake fails closed: CLAUDE.md rule 16). Never a
        // default ask: a gid no branch named used to reach Bầu Cua's.
        if (askOf is null)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "jackpot.pop.refused", $"game:{gameId}",
                $"{{\"gate\":{gate}{(room is { } at ? $",\"room\":{at}" : string.Empty)},\"reason\":\"unknown_game\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new JackpotPopAsked(JackpotPopAskResult.UnknownGame);
        }

        if (!IdentityOptions.RegistrationClosed(configuration))
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "jackpot.pop.refused", $"game:{gameId}",
                $"{{\"gate\":{gate},\"reason\":\"sign_up_open\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new JackpotPopAsked(JackpotPopAskResult.Disabled);
        }

        // The game's own switch, as its host reads it (JackpotSwitch: Jackpot:Games:<gid>:Enabled true AND sign-up closed): a game
        // whose jackpot does not run has no close to decide an ask, which would stand for ever. Refused before its ask function.
        if (!JackpotSwitch.Read(configuration, gameId).On)
        {
            await BackofficeAudit.WriteAsync(
                connection, transaction, actorUserId, "jackpot.pop.refused", $"game:{gameId}",
                $"{{\"gate\":{gate},\"reason\":\"jackpot_off\"}}", ip, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            return new JackpotPopAsked(JackpotPopAskResult.Disabled);
        }

        long? popId;
        string? refused = null;
        long? gn = null;
        await using (var ask = new NpgsqlCommand(askOf, connection, transaction))
        {
            ask.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
            if (room is { } theRoom)
            {
                ask.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)theRoom });
            }

            ask.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)gate });
            ask.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = by });
            ask.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)note ?? DBNull.Value });
            var answer = await ask.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            if (answer is string text)
            {
                // Tài Xỉu's, Aviator's, Xóc Đĩa 2009's and the Live tables' asks answer in jsonb: {"id", "gn", …}, or {"refused", "gn"?}.
                using var document = JsonDocument.Parse(text);
                var root = document.RootElement;
                popId = root.TryGetProperty("id", out var id) ? id.GetInt64() : null;
                refused = root.TryGetProperty("refused", out var why) ? why.GetString() : null;
                gn = root.TryGetProperty("gn", out var number) ? number.GetInt64() : null;
            }
            else
            {
                popId = answer is long id ? id : null;
            }
        }

        await BackofficeAudit.WriteAsync(
            connection, transaction, actorUserId, popId is null ? "jackpot.pop.not_asked" : "jackpot.pop.asked", $"game:{gameId}",
            $"{{\"gate\":{gate}{(room is { } rm ? $",\"room\":{rm}" : string.Empty)}{(popId is { } pid ? $",\"popId\":{pid.ToString(CultureInfo.InvariantCulture)}" : string.Empty)}{(refused is null ? string.Empty : $",\"refused\":\"{refused}\"")}}}", ip, cancellationToken).ConfigureAwait(false);

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return new JackpotPopAsked(popId is null ? JackpotPopAskResult.NotAsked : JackpotPopAskResult.Asked, refused, gn);
    }
}
