using Platform.Core.Ledger;
using Platform.GameHost.Realtime;

namespace Platform.GameHost.Tests;

/// <summary>
/// Where the lobby's pushes go (docs/THIET-KE-P4.md §4.6): a player's balances to each of its lobbies and to no other, the
/// newest of those waiting kept by their positions, one work item at most per lobby, nothing to a lobby that left.
/// </summary>
public sealed class LobbyDirectoryTests
{
    [Fact]
    public void A_players_balances_are_offered_to_each_of_its_lobbies_and_to_no_other()
    {
        var directory = new LobbyDirectory();
        var firstTab = new Listener();
        var secondTab = new Listener();
        var otherPlayer = new Listener();
        using var first = directory.Join(42, firstTab);
        using var second = directory.Join(42, secondTab);
        using var other = directory.Join(44, otherPlayer);

        Assert.Equal(2, directory.Offer(At(42, gold: 600, goldSeq: 2)));

        Assert.Equal([first], firstTab.Queued);
        Assert.Equal([second], secondTab.Queued);
        Assert.Empty(otherPlayer.Queued);
        Assert.Equal(At(42, gold: 600, goldSeq: 2), first.Take());
        Assert.Equal(0, directory.Offer(At(7, gold: 1, goldSeq: 1)));
    }

    [Fact]
    public void Offers_waiting_for_their_turn_queue_one_work_item_and_keep_the_newest_by_position_not_by_arrival()
    {
        var directory = new LobbyDirectory();
        var tab = new Listener();
        using var lobby = directory.Join(42, tab);

        lobby.Offer(At(42, gold: 700, goldSeq: 3));
        lobby.Offer(At(42, gold: 800, goldSeq: 2));
        lobby.Offer(At(42, gold: 700, goldSeq: 3));

        Assert.Single(tab.Queued);
        Assert.Equal(At(42, gold: 700, goldSeq: 3), lobby.Take());
        Assert.Null(lobby.Take());
        // Taken: the next offer queues work again.
        lobby.Offer(At(42, gold: 600, goldSeq: 4));
        Assert.Equal(2, tab.Queued.Count);
    }

    [Fact]
    public void An_offer_its_socket_could_not_queue_waits_and_the_next_offer_queues_work_for_it()
    {
        var directory = new LobbyDirectory();
        var tab = new Listener { Accepts = false };
        using var lobby = directory.Join(42, tab);

        // The socket's queue is full: nothing queued, the balances kept.
        lobby.Offer(At(42, gold: 700, goldSeq: 3));
        Assert.Empty(tab.Queued);
        tab.Accepts = true;
        lobby.Offer(At(42, gold: 800, goldSeq: 2));

        Assert.Single(tab.Queued);
        Assert.Equal(At(42, gold: 700, goldSeq: 3), lobby.Take());
    }

    [Fact]
    public void A_lobby_that_left_is_offered_nothing_more_and_a_player_without_lobbies_is_forgotten()
    {
        var directory = new LobbyDirectory();
        var tab = new Listener();
        var lobby = directory.Join(42, tab);
        using var stays = directory.Join(44, new Listener());

        lobby.Dispose();
        lobby.Dispose();

        Assert.Equal(0, directory.Offer(At(42, gold: 600, goldSeq: 2)));
        Assert.Empty(tab.Queued);
        Assert.Equal([44L], directory.PlayerIds());
        Assert.Equal(1, directory.TickerChanged());
    }

    [Fact]
    public void A_ticker_change_tells_every_lobby()
    {
        var directory = new LobbyDirectory();
        var tabs = new[] { new Listener(), new Listener(), new Listener() };
        using var first = directory.Join(42, tabs[0]);
        using var second = directory.Join(42, tabs[1]);
        using var third = directory.Join(44, tabs[2]);

        Assert.Equal(3, directory.TickerChanged());

        Assert.All(tabs, tab => Assert.Equal(1, tab.Tickers));
    }

    [Fact]
    public void Every_news_publish_tells_a_lobby_once_the_first_through_its_badge_and_the_rest_as_the_event()
    {
        // The news mark lights once and never falls, so from the second item on the badge no longer moves. One telling per item either
        // way, never two: making OfferNewNews tell both turns the socket's "[104, 7] then [104, 7]" into a 104 too many.
        var directory = new LobbyDirectory();
        var tab = new Listener();
        using var lobby = directory.Join(42, tab);

        Assert.Equal(1, directory.NewsPublished());
        Assert.Equal((1, 0, 1L), (tab.Tickers, tab.Publishes, lobby.NewsPublishes));

        Assert.Equal(1, directory.NewsPublished());
        Assert.Equal((1, 1, 2L), (tab.Tickers, tab.Publishes, lobby.NewsPublishes));

        Assert.Equal(1, directory.NewsPublished());
        Assert.Equal((1, 2, 3L), (tab.Tickers, tab.Publishes, lobby.NewsPublishes));
        Assert.True(lobby.Badge.NewNews);
    }

    [Fact]
    public void A_lobby_shows_balances_only_when_none_are_shown_or_they_are_newer()
    {
        using var lobby = new LobbyDirectory().Join(42, new Listener());

        Assert.True(lobby.TryShow(new PlayerBalances(42, Gold: 1_000, GoldSeq: 2, Safe: 0, SafeSeq: 1)));
        // The same again; ahead in main but behind in the safe: neither is newer.
        Assert.False(lobby.TryShow(new PlayerBalances(42, Gold: 1_000, GoldSeq: 2, Safe: 0, SafeSeq: 1)));
        Assert.False(lobby.TryShow(new PlayerBalances(42, Gold: 900, GoldSeq: 3, Safe: 100, SafeSeq: 0)));
        Assert.Equal(new PlayerBalances(42, 1_000, 2, 0, 1), lobby.Shown);
        Assert.True(lobby.TryShow(new PlayerBalances(42, Gold: 900, GoldSeq: 3, Safe: 0, SafeSeq: 1)));
    }

    [Fact]
    public void Balances_of_another_player_are_a_bug_never_shown()
    {
        using var lobby = new LobbyDirectory().Join(42, new Listener());

        Assert.Throws<ArgumentException>(() => lobby.Offer(At(44, gold: 1, goldSeq: 1)));
        Assert.Throws<ArgumentException>(() => lobby.TryShow(At(44, gold: 1, goldSeq: 1)));
    }

    /// <summary>Main at an entry, the safe empty and untouched.</summary>
    private static PlayerBalances At(long playerId, long gold, long goldSeq) => new(playerId, gold, goldSeq, Safe: 0, SafeSeq: 0);

    /// <summary>A socket as the directory sees it: the work it was asked to queue.</summary>
    private sealed class Listener : ILobbyListener
    {
        public List<LobbyMember> Queued { get; } = [];

        public int Tickers { get; private set; }

        /// <summary>The news publishes told, whether or not they changed what the lobby shows.</summary>
        public int Publishes { get; private set; }

        /// <summary>False: a socket whose work queue is full.</summary>
        public bool Accepts { get; set; } = true;

        public bool BalanceOffered(LobbyMember member)
        {
            if (Accepts)
            {
                Queued.Add(member);
            }

            return Accepts;
        }

        public void TickerChanged() => Tickers++;

        public void NewsPublished() => Publishes++;
    }
}
