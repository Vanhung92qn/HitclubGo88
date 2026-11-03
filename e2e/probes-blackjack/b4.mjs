// B4 (docs/HOP-DONG-BLACKJACK.md §5, Q6): the dealer shows a ten and has a blackjack: no 1003, a 1012 from the betting phase. The client deals the two cards of every entry itself, up card then
// back, and turns the hole card (BFS:338-352); each seat loses or ties by its entry; the wallet takes m once; the time it takes is what backend BlackjackClock.Results says with dealtInTheEnd.
// The same frame carries a blackjack of the player: a tie, its stake back. The next 1000 works.
import { card } from '../stub/blackjack-world.mjs';
import { moneySet, namesOf, sleep, waitForRest } from './lib.mjs';

const OTHER = { uid: 'b2', dn: 'banchoi02' };
const results = (dealer, lastMoveCards, entries) => {       // backend BlackjackClock.Results
  const deal = 1.6 + 0.5 + 0.18 * (2 * entries - 1) + 0.9;
  return (1 + deal + lastMoveCards + Math.max(dealer - 1, 0) + 1 + 5.5 + 1) * 1000;
};

export default {
  id: 'B4',
  title: 'a ten up and a dealer blackjack: 1012 from the betting phase, the client deals by itself',
  async run(s) {
    const world = s.world;
    const table = world.table;
    const b = table.stake;
    world.join(OTHER);
    const { page, player } = await s.playerAtTable();
    const me = player.uid;

    world.openBetting();
    await s.waitTable(page, (t) => t.game === 'BETTING');
    await s.press(page, 'bet', 1001);
    await s.waitTable(page, (t, x) => t.me.bet === x, b);
    world.placeBet(OTHER.uid, 2_000);
    await sleep(300);

    const up = card(10, 3);
    const hole = card(1, 3);
    table.seat(me).hand = { cs: [card(1), card(13)], bH: b, iSt: false };
    table.seat(OTHER.uid).hand = { cs: [card(9), card(7)], bH: 2_000, iSt: false };
    const seq = await s.seq(page);
    const at = Date.now();
    const frame = world.finish({ dealer: [up, hole], results: { [me]: { returned: b, net: 0 }, [OTHER.uid]: { returned: 0 } } });
    s.check('the frame goes with no 1003 before it, the dealer first', frame[1].ps[0].hand.cs.length === 2 && frame[1].ps.length === 3);
    const dealing = await s.call(page, 'AloneBlackjackFullScreenGameView.startDealingCards', seq, (c) => c.finishing === true, 2_000);
    s.check('from BETTING the client deals by itself', Boolean(dealing), { dealing });
    await sleep(2_000);
    await s.shot(page, 'dealing');
    await s.waitTable(page, (t) => t.dealer.length === 2 && t.dealer[1] !== -1, undefined, 12_000);
    let t = await s.table(page);
    s.check('the up card, then the hole card turned', JSON.stringify(t.dealer) === JSON.stringify([up, hole]), { dealer: t.dealer });
    s.check('each seat holds the cards of its entry', JSON.stringify(t.me.cards) === JSON.stringify([card(1), card(13)]) && JSON.stringify(t.players.find((p) => p.uid === OTHER.uid).cards) === JSON.stringify([card(9), card(7)]), { me: t.me.cards });
    s.check('no checking phase, no offer', !t.buttons.surrender && !t.buttons.insurance && !t.buttons.evenMoney && !t.checkingBar, { buttons: t.buttons, bar: t.checkingBar });
    await s.shot(page, 'turned');

    const rested = await waitForRest(s, page, seq);
    const took = rested.at - at;
    s.measure('1012 from betting → the table clean (ms)', took);
    const clock = results(2, 0, 3);
    s.measure('backend BlackjackClock.Results(2, 0, 3) (ms)', clock);
    s.check('the server waits at least as long as the client takes', took <= clock, { took, clock });

    const calls = await s.calls(page, seq);
    s.check('the wallet is set once, to m', JSON.stringify(moneySet(calls, me)) === JSON.stringify([table.seat(me).gold]), { set: moneySet(calls, me), m: table.seat(me).gold });
    s.check('a tie is no loss', !namesOf(calls, 'payChipsForDealer').some((c) => c.uid === me), { toDealer: namesOf(calls, 'payChipsForDealer') });
    s.check('the other seat lost', namesOf(calls, 'payChipsForDealer').some((c) => c.uid === OTHER.uid));

    world.openBetting();
    await s.waitTable(page, (t) => t.game === 'BETTING');
    t = await s.table(page);
    s.check('the next round opens as any', t.dealer.length === 0 && t.me.cards.length === 0 && t.me.bet === 0, { dealer: t.dealer, me: t.me });
    const next = await s.press(page, 'bet', 1001);
    s.check('and its bet goes', Boolean(next));
  },
};
