using Games.RongHo.Ktek;

namespace Games.RongHo.Tests.Ktek;

/// <summary>
/// The MD5 the player checks. 🔴 The bundle splits the key AT <c>keyI</c> — MD53919.js:188 <c>_splitStringByIndex(key, keyI)</c>
/// with :252 <c>[t.slice(0, e), t.slice(e)]</c>, then :191 <c>first + keyR + second</c> — one character earlier than Baccarat
/// Kim Tài's BTMD5v2, which splits at <c>keyI + 1</c>, and nothing like Sicbo's <c>keyR + "|" + key</c>. The pinned hash below
/// was worked out from the client's own rule, outside this code.
/// </summary>
public sealed class RongHoKtekCommitmentTests
{
    private const string Key = "!#$%&()*+,-0123456789;<=>@ABCDEFGHIJK";

    [Fact]
    public void The_result_goes_into_the_key_before_the_character_at_its_index()
    {
        Assert.Equal("!#$%&0-40()*+,-0123456789;<=>@ABCDEFGHIJK", RongHoKtekCommitment.Revealed("0-40", Key, 5));
        Assert.Equal("0-40" + Key, RongHoKtekCommitment.Revealed("0-40", Key, 0));
        Assert.Equal(Key[..36] + "0-40" + Key[36..], RongHoKtekCommitment.Revealed("0-40", Key, 36));
    }

    [Fact]
    public void The_hash_is_the_md5_of_what_the_client_joins()
    {
        var coup = new Coup(new Card(1, Suit.Hearts), new Card(2, Suit.Spades));
        Assert.Equal("0-40", RongHoKtekCommitment.KeyROf(coup));
        Assert.Equal("ddbfc7848680fe23060207e54b0e6b81", RongHoKtekCommitment.Md5Of(coup, Key, 5));
        Assert.Equal("ddbfc7848680fe23060207e54b0e6b81", new RongHoKtekDraw(coup, Key, 5).Md5);
    }

    [Fact]
    public void A_key_is_thirty_seven_characters_of_the_alphabet()
    {
        Assert.Equal(85, RongHoKtekCommitment.KeyAlphabet.Length);
        Assert.Equal(85, RongHoKtekCommitment.KeyAlphabet.Distinct().Count());
        Assert.True(RongHoKtekCommitment.IsKey(Key));
        Assert.False(RongHoKtekCommitment.IsKey(Key[..36]));
        Assert.False(RongHoKtekCommitment.IsKey(Key[..36] + " "));
        Assert.False(RongHoKtekCommitment.IsKey(null));
        Assert.Throws<ArgumentException>(() => RongHoKtekCommitment.Revealed("0-40", Key[..36], 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoKtekCommitment.Revealed("0-40", Key, 37));
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoKtekCommitment.Revealed("0-40", Key, -1));
    }

    /// <summary>The draw asks for the coup, then the 37 characters, then where the result goes — in that order.</summary>
    [Fact]
    public void A_round_is_drawn_coup_then_key_then_index()
    {
        int[] script = [0, .. Enumerable.Repeat(0, RongHoKtekCommitment.KeyLength), 3];
        var draw = RongHoKtekDraw.Draw(new Scripted(script));
        Assert.Equal(RongHoKtekShoe.DealAt(0), draw.Coup);
        Assert.Equal(new string(RongHoKtekCommitment.KeyAlphabet[0], RongHoKtekCommitment.KeyLength), draw.Key);
        Assert.Equal(3, draw.KeyIndex);
        Assert.Equal(RongHoKtekCommitment.Md5Of(draw.Coup, draw.Key, 3), draw.Md5);
    }

    /// <summary>A forced result keeps the key and its index, so the reveal still parses — and the hash no longer matches, by design.</summary>
    [Fact]
    public void A_forced_result_keeps_the_key_and_breaks_the_hash()
    {
        var drawn = new RongHoKtekDraw(new Coup(new Card(1, Suit.Hearts), new Card(2, Suit.Spades)), Key, 5);
        var forced = drawn.With(new Coup(new Card(13, Suit.Spades), new Card(3, Suit.Clubs)));
        Assert.Equal(drawn.Key, forced.Key);
        Assert.Equal(drawn.KeyIndex, forced.KeyIndex);
        Assert.NotEqual(drawn.Md5, forced.Md5);
    }
}
