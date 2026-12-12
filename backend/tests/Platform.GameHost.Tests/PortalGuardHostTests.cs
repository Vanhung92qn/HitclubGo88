using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Persistence;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// Step 1.1 of the Hitclub and Go88 portals (docs/cong/KE-HOACH-HITCLUB-GO88.md §5): a game host whose portal is not its database's stops
/// before it starts anything — on real PostgreSQL, the whole host: every table's rows read before and after, row for row (PortalGuard).
/// </summary>
public sealed class PortalGuardHostTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_game_host_of_another_portal_stops_before_it_starts_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var before = await TablesAsync(db);
        // The check saw the data: the stamp, and the system accounts the migrations seed.
        Assert.Contains("\nplatform.portal=1:", before, StringComparison.Ordinal);
        Assert.Matches(@"\nledger\.account=[1-9][0-9]*:", before);

        var hitclub = new PortalHost(db, "hitclub");
        try
        {
            var failure = Assert.ThrowsAny<Exception>(() => hitclub.CreateClient());
            var refused = Innermost<PortalRefusedException>(failure);
            Assert.NotNull(refused);
            Assert.Equal("the database belongs to the portal 'sunwin', this process to 'hitclub' (Platform:Portal).", refused.Reason);
        }
        finally
        {
            await hitclub.DisposeAsync();
        }

        Assert.Equal(before, await TablesAsync(db));

        // The same database, the host naming no portal: it starts and answers — the refusal was the portal's.
        await using var own = new PortalHost(db, null);
        using var client = own.CreateClient();
        using var live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }

    /// <summary>Every table of the database, its row count and a digest of its rows: one line each, in order.</summary>
    private static async Task<string> TablesAsync(TestDatabase db)
    {
        var tables = new List<string>();
        await using (var list = db.Admin.CreateCommand(
                         """
                         SELECT format('%I.%I', n.nspname, c.relname)
                           FROM pg_class AS c JOIN pg_namespace AS n ON n.oid = c.relnamespace
                          WHERE c.relkind IN ('r', 'p') AND n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast')
                          ORDER BY 1
                         """))
        await using (var reader = await list.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                tables.Add(reader.GetString(0));
            }
        }

        var lines = new List<string>(tables.Count);
        foreach (var table in tables)
        {
            await using var read = db.Admin.CreateCommand(
                $"SELECT count(*)::text || ':' || md5(coalesce(string_agg(t::text, '|' ORDER BY t::text), '')) FROM {table} AS t");
            lines.Add($"{table}={(string)(await read.ExecuteScalarAsync(Ct))!}");
        }

        return string.Join('\n', lines);
    }

    private static T? Innermost<T>(Exception? failure) where T : Exception => failure switch
    {
        null => null,
        T found => found,
        AggregateException many => many.InnerExceptions.Select(Innermost<T>).FirstOrDefault(found => found is not null),
        _ => Innermost<T>(failure.InnerException),
    };

    private sealed class PortalHost(TestDatabase db, string? portal) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", "10000000");
            if (portal is not null)
            {
                builder.UseSetting(Portal.ConfigurationKey, portal);
            }
        }
    }
}
