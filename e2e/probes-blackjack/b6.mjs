// B6 (docs/HOP-DONG-BLACKJACK.md §6, Q5): Chịu thua in the checking phase. A tap sends 1007; its answer makes the chips go to the dealer, mX come back, the wallet m; the cards go gray and vanish; the
// other seat plays on; the 1012 has no entry for the seat and does nothing to it: no second loss, no second wallet.
import { card } from '../stub/blackjack-world.mjs';
import { moneySet, namesOf, sleep, waitForRest } from './lib.mjs';

const OTHER = { uid: 'b2', dn: 'banchoi02' };

export default {
  id: 'B6',
  title: 'surrender: half back, gray cards gone, the other plays on, the 1012 leaves the seat alone',
  async run(s) {
    const world = s.world;
    const table = world.table;
    const b = table.stake;
    world.join(OTHER);
    const { page, player } = await s.playerAtTable();
    const me = player.uid;
    const seat = table.seat(me);

    world.openBetting();
    await s.waitTable(page, (t) => t.game === 'BETTING');
    await s.press(page, 'bet', 1001);
    await s.waitTable(page, (t, x) => t.me.bet === x, b);
    world.placeBet(OTHER.uid, 2_000);
    let seq = await s.seq(page);
    world.deal({ up: card(10, 1), hands: { [me]: [card(10), card(6)], [OTHER.uid]: [card(5), card(9)] } });
    await s.call(page, 'AloneBlackjackFullScreenGameView.finishPhatBaiBlackjack', seq);
    await sleep(500);
    let t = await s.table(page);
    s.check('16 against a ten: Chịu thua', t.buttons.surrender && !t.buttons.insurance, { buttons: t.buttons });

    seq = await s.seq(page);
    const up = await s.press(page, 'surrender', 1007);
    s.check('a tap sends 1007 {}', Boolean(up));
    const back = Math.floor(b / 2);
    seat.gold += back;
    seat.exit = true;
    const at = Date.now();
    world.toTable([5, { cmd: 1007, uid: me, pS: 8, mX: back, dpa: back - b, pr: -1, m: seat.gold }]);
    await s.call(page, 'AloneBlackjackFullScreenGameView.previousTurn', seq, (c) => c.pS === 8);
    await sleep(500);
    await s.shot(page, 'surrendered');
    const calls = await s.calls(page, seq);
    s.check('the chips go to the dealer once', namesOf(calls, 'payChipsForDealer').filter((c) => c.uid === me).length === 1, { toDealer: namesOf(calls, 'payChipsForDealer') });
    await s.call(page, 'AloneBlackjackFullScreenGameView.showMoneyFxForPlayer', seq, (c) => c.uid === me, 6_000);
    const after = await s.calls(page, seq);
    s.check('mX comes back, the net dpa is shown', namesOf(after, 'payChipsForPlayer').some((c) => c.uid === me && c.amount === back) && namesOf(after, 'showMoneyFxForPlayer').some((c) => c.uid === me && c.amount === back - b), { toPlayer: namesOf(after, 'payChipsForPlayer'), fx: namesOf(after, 'showMoneyFxForPlayer') });
    s.check('the wallet is m', (await s.table(page)).me.money === seat.gold, { money: (await s.table(page)).me.money, m: seat.gold });

    // The other seat's turn; the client removes the seat's cards by itself.
    await sleep(Math.max(0, 7_000 - (Date.now() - at)));
    world.nextTurn(OTHER.uid);
    await sleep(800);
    t = await s.table(page);
    s.check('its turn is not offered', !t.buttons.hit && !t.buttons.stand, { buttons: t.buttons });
    const gone = await s.waitTable(page, (t) => t.me.cards.length === 0, undefined, 6_000);
    s.check('the gray cards go by themselves', gone, { cards: (await s.table(page)).me.cards });
    s.measure('1007 → its cards gone (ms)', Date.now() - at);
    await s.shot(page, 'others-play-on');

    seq = await s.seq(page);
    world.finish({ dealer: [card(10, 1), card(7, 1)], results: { [OTHER.uid]: { returned: 4_000 } }, last: OTHER.uid, lastState: 3 });
    await waitForRest(s, page, seq);
    const end = await s.calls(page, seq);
    s.check('the 1012 leaves the seat alone: no second loss', !namesOf(end, 'payChipsForDealer').some((c) => c.uid === me) && !namesOf(end, 'payChipsForPlayer').some((c) => c.uid === me), { toDealer: namesOf(end, 'payChipsForDealer'), toPlayer: namesOf(end, 'payChipsForPlayer') });
    s.check('its wallet stays', moneySet(end, me).every((m) => m === seat.gold) && (await s.table(page)).me.money === seat.gold, { set: moneySet(end, me) });
    s.check('the other seat is paid by fP', namesOf(end, 'payChipsForPlayer').some((c) => c.uid === OTHER.uid && c.amount === 2_000), { toPlayer: namesOf(end, 'payChipsForPlayer') });
  },
};
