using static Games.Baccarat.Tests.Deals;

namespace Games.Baccarat.Tests;

/// <summary>The coup drawn at the open, and the commitment a player checks with the client's own formula.</summary>
public sealed class RoundDrawTests
{
    private const string Key = "b%S;94wj1w@CjUAxp]V8IGl3av[!SD-&ERhte";

    [Fact]
    public void The_result_is_written_into_the_key_after_its_character_at_keyI()
    {
        // The client: _splitStringByIndex(key, keyI + 1) gives [key.slice(0, keyI + 1), key.slice(keyI + 1)], and the
        // string checked is first + keyR + second (BTMD5v2.ts:238-258, MD53971.ts:111-126).
        Assert.Equal("b%S" + "1,2-3,4" + ";94wj1w@CjUAxp]V8IGl3av[!SD-&ERhte", Commitment.Revealed("1,2-3,4", Key, 2));
        Assert.Equal("b" + "R" + Key[1..], Commitment.Revealed("R", Key, 0));
        Assert.Equal(Key + "R", Commitment.Revealed("R", Key, Commitment.KeyLength - 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Commitment.Revealed("R", Key, Commitment.KeyLength));
        Assert.Throws<ArgumentOutOfRangeException>(() => Commitment.Revealed("R", Key, -1));
    }

    [Fact]
    public void KeyR_is_the_card_numbers_of_each_hand_player_first()
    {
        var coup = new Coup([C(1), C(13, Suit.Club), C(5, Suit.Spade)], [C(11, Suit.Diamond), C(12), C(1, Suit.Spade)]);
        Assert.Equal("0,38,43-23,11,39", Commitment.KeyROf(coup));
        Assert.Equal("8,25-2,3", Commitment.KeyROf(new Coup([C(9), C(13, Suit.Diamond)], [C(3), C(4)])));
    }

    [Fact]
    public void The_md5_is_of_the_revealed_string_lowercase_hex()
    {
        var coup = new Coup([C(9), C(13, Suit.Diamond)], [C(3), C(4)]);
        // md5("b%S;94wj1w@CjUAxp]V8IGl3av[!SD-&ERhte" with "8,25-2,3" after index 4), computed outside .NET.
        Assert.Equal(Md5Elsewhere, Commitment.Md5Of(coup, Key, 4));
        Assert.Equal(Md5Elsewhere, new RoundDraw(coup, Key, 4).Md5);
    }

    // python -c "import hashlib;k='b%S;94wj1w@CjUAxp]V8IGl3av[!SD-&ERhte';print(hashlib.md5((k[:5]+'8,25-2,3'+k[5:]).encode()).hexdigest())"
    private const string Md5Elsewhere = "af62fc71579f659168d21b19f27d372d";

    [Fact]
    public void A_draw_takes_the_coup_then_the_key_then_where_the_result_goes()
    {
        // Player 9♥ K♦ (natural), Banker 3♥ 4♥: four cards off the shoe; then 37 key characters, each the first of the
        // alphabet; then the index 5.
        var cards = DrawsFor(C(9), C(3), C(13, Suit.Diamond), C(4));
        var draws = cards.Concat(Enumerable.Repeat(0, Commitment.KeyLength)).Append(5).ToArray();
        var source = new ScriptedSource(draws);
        var draw = RoundDraw.Draw(source, Deals.Decks);

        Assert.Equal(new Coup([C(9), C(13, Suit.Diamond)], [C(3), C(4)]), draw.Coup);
        Assert.Equal(new string('!', Commitment.KeyLength), draw.Key);
        Assert.Equal(5, draw.KeyIndex);
        Assert.Equal(0, source.Remaining);
    }

    [Fact]
    public void Cryptographic_draws_are_well_formed()
    {
        var random = new CryptoRandomSource();
        for (var i = 0; i < 500; i++)
        {
            var draw = RoundDraw.Draw(random, Deals.Decks);
            Assert.True(Commitment.IsKey(draw.Key));
            Assert.InRange(draw.KeyIndex, 0, Commitment.KeyLength - 1);
            Assert.Matches("^[0-9a-f]{32}$", draw.Md5);
        }
    }

    [Fact]
    public void A_bad_key_or_index_cannot_exist()
    {
        var coup = new Coup([C(9), C(13)], [C(3), C(4)]);
        Assert.Throws<ArgumentException>(() => new RoundDraw(coup, "short", 0));
        Assert.Throws<ArgumentException>(() => new RoundDraw(coup, new string('|', Commitment.KeyLength), 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundDraw(coup, Key, Commitment.KeyLength));
    }
}
