using System.Net.Sockets;
using Npgsql;
using Platform.Infrastructure.Persistence;

namespace Platform.GameHost.Tests;

/// <summary>
/// Which database failures a LogIn and an admission wait out (SocketSession, RealtimeEndpoints): the real exceptions
/// Npgsql raises, classified by the rule the gateway relies on. Untested, it could have shrunk to "a timeout" and every
/// restart of the database would have closed the sockets with 1011 (review round 4).
/// </summary>
public sealed class DatabaseErrorsTests
{
    public static TheoryData<string, bool> Failures => new()
    {
        { "timeout", true },
        { "connection refused", true },
        { "stream ended", true },
        { PostgresErrorCodes.CannotConnectNow, true },        // 57P03: starting up
        { PostgresErrorCodes.AdminShutdown, true },           // 57P01
        { PostgresErrorCodes.TooManyConnections, true },      // 53300
        { PostgresErrorCodes.QueryCanceled, true },           // 57014: statement_timeout
        { PostgresErrorCodes.UndefinedTable, false },         // 42P01: a migration missing
        { PostgresErrorCodes.InvalidPassword, false },        // 28P01: a password rotated
        { PostgresErrorCodes.InvalidCatalogName, false },     // 3D000: no such database
        { PostgresErrorCodes.InsufficientPrivilege, false },  // 42501
        { "bug", false },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public void Only_failures_that_pass_by_themselves_are_transient(string failure, bool transient) =>
        Assert.Equal(transient, DatabaseErrors.IsTransient(Raise(failure)));

    [Fact]
    public void A_failure_is_described_in_one_line_by_its_sqlstate_or_what_it_wraps()
    {
        Assert.Equal("57P03 the database system is starting up", DatabaseErrors.Describe(Raise(PostgresErrorCodes.CannotConnectNow)));
        Assert.Contains("(SocketException: ", DatabaseErrors.Describe(Raise("connection refused")), StringComparison.Ordinal);
    }

    private static Exception Raise(string failure) => failure switch
    {
        "timeout" => new TimeoutException("The operation has timed out."),
        "connection refused" => new NpgsqlException("Failed to connect to 10.0.0.2:5432", new SocketException((int)SocketError.ConnectionRefused)),
        "stream ended" => new NpgsqlException("Exception while reading from stream", new EndOfStreamException()),
        "bug" => new InvalidOperationException("Player 42 lacks a ledger account."),
        PostgresErrorCodes.CannotConnectNow => new PostgresException("the database system is starting up", "FATAL", "FATAL", failure),
        _ => new PostgresException("failed", "ERROR", "ERROR", failure),
    };
}
