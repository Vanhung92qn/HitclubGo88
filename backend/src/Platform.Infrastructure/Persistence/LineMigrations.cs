using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Platform.Infrastructure.Persistence;

/// <summary>
/// A line's migration stream (docs/KE-HOACH-TAI-CAU-TRUC.md §2.5): the tables and schema changes of the games of ONE line (Sunwin, or
/// Hitclub and Go88), applied only to the databases of that line's portals. Three streams in all, each with a history table of its own:
/// <list type="bullet">
/// <item>the base stream — <see cref="PlatformDbContext"/>, its migrations in this assembly, <c>public."__EFMigrationsHistory"</c>: every
///   migration from V001 on, and every platform migration to come. Every database runs it, first;</item>
/// <item>a line's stream — the line's own <see cref="DbContext"/>, its migrations in that context's assembly (EF Core finds them by their
///   <c>[DbContext]</c>), <c>public."__EFMigrationsHistory_&lt;name&gt;"</c>. Its databases run it after the base stream.</item>
/// </list>
/// The platform names no line: a line's migrator host gives its stream to <see cref="PlatformMigrator.RunAsync"/>. A line's stream changes
/// no object of the platform and adds no row to a closed list (account kinds, transaction kinds, player kinds): those are the base stream's,
/// so <c>AccountKind</c> matches the table on every database. The tests hold a stream to that on real PostgreSQL (PlatformFootprint, in
/// Platform.Ledger.Tests). A game's compaction (its CHECK and functions in <c>ledger</c>) is therefore a base-stream migration too.
/// </summary>
/// <remarks>
/// The rows of the generation-B games that the base stream brought before the streams split — their switches, leases, card tables, pools
/// and settings (2001, 2002, 2004, 2005, 2007, 2008, 2009, 2100, 2202, 2204, 2305, 2306, 2400, 2506, 3001) — stay on the Sunwin database,
/// closed and harmless. No line's stream removes them: a line's stream changes no row it did not bring (the same tests hold it to that).
/// </remarks>
public sealed partial class LineMigrations
{
    /// <summary>What a line's history table is named after: the base stream's, and the stream's name.</summary>
    public const string HistoryTablePrefix = "__EFMigrationsHistory_";

    private readonly Action<IServiceCollection> _register;

    private LineMigrations(string name, Type contextType, string historyTable, Action<IServiceCollection> register)
    {
        Name = name;
        ContextType = contextType;
        HistoryTable = historyTable;
        _register = register;
    }

    /// <summary>The stream's name: a lower-case letter, then up to 40 lower-case letters or digits.</summary>
    public string Name { get; }

    /// <summary>The line's context: the stream's migrations are those of its assembly that name it.</summary>
    public Type ContextType { get; }

    /// <summary>The stream's history table, in the base's schema: <see cref="HistoryTablePrefix"/> and <see cref="Name"/>.</summary>
    public string HistoryTable { get; }

    /// <summary>The line's stream named <paramref name="name"/>, its migrations those of <typeparamref name="TContext"/>.</summary>
    /// <exception cref="ArgumentException">The name is no stream's name, or the context is the base stream's.</exception>
    public static LineMigrations For<TContext>(string name)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!StreamName().IsMatch(name))
        {
            throw new ArgumentException(
                $"'{name}' is no stream's name: a lower-case letter, then up to 40 lower-case letters or digits (its history table is {HistoryTablePrefix}<name>).",
                nameof(name));
        }

        if (typeof(TContext) == typeof(PlatformDbContext))
        {
            throw new ArgumentException($"{nameof(PlatformDbContext)} is the base stream's context, which every database runs first.");
        }

        var historyTable = HistoryTablePrefix + name;
        return new LineMigrations(
            name,
            typeof(TContext),
            historyTable,
            services => services.AddDbContext<TContext>(
                (provider, options) => options.UseNpgsql(
                    provider.GetRequiredService<NpgsqlDataSource>(),
                    npgsql => npgsql.MigrationsHistoryTable(historyTable))));
    }

    /// <summary>
    /// Registers the contexts of <paramref name="lines"/>, each on the platform's pool (the migrator's, whose sessions name the portal) with
    /// its own history table; none when there is none.
    /// </summary>
    /// <exception cref="ArgumentException">Two streams share a name or a context.</exception>
    public static IServiceCollection Register(IServiceCollection services, IReadOnlyList<LineMigrations> lines)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Any(line => line is null))
        {
            throw new ArgumentException("A line's stream is missing.", nameof(lines));
        }

        if (lines.GroupBy(line => line.Name, StringComparer.Ordinal).FirstOrDefault(same => same.Count() > 1) is { } sameName)
        {
            throw new ArgumentException($"Two line streams are named '{sameName.Key}': each has a history table of its own.", nameof(lines));
        }

        if (lines.GroupBy(line => line.ContextType).FirstOrDefault(same => same.Count() > 1) is { } sameContext)
        {
            throw new ArgumentException($"Two line streams share the context {sameContext.Key.Name}.", nameof(lines));
        }

        foreach (var line in lines)
        {
            line._register(services);
        }

        return services;
    }

    public override string ToString() => Name;

    [GeneratedRegex("^[a-z][a-z0-9]{0,40}$", RegexOptions.CultureInvariant)]
    private static partial Regex StreamName();
}
