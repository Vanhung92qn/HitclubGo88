using Games.TrenDuoi;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Platform.Infrastructure.Games.TrenDuoi;

/// <summary>
/// The admin's levers on a step's card, read at the guess (docs/THIET-KE-TREN-DUOI.md §9, §16): a card set for the player, then a
/// bot's pop order (an ace for a guess that collects it), then the auto-lose percentage, then the stored card. Only while public
/// sign-up is closed, the lab gate. A read that fails means the stored card (CLAUDE.md rule 16): the brake never forces a loss on
/// uncertainty, nor a pop. Never throws for that.
/// </summary>
public sealed partial class TrenDuoiCardLever(NpgsqlDataSource dataSource, IRandomSource randomSource, bool labClosed, ILogger<TrenDuoiCardLever> logger) : ITrenDuoiCardLever
{
    private const int Percent = 100;

    public bool Steers => labClosed;

    public async Task<ShownCard> ChooseAsync(long playerId, Card current, Card stored, Direction direction, bool pop, CancellationToken cancellationToken)
    {
        if (!labClosed)
        {
            return new ShownCard(stored, false);
        }

        long? overrideId = null;
        short card = 0;
        short percent = 0;
        try
        {
            await using var command = dataSource.CreateCommand(
                $"""
                SELECT (SELECT r.id FROM game.trenduoi_result_override AS r WHERE r.player_id = $1 AND r.status = 1),
                       (SELECT r.card FROM game.trenduoi_result_override AS r WHERE r.player_id = $1 AND r.status = 1),
                       coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = {TrenDuoiOptions.GameId}), 0)
                """);
            command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = playerId });
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (!reader.IsDBNull(0))
            {
                overrideId = reader.GetInt64(0);
                card = reader.GetInt16(1);
            }

            percent = Convert.ToInt16(reader.GetValue(2), System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogReadFailed(logger, ex.GetType().Name);
            return new ShownCard(stored, false);
        }

        if (overrideId is { } id)
        {
            return new ShownCard(new Card(card), true, id);
        }

        if (pop && BotPop.Collects(current, direction))
        {
            return new ShownCard(BotPop.Ace(randomSource), true);
        }

        return AutoLose.Strikes(percent, randomSource.NextBelow(Percent)) && AutoLose.LosingCard(current, direction, randomSource) is { } losing
            ? new ShownCard(losing, true)
            : new ShownCard(stored, false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Trên Dưới's levers could not be read ({Kind}): the stored card stands")]
    private static partial void LogReadFailed(ILogger logger, string kind);
}
