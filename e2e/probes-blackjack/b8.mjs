// B8 (docs/HOP-DONG-BLACKJACK.md §5, THIET-KE §6): the result phase. From the 1012 the client takes s = 1 + the last move + the dealer's cards − 1 + 1, then 5,5 s, then cleans up and sets
// PREPARING_TO_START. A 1000 after that opens a round as any. 🔴 A 1000 before that is overwritten at the clean-up: the bet is refused as "not begun". The server's wait
// (backend BlackjackClock.Results) must be at least what the client takes, for the longest last moves.
import { card } from '../stub/blackjack-world.mjs';
import { sleep, waitForRest } from './lib.mjs';

const OTHER = { uid: 'b2', dn: 'banchoi02' };
const results = (dealerCards, lastMoveCards) => (1 + lastMoveCards + Math.max(dealerCards - 1, 0) + 1 + 5.5 + 1) * 1000;   // backend BlackjackClock.Results

async function toEnd(s, page, me) {
  const world = s.world;
  world.openBetting();
  await s.waitTable(page, (t) => t.game === 'BETTING');
  await s.press(page, 'bet', 1001);
  await s.waitTable(page, (t, x) => t.me.bet === x, world.table.stake);
  world.placeBet(OTHER.uid, 2_000);
  const seq = await s.seq(page);
  world.deal({ up: card(9, 1), hands: { [me]: [card(2), card(3)], [OTHER.uid]: [card(5), card(9)] } });
  await s.call(page, 'AloneBlackjackFullScreenGameView.finishPhatBaiBlackjack', seq);
  await sleep(600);
  world.nextTurn(me);
  await s.waitTable(page, (t) => t.buttons.hit);
  await sleep(500);
}

export default {
  id: 'B8',
  title: 'the result phase: the client\'s time against the server\'s; a 1000 in time opens a round, a 1000 too early does not',
  async run(s) {
    const world = s.world;
    const table = world.table;
    const b = table.stake;
    world.join(OTHER);
    const { page, player } = await s.playerAtTable();
    const me = player.uid;
    const seat = table.seat(me);

    // A long end: the last move with a card to deal (a stand with 2 cards, nothing new), a dealer with 5 cards.
    await toEnd(s, page, me);
    let seq = await s.seq(page);
    const dealer = [card(9, 1), card(2, 1), card(2, 2), card(2, 3), card(3, 3)];
    let at = Date.now();
    world.finish({ dealer, results: { [me]: { returned: 2 * b }, [OTHER.uid]: { returned: 0 } }, last: me, lastState: 3 });
    let rested = await waitForRest(s, page, seq);
    s.measure('1012, 5 dealer cards, a stand → the table clean (ms)', rested.at - at);
    s.measure('backend BlackjackClock.Results(5, 0, null) (ms)', results(5, 0));
    s.check('the server waits at least as long as the client takes (5 dealer cards)', rested.at - at <= results(5, 0), { took: rested.at - at, clock: results(5, 0) });

    // In time: a round as any.
    world.openBetting();
    await s.waitTable(page, (t) => t.game === 'BETTING');
    await s.press(page, 'bet', 1001);
    s.check('a 1000 after the clean-up opens a round', await s.waitTable(page, (t, x) => t.me.bet === x, b, 3_000));
    await s.waitTable(page, (t) => t.buttons.rebet === false, undefined, 1_000);
    world.placeBet(OTHER.uid, 2_000);

    // The last move with a card: a hit that ends the turn (one card, what the clock calls lastMoveCards).
    seq = await s.seq(page);
    world.deal({ up: card(9, 1), hands: { [me]: [card(2), card(3)], [OTHER.uid]: [card(5), card(9)] } });
    await s.call(page, 'AloneBlackjackFullScreenGameView.finishPhatBaiBlackjack', seq);
    await sleep(600);
    world.nextTurn(me);
    await s.waitTable(page, (t) => t.buttons.hit);
    await sleep(500);
    seq = await s.seq(page);
    seat.hand = { cs: [card(2), card(3), card(13, 1), card(13, 2)], bH: b, iSt: true };
    at = Date.now();
    world.finish({ dealer: [card(9, 1), card(10, 1)], results: { [me]: { returned: 0 }, [OTHER.uid]: { returned: 0 } }, last: me, lastState: 2 });
    rested = await waitForRest(s, page, seq);
    s.measure('1012, bust with fP two new cards → the table clean (ms)', rested.at - at);
    s.check('the server waits at least as long as the client takes (a last move of 2 cards)', rested.at - at <= results(2, 2), { took: rested.at - at, clock: results(2, 2) });

    // 🔴 Too early: the clean-up overwrites BETTING.
    await toEnd(s, page, me);
    seq = await s.seq(page);
    world.finish({ dealer: [card(9, 1), card(10, 1)], results: { [me]: { returned: 2 * b }, [OTHER.uid]: { returned: 0 } }, last: me, lastState: 3 });
    await sleep(3_000);
    world.openBetting();
    await s.waitTable(page, (t) => t.game === 'BETTING', undefined, 2_000);
    await waitForRest(s, page, seq);
    const t = await s.table(page);
    s.check('a 1000 before the clean-up: PREPARING overwrites BETTING', t.game === 'PREPARING', { game: t.game });
    const from = world.front.wire.length;
    await s.tap(page, 'bet');
    await sleep(800);
    const shown = (await s.calls(page, seq)).filter((c) => c.fn === 'NotiView.showMessage').map((c) => c.text);
    s.check('and the bet is refused on the page: this is why the server waits', shown.includes('Ván chơi chưa bắt đầu!') && !world.front.wire.slice(from).some((w) => w.direction === 'in' && w.frame?.[3]?.cmd === 1001), { shown });
    await s.shot(page, 'too-early');
  },
};
