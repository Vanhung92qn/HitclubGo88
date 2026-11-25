using Platform.Infrastructure.Tables;

namespace Platform.Ledger.Tests.Tables;

/// <summary>
/// The statements of the cash-out of stacks nobody uses as <see cref="CardTableStore"/> sent them before B2's round was asked
/// last, after the cheap conditions and their <c>OFFSET 0</c> (docs/THIET-KE-VONG-DOI-DU-LIEU.md §12, item 3), WORD FOR WORD
/// as they reached the database at f69b9593: the reference the statements now must answer exactly as. $1 slot · $2 epoch
/// (both NULL: every slot) · $3 the last sitting of the page before (the page), or the sittings a pass handed to a person
/// (the count).
/// </summary>
internal static class StrandedStacksBeforeOffsetZero
{
    private const string Stranded = """
        SELECT last.id AS sitting, stack.owner_id AS player
          FROM ledger.account AS stack
         CROSS JOIN LATERAL (SELECT s.id, s.table_id
                               FROM game.card_seat AS s
                              WHERE s.player_id = stack.owner_id
                              ORDER BY s.id DESC
                              LIMIT 1) AS last
          JOIN game.card_table AS t ON t.id = last.table_id
          JOIN game.card_game AS g ON g.game_id = t.game_id AND g.money_model = 2
         WHERE stack.kind = 3 AND stack.asset = 1 AND stack.balance > 0
           AND ($1::smallint IS NULL OR (t.host_slot = $1 AND t.host_epoch < least($2, (SELECT now_held.epoch FROM game.card_host AS now_held WHERE now_held.slot = $1))))
           AND NOT EXISTS (SELECT 1 FROM game.card_seat AS seated WHERE seated.player_id = stack.owner_id AND seated.left_at IS NULL)
           AND NOT EXISTS (SELECT 1 FROM game.card_round AS r
                  JOIN game.card_round_seat AS dealt ON dealt.round_id = r.id
                 WHERE dealt.player_id = stack.owner_id AND r.status IN (1, 4))
           AND NOT EXISTS (SELECT 1 FROM ledger.transaction AS cashed WHERE cashed.idempotency_key = 'tx:card-cashout:' || last.id)
        """;

    /// <summary>A page of the stranded sittings after $3, by sitting.</summary>
    public const string PageSql = "SELECT stranded.sitting, stranded.player FROM (" + Stranded + ") AS stranded WHERE stranded.sitting > $3 ORDER BY stranded.sitting LIMIT 200";

    /// <summary>How many stranded sittings, but those in $3.</summary>
    public const string CountSql = "SELECT count(*) FROM (" + Stranded + ") AS stranded WHERE stranded.sitting <> ALL($3)";
}
