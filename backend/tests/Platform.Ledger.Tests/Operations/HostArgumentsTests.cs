using Platform.Infrastructure.Hosting;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// What the arguments of a host with one-shot commands ask of it (Platform.Worker; review P5.6, C-10): a first word it
/// does not know is REFUSED — it used to start the whole host, a second worker in the container of the one that serves.
/// </summary>
public sealed class HostArgumentsTests
{
    private static readonly string[] Commands = ["e2e-transfer", "reconcile", "e2e-mark-test-account"];

    [Fact]
    public void No_argument_is_the_host_itself_and_so_are_its_switches()
    {
        Assert.Equal(new HostAsk(HostAskKind.Serve), HostArguments.Of([], Commands));
        Assert.Equal(new HostAsk(HostAskKind.Serve), HostArguments.Of(["--urls", "http://*:8080"], Commands));
        Assert.Equal(new HostAsk(HostAskKind.Serve), HostArguments.Of(["--environment=Development"], Commands));
        // A switch's value is not a command, wherever a command's name stands after it.
        Assert.Equal(new HostAsk(HostAskKind.Serve), HostArguments.Of(["--name", "reconcile"], Commands));
    }

    [Theory]
    [InlineData("e2e-transfer")]
    [InlineData("reconcile")]
    [InlineData("e2e-mark-test-account")]
    public void A_first_word_that_names_a_command_asks_for_it_whatever_follows(string command)
    {
        Assert.Equal(new HostAsk(HostAskKind.Command, command), HostArguments.Of([command], Commands));
        Assert.Equal(new HostAsk(HostAskKind.Command, command), HostArguments.Of([command, "e2e000000501", "more"], Commands));
    }

    [Theory]
    [InlineData("e2e-mark-test-accounts")]   // a command of some later version, as an older worker is asked for it
    [InlineData("E2E-TRANSFER")]
    [InlineData("reconcile ")]
    [InlineData("migrate")]
    [InlineData("")]
    [InlineData("-h")]
    public void A_first_word_that_names_no_command_is_refused_never_taken_for_the_host(string word)
    {
        Assert.Equal(new HostAsk(HostAskKind.UnknownCommand, word), HostArguments.Of([word], Commands));
        Assert.Equal(new HostAsk(HostAskKind.UnknownCommand, word), HostArguments.Of([word, "reconcile"], Commands));
        // And a host with no command at all has none to mistake it for.
        Assert.Equal(new HostAsk(HostAskKind.UnknownCommand, word), HostArguments.Of([word], []));
    }

    /// <summary>The probe is asked as every compose healthcheck asks it: the first argument (deploy/compose.yml passes it alone).</summary>
    [Fact]
    public void The_health_probe_is_asked_for_as_the_first_argument()
    {
        Assert.Equal(new HostAsk(HostAskKind.HealthCheck), HostArguments.Of([HealthProbe.Argument], Commands));
        Assert.Equal(new HostAsk(HostAskKind.HealthCheck), HostArguments.Of([HealthProbe.Argument, "--urls", "x"], Commands));
    }

    /// <summary>
    /// A command's arguments are the command's (review P5.6 round 4, M4-10). <c>--healthcheck</c> anywhere among them
    /// used to turn the command into the health probe: <c>game-switch 100 close --by hung --note --healthcheck</c> exited
    /// 0 — "done", in the runbook — having written nothing.
    /// </summary>
    [Theory]
    [InlineData("game-switch", "100", "close", "--by", "hung", "--note", "--healthcheck")]
    [InlineData("game-switch", "100", "close", "--healthcheck", "--by", "hung")]
    [InlineData("game-status", "100", "--healthcheck")]
    [InlineData("reconcile", "--healthcheck")]
    public void A_commands_own_arguments_are_never_taken_for_the_health_probe(params string[] arguments)
    {
        string[] commands = [.. Commands, "game-switch", "game-status"];

        Assert.Equal(new HostAsk(HostAskKind.Command, arguments[0]), HostArguments.Of(arguments, commands));
        // Nor does it rescue a word that is no command: refused as before, never probed, never served.
        Assert.Equal(new HostAsk(HostAskKind.UnknownCommand, "migrate"), HostArguments.Of(["migrate", HealthProbe.Argument], commands));
    }

    /// <summary>
    /// Among the HOST's switches — not first — it is refused, and nothing is started: never the host (a second worker in
    /// this container, what C-10 closed for an unknown word), and no longer a probe nobody asked for by its place.
    /// </summary>
    [Fact]
    public void The_health_probe_asked_for_among_the_hosts_switches_is_refused_never_served()
    {
        Assert.Equal(new HostAsk(HostAskKind.UnknownCommand, HealthProbe.Argument), HostArguments.Of(["--urls", "x", HealthProbe.Argument], Commands));
        Assert.Equal(
            "'--healthcheck' is the health probe only as the FIRST argument (deploy/compose.yml asks it alone). Nothing was started.",
            HostArguments.Refusal(HealthProbe.Argument, Commands));
    }

    [Fact]
    public void The_refusal_names_the_word_and_the_commands_there_are()
    {
        var said = HostArguments.Refusal("migrate", Commands);

        Assert.Contains("'migrate'", said, StringComparison.Ordinal);
        Assert.Contains("e2e-mark-test-account, e2e-transfer, reconcile", said, StringComparison.Ordinal);
        Assert.NotEqual(0, HostArguments.UnknownCommand);
    }
}
