using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Ledger;
using Platform.GameHost.Games.LoDe.SieuToc;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Tests.LoDe;

/// <summary>
/// An order's sale when its outcome is not known (LoDeSieuTocRest.SellAsync; CLAUDE.md rule 10): it is asked again under the
/// SAME order — its request id is the ledger key that finds what an earlier attempt applied — never under a new one, and an
/// outcome still unknown at the end of the budget is said to be unknown, not taken for a refusal. A refusal is the store's
/// answer and ends the asking; so does a fault that is no "not known". The attempts here are scripted: the store's own
/// answer to a request id sent twice is its tests' (LoDeDrawStoreTests).
/// </summary>
public sealed class LoDeSieuTocSaleTests
{
    private static readonly LoDeTicketOrder Order = new(Guid.NewGuid(), 303, 41, 7, 70, 1, ["79"], 1_000, 27_000);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_outcome_not_known_is_asked_again_under_the_same_order_until_it_is()
    {
        var asked = new List<LoDeTicketOrder>();
        var attempts = 0;
        Task<LoDeSale> Attempt(LoDeTicketOrder order, CancellationToken _)
        {
            asked.Add(order);
            return ++attempts switch
            {
                1 => throw new LedgerOutcomeUnknownException(IdempotencyKey.From("ld:bet:x"), new TimeoutException()),
                2 => throw new LedgerUnavailableException(IdempotencyKey.From("ld:bet:x"), new TimeoutException()),
                _ => Task.FromResult(LoDeSale.Sold(9, 27_000, null)),
            };
        }

        var sale = await LoDeSieuTocRest.SellAsync(Attempt, Order, TimeSpan.FromSeconds(10), TimeProvider.System, NullLogger.Instance);

        Assert.True(sale is { IsSold: true, TicketId: 9 });
        Assert.Equal(3, attempts);
        Assert.Equal(3, asked.Count);
        Assert.All(asked, order => Assert.Equal(Order, order));
    }

    [Fact]
    public async Task A_refusal_ends_the_asking_and_is_answered()
    {
        var attempts = 0;
        var sale = await LoDeSieuTocRest.SellAsync(
            (_, _) =>
            {
                attempts++;
                return Task.FromResult(LoDeSale.Refused(LoDeSaleRefusal.InsufficientFunds));
            },
            Order,
            TimeSpan.FromSeconds(10),
            TimeProvider.System,
            NullLogger.Instance);

        Assert.Equal(LoDeSaleRefusal.InsufficientFunds, sale?.Refusal);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task An_outcome_still_unknown_when_the_budget_is_out_is_said_to_be_unknown()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var attempts = 0;
        var selling = LoDeSieuTocRest.SellAsync(
            (order, _) =>
            {
                attempts++;
                Assert.Equal(Order, order);
                throw new LedgerOutcomeUnknownException(IdempotencyKey.From("ld:bet:x"), new TimeoutException());
            },
            Order,
            TimeSpan.FromSeconds(1),
            time,
            NullLogger.Instance);

        while (!selling.IsCompleted)
        {
            time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(10, Ct);
        }

        Assert.Null(await selling);
        Assert.True(attempts >= 2, $"asked {attempts} time(s)");
    }

    [Fact]
    public async Task Once_the_budget_is_out_one_last_attempt_is_made_on_its_own_and_its_answer_stands()
    {
        // The database is back just after the budget: the last attempt — not on the spent token — finds the ticket sold.
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var tokens = new List<CancellationToken>();
        var selling = LoDeSieuTocRest.SellAsync(
            (_, token) =>
            {
                tokens.Add(token);
                return token.IsCancellationRequested || token.CanBeCanceled
                    ? throw new LedgerUnavailableException(IdempotencyKey.From("ld:bet:x"), new TimeoutException())
                    : Task.FromResult(LoDeSale.Sold(9, 27_000, null));
            },
            Order,
            TimeSpan.FromSeconds(1),
            time,
            NullLogger.Instance);

        while (!selling.IsCompleted)
        {
            time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(10, Ct);
        }

        Assert.True((await selling) is { IsSold: true, TicketId: 9 });
        Assert.False(tokens[^1].CanBeCanceled);
        Assert.Single(tokens, token => !token.CanBeCanceled);
    }

    [Fact]
    public async Task A_fault_the_ledger_names_no_outcome_for_is_not_asked_again_and_is_answered_not_known()
    {
        // Answered "try again", a player whose ticket may stand would buy a second one: it is "not known", never "not sold".
        var attempts = 0;
        var sale = await LoDeSieuTocRest.SellAsync(
            (_, _) =>
            {
                attempts++;
                throw new IdempotencyConflictException(IdempotencyKey.From("ld:bet:x"), 5);
            },
            Order,
            TimeSpan.FromSeconds(10),
            TimeProvider.System,
            NullLogger.Instance);

        Assert.Null(sale);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task After_an_outcome_not_known_a_fault_of_another_kind_is_answered_not_known_never_not_sold()
    {
        // Attempt 1's COMMIT went unanswered (it may have applied); attempt 2 meets a fault that says nothing (review of step 3, LOW 1).
        var attempts = 0;
        var sale = await LoDeSieuTocRest.SellAsync(
            (_, _) =>
            {
                if (++attempts == 1)
                {
                    throw new LedgerOutcomeUnknownException(IdempotencyKey.From("ld:bet:x"), new TimeoutException());
                }

                throw new ObjectDisposedException("NpgsqlDataSource");
            },
            Order,
            TimeSpan.FromSeconds(10),
            TimeProvider.System,
            NullLogger.Instance);

        Assert.Null(sale);
        Assert.Equal(2, attempts);
    }

    [Theory]
    [InlineData(980_000, "98")]
    [InlineData(29_000, "2.9")]
    [InlineData(98_000, "9.8")]
    [InlineData(43_000, "4.3")]
    [InlineData(9_500_000, "950")]
    [InlineData(17_000_000, "1700")]
    [InlineData(12_345, "1.2345")]
    [InlineData(10_500, "1.05")]
    public void A_rate_in_ten_thousandths_is_written_as_the_decimal_it_is(long rateBp, string written)
    {
        Assert.Equal(written, LoDeRateConverter.TextOf(rateBp));
    }
}
