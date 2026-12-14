using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hải Thần's (2400) own numbers (step B3), deployed after V590 and V591: its rooms 1 and 3 take its client's seven bullet levels,
    /// at most 7 levels for 2400 and 10 for any other version by a CHECK, and room 3's jackpot seed 5 000 000 — refused while a 2400 desk
    /// exists or its jackpot account holds an entry. The SQL lives in Persistence/Sql/V600_banca_hai_than_rules.sql.
    /// </summary>
    public partial class BanCaHaiThanLevels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V600_banca_hai_than_rules.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
