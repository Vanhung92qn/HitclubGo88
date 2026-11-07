using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Bắn Cá's special fish (docs/THIET-KE-BAN-CA.md section 9.1): the lasers a squid's catch grants (held 24 hours, fired once),
    /// and catches that take fish along — a bomb's blast, the king's soldiers, a leader's followers — or come from a laser's beam.
    /// The SQL lives in Persistence/Sql/V342_banca_features.sql.
    /// </summary>
    public partial class BanCaFeatures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V342_banca_features.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only: sessions hold money's history.");
        }
    }
}
