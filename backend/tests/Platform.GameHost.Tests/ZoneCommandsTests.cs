using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>
/// The table of zone requests refuses, when the host starts, a declaration the gateway could not honour
/// (docs/THIET-KE-P4.md §4.2; review P4.6 round 4).
/// </summary>
public sealed class ZoneCommandsTests
{
    [Fact]
    public void A_request_declared_twice_is_refused()
    {
        var error = Assert.Throws<ArgumentException>(() => new ZoneCommands([Action(QueueClass.Ordered, null), Action(QueueClass.Foldable, null)]));

        Assert.StartsWith("Zone request Simms/testPlugin/cmd 9001 is declared twice.", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_ordered_request_with_a_budget_is_refused_when_its_handler_does_not_answer_what_it_refuses()
    {
        // Over a budget a request is dropped unanswered — what an Ordered one must never be.
        var bets = new RequestBudget("bets", 10, TimeSpan.FromSeconds(1));

        var error = Assert.Throws<ArgumentException>(() => new ZoneCommands([Action(QueueClass.Ordered, bets)]));

        Assert.StartsWith("Zone request Simms/testPlugin/cmd 9001 is Ordered and has a budget", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_ordered_request_with_a_budget_is_accepted_when_its_handler_answers_what_it_refuses()
    {
        // A bet over its budget is answered "too fast" (docs/THIET-KE-P5.md §4.10): an answer, not a drop and not a close.
        var bets = new RequestBudget("bets", 10, TimeSpan.FromSeconds(1));

        var table = new ZoneCommands([new ZoneCommand("Simms", "testPlugin", 9001, QueueClass.Ordered, bets, RequiresLogin: true, new AnswersRefusals())]);

        Assert.Equal(1, table.Count);
    }

    [Theory]
    [InlineData(nameof(QueueClass.Ordered), false)]
    [InlineData(nameof(QueueClass.Foldable), true)]
    [InlineData(nameof(QueueClass.Droppable), true)]
    public void A_budget_where_its_drop_is_allowed_and_an_ordered_request_without_one_are_accepted(string queue, bool budgeted)
    {
        var budget = budgeted ? new RequestBudget("polls", 10, TimeSpan.FromSeconds(1)) : null;

        var table = new ZoneCommands([Action(Enum.Parse<QueueClass>(queue), budget)]);

        Assert.Equal(1, table.Count);
    }

    [Fact]
    public void A_budget_per_player_is_refused_on_a_request_that_needs_no_login()
    {
        // Review P5.6, N-1: a budget counted per player has nobody to count for on a zone not logged in.
        var chat = new RequestBudget("chat", 2, TimeSpan.FromSeconds(3), PerPlayer: true);

        var error = Assert.Throws<ArgumentException>(
            () => new ZoneCommands([new ZoneCommand("Simms", "testPlugin", 9001, QueueClass.Droppable, chat, RequiresLogin: false, new NoAnswer())]));

        Assert.StartsWith("Zone request Simms/testPlugin/cmd 9001 has a budget per player and does not require a login", error.Message, StringComparison.Ordinal);
        Assert.Equal(1, new ZoneCommands([Action(QueueClass.Droppable, chat)]).Count);
    }

    private static ZoneCommand Action(QueueClass queue, RequestBudget? budget) =>
        new("Simms", "testPlugin", 9001, queue, budget, RequiresLogin: true, new NoAnswer());

    private sealed class NoAnswer : IZoneCommandHandler
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) => Task.FromResult<Closing?>(null);
    }

    private sealed class AnswersRefusals : IZoneCommandHandler, IZoneCommandRefusal
    {
        public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) => Task.FromResult<Closing?>(null);

        public Closing? Refuse(ZoneRequest request, Unserved why) => null;
    }
}
