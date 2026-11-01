using Npgsql;

namespace Platform.Infrastructure.Tables;

/// <summary>
/// The admin's settings for the bots of ONE card game (<c>game.card_bot_settings</c>, V094; docs/THIET-KE-BOT-GAME-BAI.md
/// §7.1, §12.4). Times are in milliseconds; a stake bound of null is no bound. The database bounds every value.
/// </summary>
/// <param name="BotsPerTable">The most bots at a table where a person sits.</param>
/// <param name="Skill">1 novice · 2 baseline · 3 expert.</param>
/// <param name="BuyInMinStakes">Liêng: the least chips a bot buys at a table, in stakes of the table.</param>
/// <param name="LossCap">The business-day loss of one bot at which recovery starts; 0 never.</param>
/// <param name="RecoveryMode">0 off · 1 light (the bias) · 2 strong (a set hand at every round).</param>
/// <param name="RecoveryExit">Recovery ends once the bot's business-day net is back at this.</param>
/// <param name="RecoverWithPeopleOnly">Recover only at a table where a person sits.</param>
/// <param name="ListPeak">How many players the game's table list shows besides those seated, at the evening peak at its busiest stake; 0 none (V095).</param>
/// <param name="GivePercent">The share of the deals where a person sits that the bots give away, 0 to 100; 0 never (V098).</param>
/// <param name="GiveAuto">The share follows the person's business day (V098): more while behind, none once well ahead.</param>
/// <param name="WinDeals">In the rounds not given away, the strongest cards of the table are a bot's (V098).</param>
public sealed record CardBotSettingsRow(
    short GameId,
    bool Enabled,
    short BotsPerTable,
    int JoinMinMs,
    int JoinMaxMs,
    long? StakeMin,
    long? StakeMax,
    short RoundsMin,
    short RoundsMax,
    int ThinkMinMs,
    int ThinkMaxMs,
    int ArrangeMinMs,
    int ArrangeMaxMs,
    short Skill,
    short DecoyTables,
    short BuyInMinStakes,
    short BuyInMaxStakes,
    long LossCap,
    short RecoveryMode,
    long RecoveryExit,
    bool RecoverWithPeopleOnly,
    short ListPeak,
    short GivePercent = 0,
    bool GiveAuto = false,
    bool WinDeals = false);

/// <summary>What the GAME HOST reads of the bots' settings, connected as platform_app: every period, never on a table's loop.</summary>
public interface ICardBotSettings
{
    /// <summary>Every card game's row, by game.</summary>
    Task<IReadOnlyList<CardBotSettingsRow>> ReadAsync(CancellationToken cancellationToken);
}

public sealed class CardBotSettingsStore(NpgsqlDataSource dataSource) : ICardBotSettings
{
    /// <summary>The columns of a row, in the order <see cref="Read"/> takes them.</summary>
    public const string Columns =
        "game_id, enabled, bots_per_table, join_min_ms, join_max_ms, stake_min, stake_max, rounds_min, rounds_max, "
        + "think_min_ms, think_max_ms, arrange_min_ms, arrange_max_ms, skill, decoy_tables, buy_in_min_stakes, "
        + "buy_in_max_stakes, loss_cap, recovery_mode, recovery_exit, recover_with_people_only, list_peak, give_percent, give_auto, win_deals";

    private const string SelectAll = "SELECT " + Columns + " FROM game.card_bot_settings ORDER BY game_id";

    public async Task<IReadOnlyList<CardBotSettingsRow>> ReadAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(SelectAll);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rows = new List<CardBotSettingsRow>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            rows.Add(Read(reader));
        }

        return rows;
    }

    /// <summary>One row of <see cref="Columns"/>, at the reader's current row.</summary>
    public static CardBotSettingsRow Read(NpgsqlDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return new CardBotSettingsRow(
            reader.GetInt16(0),
            reader.GetBoolean(1),
            reader.GetInt16(2),
            reader.GetInt32(3),
            reader.GetInt32(4),
            reader.IsDBNull(5) ? null : reader.GetInt64(5),
            reader.IsDBNull(6) ? null : reader.GetInt64(6),
            reader.GetInt16(7),
            reader.GetInt16(8),
            reader.GetInt32(9),
            reader.GetInt32(10),
            reader.GetInt32(11),
            reader.GetInt32(12),
            reader.GetInt16(13),
            reader.GetInt16(14),
            reader.GetInt16(15),
            reader.GetInt16(16),
            reader.GetInt64(17),
            reader.GetInt16(18),
            reader.GetInt64(19),
            reader.GetBoolean(20),
            reader.GetInt16(21),
            reader.GetInt16(22),
            reader.GetBoolean(23),
            reader.GetBoolean(24));
    }
}
