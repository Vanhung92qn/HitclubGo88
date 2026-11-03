// B10 (docs/HOP-DONG-BLACKJACK.md §9): out of money at the clean-up. The parent's handlePendingPlayers calls withdrawMoney when the wallet is below betRatio() × b (BBG:1384, 460-463): a buy-in popup in the
// games that have one. The contract's question: does this game's table show one, or send anything? It has no AloneBookRoomView (prefab_blackjack: 0): measured here, on a wallet of nothing.
import { card } from '../stub/blackjack-world.mjs';
import { namesOf, sent, sleep, waitForRest } from './lib.mjs';

const OTHER = { uid: 'b2', dn: 'banchoi02' };

export default {
  id: 'B10',
  title: 'out of money at the clean-up: no popup, no 699; the wallet is told, the table stays',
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
    // All its money on the table.
    seat.bet = seat.gold + b;
    seat.gold = 0;
    world.toTable([5, { cmd: 1001, uid: me, tb: seat.bet, m: 0 }]);
    await s.waitTable(page, (t) => t.me.money === 0);

    let seq = await s.seq(page);
    world.deal({ up: card(9, 1), hands: { [me]: [card(10), card(6)], [OTHER.uid]: [card(5), card(9)] } });
    await s.call(page, 'AloneBlackjackFullScreenGameView.finishPhatBaiBlackjack', seq);
    await sleep(600);
    world.nextTurn(me);
    await s.waitTable(page, (t) => t.buttons.hit);
    await sleep(500);
    let t = await s.table(page);
    s.check('no money: Gấp đôi is not offered', !t.buttons.double, { buttons: t.buttons, money: t.me.money });

    const from = world.front.wire.length;
    seq = await s.seq(page);
    world.finish({ dealer: [card(9, 1), card(10, 1)], results: { [me]: { returned: 0 }, [OTHER.uid]: { returned: 0 } }, last: me, lastState: 3 });
    await waitForRest(s, page, seq);
    await sleep(2_000);
    t = await s.table(page);
    const calls = await s.calls(page, seq);
    s.measure('withdrawMoney calls at the clean-up', namesOf(calls, 'withdrawMoney').length);
    const book = await page.evaluate(() => window.__p6.bookRoom());
    s.check('no buy-in popup', book === null || book.open === false, { book });
    s.check('nothing goes up by itself: no 699', !sent(world, from).some((w) => w.frame[3]?.cmd === 699), { sent: sent(world, from).map((w) => w.frame) });
    s.check('the table stays, the wallet 0', t.shown && t.me?.money === 0, { shown: t.shown, money: t.me?.money });
    await s.shot(page, 'no-money');

    // A bet with no money: its refusal (cmd 1) is a line on the page. The client sends it.
    world.openBetting();
    await s.waitTable(page, (t) => t.game === 'BETTING');
    world.auto.bets = false;
    const up = await s.press(page, 'bet', 1001);
    s.check('it can still tap: the server is who refuses', Boolean(up));
    const seqRefused = await s.seq(page);
    world.toSeat(me, [5, { cmd: 1, mgs: 'Bạn không đủ tiền.' }]);
    const shown = await s.call(page, 'AloneBlackjackFullScreenGameView.showNotification', seqRefused, (c) => c.text === 'Bạn không đủ tiền.', 3_000);
    s.check('cmd 1 is shown as it is', Boolean(shown), { shown });
    await s.shot(page, 'refused');
  },
};
