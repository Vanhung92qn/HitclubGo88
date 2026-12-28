using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Tam Hoa 602's admin board with what its virtual table shows (docs/cong/go88/HOP-DONG-TAM-HOA.md §8.5): game.tamhoa_admin_table replaced
    /// with a <c>virtual</c> key. The SQL lives in Persistence/Sql/V1131_tamhoa_admin_virtual.sql.
    /// </summary>
    public partial class TamHoaAdminVirtual : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V1131_tamhoa_admin_virtual.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
