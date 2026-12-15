using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

namespace Platform.Ledger.Tests.Operations.MigrationStreams;

/// <summary>
/// A line's migration stream for the tests of the mechanism (<see cref="Platform.Infrastructure.Persistence.LineMigrations"/>): what a line's
/// game brings, in miniature — a table of its own in <c>game</c> that references the player and is granted to the runtime role, its switch
/// row, then a change to its own table. No line's real stream exists before step D (docs/KE-HOACH-TAI-CAU-TRUC.md §2.5); this one lives only
/// in the tests' assembly, where EF Core finds its migrations by their <c>[DbContext]</c>. Its ids are of 2099, after every base migration.
/// </summary>
internal sealed class ProbeLineDbContext(DbContextOptions<ProbeLineDbContext> options) : DbContext(options)
{
    /// <summary>The stream's name: its history table is <c>__EFMigrationsHistory_probe</c>.</summary>
    public const string StreamName = "probe";

    /// <summary>The switch row the stream brings, and who it says changed it.</summary>
    public const short SwitchGameId = 9901;

    public const string SwitchChangedBy = "migration P001";
}

/// <summary>The stream's first migration: the line's table and its switch.</summary>
[DbContext(typeof(ProbeLineDbContext))]
[Migration(Id)]
internal sealed class ProbeLineRounds : Migration
{
    public const string Id = "20991201000000_ProbeLineRounds";

    /// <summary>Its SQL, as a line's migration would read it from its own assembly.</summary>
    public const string Sql =
        """
        CREATE TABLE game.probe_line_round (
            id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            player_id bigint NOT NULL REFERENCES identity.player (id),
            stake bigint NOT NULL CHECK (stake > 0));
        CREATE INDEX probe_line_round_player ON game.probe_line_round (player_id);
        GRANT SELECT, INSERT ON game.probe_line_round TO platform_app;
        INSERT INTO game.game_switch (game_id, open, changed_at, changed_by) VALUES (9901, false, now(), 'migration P001');
        """;

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(Sql);

    protected override void Down(MigrationBuilder migrationBuilder) => throw new NotSupportedException("Game migrations are forward-only.");

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => ProbeLineModel.Build(modelBuilder);
}

/// <summary>The stream's second migration: a column of its own table.</summary>
[DbContext(typeof(ProbeLineDbContext))]
[Migration(Id)]
internal sealed class ProbeLineRoundNote : Migration
{
    public const string Id = "20991201001000_ProbeLineRoundNote";

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("ALTER TABLE game.probe_line_round ADD COLUMN note text");

    protected override void Down(MigrationBuilder migrationBuilder) => throw new NotSupportedException("Game migrations are forward-only.");

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => ProbeLineModel.Build(modelBuilder);
}

/// <summary>The stream's model snapshot: no entity, as the base stream's (every table is hand-written SQL).</summary>
[DbContext(typeof(ProbeLineDbContext))]
internal sealed class ProbeLineDbContextModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder) => ProbeLineModel.Build(modelBuilder);
}

/// <summary>The model every migration of the stream targets: the base stream's annotations, nothing else.</summary>
internal static class ProbeLineModel
{
    public static void Build(ModelBuilder modelBuilder)
    {
        modelBuilder
            .HasAnnotation("ProductVersion", "10.0.12")
            .HasAnnotation("Relational:MaxIdentifierLength", 63);

        NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);
    }
}
