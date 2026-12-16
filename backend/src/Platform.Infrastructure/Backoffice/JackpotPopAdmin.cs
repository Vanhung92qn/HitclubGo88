using System.Collections.Immutable;
using System.Data;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Games.Aviator;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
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
/// What an ask came to. Rồng Hổ's ask says why it was not asked (<paramref name="Refused"/>, V104): <c>closed</c> (no round
/// taking bets a second from its close), <c>wallet</c> (a wallet bet the gate — Roulette's, until it moves to the jackpot's
/// version 2; Rồng Hổ's no longer since V270), <c>forced</c> (the round's result is set),
/// <c>standing</c> (the round has an ask), <c>gate</c>, <c>no_pool</c>; <paramref name="Gn"/> the round, when there is one.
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
    /// <summary>Rồng Hổ's gid: its pops go through its own ask function (V103), on gates 1 Rồng, 2 Hổ, 3 Hòa.</summary>
    public const short RongHoGameId = 507;

    public const short RouletteGameId = 427;

    /// <summary>Sun Rồng's gid: its pops go through its own ask function (V233), on a colour, gates 1 to 7.</summary>
    public const short SunRongGameId = 501;

    /// <summary>Kỳ Lân's gid: its pops go through its own ask function (V293), on a gate, 0 to 6.</summary>
    public const short QilinGameId = 508;

    /// <summary>Tài Xỉu's gid: its pops go through its own ask function (V577), on a side, gates 1 Tài and 2 Xỉu.</summary>
    public const short TaiXiuGameId = 100;

    /// <summary>
    /// Bầu Cua's versions that keep a jackpot — a row in game.jackpot_pool —, asked through the family's ask function (V047): Lộc Thú 16
    /// and Classic 12 (V032_baucua_jackpot.sql:21-23), FourReels 2012 (V640_baucua_four_reels.sql:44-45); their gids are the wire's
    /// (BauCuaLocThuWire.cs:14, BauCuaClassicWire.cs:14, BauCuaFourReelsWire.cs:20). Bonus (3012) keeps none: never asked. A new version
    /// with a jackpot is added here on purpose (JackpotPopAdminSwitchTests pins the list against the pools).
    /// </summary>
    public static ImmutableArray<short> BauCuaGameIds { get; } = [16, 12, 2012];

    /// <summary>Whether this panel pops the game <paramref name="gameId"/>, asked with a room (Xóc Đĩa Tứ Linh's jackpot room) or without.</summary>
    public static bool Pops(short gameId, bool room) => AskOf(gameId, room) is not null;

    /// <summary>
    /// The ask function of the game <paramref name="gameId"/>, with a room or without: null when no game this panel pops is that one.
    /// Every Aviator version (<see cref="AviatorVersions"/>) through Aviator's own (V203), on gate 0 alone.
    /// </summary>
    private static string? AskOf(short gameId, bool room) => room
        ? gameId == XocDiaJackpotRoom.GameId ? "SELECT game.admin_ask_xocdia_jackpot($1, $2, $3, $4, $5)" : null
        : gameId switch
        {
            RongHoGameId => "SELECT game.admin_ask_rongho_jackpot($1, $2, $3, $4)::text",
            RouletteGameId => "SELECT game.admin_ask_roulette_jackpot($1, $2, $3, $4)::text",
            SunRongGameId => "SELECT game.admin_ask_sunrong_jackpot($1, $2, $3, $4)::text",
            QilinGameId => "SELECT game.admin_ask_qilin_jackpot($1, $2, $3, $4)::text",
            TaiXiuGameId => "SELECT game.admin_ask_taixiu_jackpot($1, $2, $3, $4)::text",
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
                // Rồng Hổ's ask answers in jsonb (V104): {"id", "gn"}, or {"refused", "gn"?}.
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
