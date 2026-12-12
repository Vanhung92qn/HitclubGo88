using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Platform.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// B7 of the operations upgrade: the background tasks' page — the admin's orders to the compaction and the data retention (a dry run,
    /// a run now, a pause and a resume of the schedule), the worker's schedule as it says it. The SQL lives in
    /// Persistence/Sql/V560_background_tasks.sql.
    /// </summary>
    public partial class BackgroundTasks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(EmbeddedSql.Read("V560_background_tasks.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Game migrations are forward-only.");
        }
    }
}
