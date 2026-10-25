using Platform.Core.Ledger;

namespace Platform.Core.Tests.Ledger;

/// <summary>Pure contract rules of the ledger types (no database). Found by adversarial review.</summary>
public sealed class LedgerContractTests
{
    [Theory]
    [InlineData("abcdefgh\n")]
    [InlineData("abcdefgh\r")]
    [InlineData("abcdefg")]
    [InlineData("abc defgh")]
    public void Idempotency_key_rejects_what_the_database_check_rejects(string key) =>
        Assert.Throws<ArgumentException>(() => IdempotencyKey.From(key));

    [Fact]
    public void Idempotency_key_accepts_the_full_allowed_range()
    {
        Assert.Equal("issue:a.b_c-d", IdempotencyKey.From("issue:a.b_c-d").Value);
        Assert.Equal(200, IdempotencyKey.From(new string('k', 200)).Value.Length);
        Assert.Throws<ArgumentException>(() => IdempotencyKey.From(new string('k', 201)));
    }

    /// <summary>A lone surrogate would silently become U+FFFD: two different intents, one hash.</summary>
    [Fact]
    public void Intent_hash_refuses_text_that_cannot_be_encoded_exactly()
    {
        Assert.ThrowsAny<ArgumentException>(() => IntentHash.OfComputed(TransactionKind.Settle, null, "round 42 \uD800"));
        Assert.ThrowsAny<ArgumentException>(() => IntentHash.OfComputed(TransactionKind.Settle, null, "round 42 \uDC00"));
    }

    [Fact]
    public void Validated_postings_cannot_be_changed_afterwards()
    {
        var command = LedgerCommand.Create(
            IdempotencyKey.From("transfer:contract:0001"),
            TransactionKind.Transfer,
            [new Posting(new AccountId(1), -5), new Posting(new AccountId(2), 5)]);

        Assert.Throws<NotSupportedException>(() => ((IList<Posting>)command.Postings)[0] = default);
    }

    [Fact]
    public void Postings_are_netted_per_account_and_sorted_before_hashing()
    {
        var a = new AccountId(7);
        var b = new AccountId(3);
        var split = LedgerCommand.Create(IdempotencyKey.From("transfer:contract:0002"), TransactionKind.Transfer,
            [new Posting(a, -2), new Posting(b, 5), new Posting(a, -3)]);
        var whole = LedgerCommand.Create(IdempotencyKey.From("transfer:contract:0002"), TransactionKind.Transfer,
            [new Posting(b, 5), new Posting(a, -5)]);

        Assert.Equal(new[] { new Posting(b, 5), new Posting(a, -5) }, split.Postings);
        Assert.Equal(IntentHash.Of(whole), IntentHash.Of(split));
    }

    [Fact]
    public void Unbalanced_or_single_account_postings_cannot_be_built()
    {
        var key = IdempotencyKey.From("transfer:contract:0003");
        Assert.Throws<ArgumentException>(() => LedgerCommand.Create(key, TransactionKind.Transfer,
            [new Posting(new AccountId(1), -5), new Posting(new AccountId(2), 4)]));
        Assert.Throws<ArgumentException>(() => LedgerCommand.Create(key, TransactionKind.Transfer,
            [new Posting(new AccountId(1), -5), new Posting(new AccountId(1), 5)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => LedgerCommand.Create(key, TransactionKind.Transfer,
            [new Posting(new AccountId(1), -MoneyLimits.MaxAbsoluteAmount - 1), new Posting(new AccountId(2), MoneyLimits.MaxAbsoluteAmount + 1)]));
    }
}
