namespace Games.BanCa.Tests;

/// <summary>A bullet resolves exactly once, and a hit counts only for a bullet whose bet is (being) charged.</summary>
public sealed class BulletBookTests
{
    private static readonly RoomRules Room = Rooms.Of(Rooms.Defaults, RoomKind.Normal);

    [Fact]
    public void A_bullet_is_fired_charged_hit_and_resolved_once()
    {
        var book = new BulletBook();

        Assert.Equal(FireRefusal.None, book.Fire(1_000, 200, 1_000, Room));
        Assert.Equal(1, book.InFlight);
        book.Charged(1_000);
        Assert.Equal(200, book.Hit(1_000));
        Assert.Equal(BulletStage.Hitting, book.StageOf(1_000));
        Assert.Null(book.Hit(1_000));
        book.Resolved(1_000, caught: true);

        Assert.Equal(BulletStage.Caught, book.StageOf(1_000));
        Assert.Equal(0, book.InFlight);
        Assert.Null(book.Hit(1_000));
        Assert.Throws<InvalidOperationException>(() => book.Resolved(1_000, caught: false));
        Assert.Throws<InvalidOperationException>(() => book.Refunded(1_000));
    }

    [Fact]
    public void A_hit_may_come_before_the_charge_and_both_go_in_the_same_batch()
    {
        var book = new BulletBook();
        book.Fire(1_000, 100, 1_000, Room);

        Assert.Equal(100, book.Hit(1_000));
        book.Charged(1_000);
        Assert.Equal(BulletStage.Hitting, book.StageOf(1_000));
        book.Resolved(1_000, caught: false);
        Assert.Equal(BulletStage.Missed, book.StageOf(1_000));
    }

    [Fact]
    public void A_refused_charge_takes_its_hit_with_it()
    {
        var book = new BulletBook();
        book.Fire(1_000, 100, 1_000, Room);
        Assert.Equal(100, book.Hit(1_000));

        book.Refused(1_000);

        Assert.Equal(BulletStage.Refused, book.StageOf(1_000));
        Assert.Equal(0, book.InFlight);
        Assert.Null(book.Hit(1_000));
    }

    [Fact]
    public void Unknown_bullets_never_hit()
    {
        Assert.Null(new BulletBook().Hit(42));
    }

    [Fact]
    public void A_failed_batch_gives_the_bullet_its_chance_back()
    {
        var book = new BulletBook();
        book.Fire(1_000, 100, 1_000, Room);
        book.Charged(1_000);
        book.Hit(1_000);

        book.HitUndone(1_000, charged: true);

        Assert.Equal(BulletStage.Charged, book.StageOf(1_000));
        Assert.Equal(100, book.Hit(1_000));
    }

    [Fact]
    public void Only_charged_bullets_not_hitting_are_refunded()
    {
        var book = new BulletBook();
        book.Fire(1_000, 100, 1_000, Room);
        book.Fire(1_100, 200, 1_100, Room);
        book.Fire(1_200, 500, 1_200, Room);
        book.Charged(1_000);
        book.Charged(1_100);
        book.Hit(1_100);

        Assert.Equal([(1_000L, 100L)], book.Refundable());
        book.Refunded(1_000);
        Assert.Equal(BulletStage.Refunded, book.StageOf(1_000));
        Assert.Equal(2, book.InFlight);
        Assert.Throws<InvalidOperationException>(() => book.Refunded(1_200));
    }

    [Fact]
    public void Fires_a_genuine_client_cannot_send_are_refused()
    {
        var book = new BulletBook();

        Assert.Equal(FireRefusal.BadBet, book.Fire(1, 150, 0, Room));
        Assert.Equal(FireRefusal.None, book.Fire(1, 100, 0, Room));
        Assert.Equal(FireRefusal.Duplicate, book.Fire(1, 100, 1_000, Room));
        Assert.Equal(FireRefusal.TooFast, book.Fire(2, 100, BulletBook.LeastGapMs - 1, Room));
        Assert.Equal(FireRefusal.None, book.Fire(2, 100, BulletBook.LeastGapMs, Room));

        for (var i = 3; i <= BulletBook.MostInFlight; i++)
        {
            Assert.Equal(FireRefusal.None, book.Fire(i, 100, i * 100, Room));
        }

        Assert.Equal(FireRefusal.TooMany, book.Fire(1_000, 100, 100_000, Room));
        book.Charged(3);
        book.Refunded(3);
        Assert.Equal(FireRefusal.None, book.Fire(1_000, 100, 100_000, Room));
    }
}
