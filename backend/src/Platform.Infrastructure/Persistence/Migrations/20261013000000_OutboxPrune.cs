using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The outbox's pruning (P7 ops, 2026-10-13): a NOLOGIN role of its own and the SECURITY DEFINER function
    /// <c>outbox.prune_delivered</c> it owns — the runtime role may execute it, and it deletes only delivered messages past a
    /// retention of an hour at the least, in bounded batches. The SQL lives in Persistence/Sql/V015_outbox_prune.sql.
    /// </summary>
    public partial class OutboxPrune : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V015_outbox_prune.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Migrations are forward-only.");
        }
    }
}
