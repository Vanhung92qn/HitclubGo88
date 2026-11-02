// B1 (docs/HOP-DONG-BLACKJACK.md §2, §3, §5): the way to a table and the betting. The list's row reads mM and uC/Mu; the row takes the
// client straight to JoinRoom on the table server's socket, no buy-in; 202 sets b, MB, tft and the four chips; a tap on the bet
// sends 1001 {b} the chosen chip, an amount ADDED; 1001's tb is the total; the next round offers ĐẶT LẠI (b = last total) and x2 (b =
// twice it), x2 only when twice it fits MB. A second player coming in while bets are taken (202, then 1000 and the bets: Q10)
// can bet at once and sees the bets standing.
import { card, DEALER } from '../stub/blackjack-world.mjs';
import { sent, sleep, waitForRest } from './lib.mjs';

const OTHER = { uid: 'b2', dn: 'banchoi02' };

export default {
  id: 'B1',
  title: 'row → JoinRoom, no buy-in · 202 · 1000 · bets add up · re-bet and x2 · a late comer bets at once',
  async run(s) {
    const world = s.world;
    const table = world.table;
    world.join(OTHER);
    const page = await s.newPage();
    await s.boot(page);
    const player = await s.signUp(page);
    await s.openTableList(page);
    const me = player.uid;

    const rows = await page.evaluate(() => window.__p6.components('TableItemView').map((item) => ({ roomID: item.roomID, bet: item.bet, minmax: item.line_lbl_minmax ? item.line_lbl_minmax.string : null, users: item.line_lbl_user ? item.line_lbl_user.string : null })));
    const row = rows.find((r) => String(r.roomID) === String(table.rid));
    s.check('the list shows the table\'s row: uC/Mu', row?.users === `1/${table.seats}`, { rows });
    s.measure('the row\'s money label', row?.minmax ?? null);

    const from = world.front.wire.length;
    await s.sitDown(page);
    const join = sent(world, from).find((w) => w.frame[0] === 3);
    s.check('the row takes it straight to [3,"Simms",rid,pwd] on the table server\'s socket', join?.path === s.socketPath(table.slot) && join.frame[2] === table.rid, { frame: join?.frame, path: join?.path });
    s.check('no 315 and no 699: this game does not buy in', !sent(world, from).some((w) => w.frame[3]?.cmd === 315 || w.frame[3]?.cmd === 699));

    let t = await s.table(page);
    s.check('202 sets the stake, MB and the turn', t.bet === table.stake && t.maxBet === table.most && t.turnSeconds === 15, { bet: t.bet, maxBet: t.maxBet, turn: t.turnSeconds });
    s.check('the four chips are b × 1, 2, 4, 10', JSON.stringify(t.coins) === JSON.stringify([1, 2, 4, 10].map((x) => x * table.stake)), { coins: t.coins });
    s.check('its money is the wallet', t.me.money === table.seat(me).gold, { money: t.me.money });
    s.check('the table holds two seats and the dealer is no seat', t.players.length === 2 && !t.players.some((p) => p.uid === DEALER));
    await s.shot(page, 'waiting');

    // Round 1: 1000, two bets, the total.
    let seq = await s.seq(page);
    world.openBetting();
    const opened = await s.call(page, 'AloneBlackjackFullScreenGameView.startBetting', seq);
    s.check('1000 {tfb}: startBetting in seconds', opened?.seconds === 10, { opened });
    const first = await s.press(page, 'bet', 1001);
    s.check('a tap on the bet sends 1001 {b} the chip chosen', first?.frame[3].b === table.stake, { body: first?.frame[3] });
    await s.waitTable(page, (t, b) => t.me.bet === b, table.stake);
    await page.evaluate(() => {
      const view = window.__p6.cls('AloneBlackjackFullScreenGameView').getInstance();
      const coin = view.coins[2];
      coin.getComponent('cc.Button').node.emit('click');
    });
    await sleep(200);
    const second = await s.press(page, 'bet', 1001);
    s.check('the next tap sends the chip chosen, not the total', second?.frame[3].b === 4 * table.stake, { body: second?.frame[3] });
    await s.waitTable(page, (t, b) => t.me.bet === b, 5 * table.stake);
    t = await s.table(page);
    s.check('1001\'s tb is the total, m the wallet', t.me.bet === 5 * table.stake && t.me.money === table.seat(me).gold, { me: t.me });
    world.placeBet(OTHER.uid, 2_000);
    await s.waitTable(page, (t) => t.players.some((p) => p.uid === 'b2' && p.bet === 2000));
    t = await s.table(page);
    s.check('a seat with a bet shows its pair button while bets are taken', t.players.find((p) => p.uid === OTHER.uid).pairShown === true, { players: t.players });
    await s.shot(page, 'bets');

    // The quick end (dealer 10 + A), to the next round: the re-bet.
    seq = await s.seq(page);
    table.seat(me).hand = { cs: [card(9), card(7)], bH: 5 * table.stake, iSt: false };
    table.seat(OTHER.uid).hand = { cs: [card(5), card(7)], bH: 2_000, iSt: false };
    world.finish({ dealer: [card(10), card(1)] });
    await waitForRest(s, page, seq);
    t = await s.table(page);
    s.check('the client remembers the total as its last bet', t.lastBet === 5 * table.stake, { lastBet: t.lastBet });
    world.openBetting();
    await s.waitTable(page, (t) => t.game === 'BETTING' && t.buttons.rebet);
    t = await s.table(page);
    s.check('the next round offers ĐẶT LẠI and x2 (10 000 ≤ MB)', t.buttons.rebet && t.buttons.x2, { buttons: t.buttons });
    const again = await s.press(page, 'rebet', 1001);
    s.check('ĐẶT LẠI sends b = the last total', again?.frame[3].b === 5 * table.stake, { body: again?.frame[3] });
    await s.waitTable(page, (t, b) => t.me.bet === b, 5 * table.stake);
    await s.shot(page, 'rebet');

    // A late comer, while bets are taken: 202 gS 4, then 1000 and the bets.
    const late = await s.newPage({ ownProfile: true });
    await s.boot(late);
    const latePlayer = await s.signUp(late);
    await s.openTableList(late);
    world.table.clockEndsAt = Date.now() + 20_000;
    await s.sitDown(late);
    const seen = await s.waitTable(late, (t, b) => t.game === 'BETTING' && t.players.some((p) => p.bet === b), 5 * table.stake, 5_000);
    t = await s.table(late);
    s.check('Q10: a late comer is in BETTING, sees the bets standing', seen, { game: t.game, players: t.players.map((p) => ({ uid: p.uid, bet: p.bet })) });
    const lateBet = await s.press(late, 'bet', 1001);
    s.check('Q10: its tap sends a bet at once', lateBet?.frame[3].b === table.stake, { body: lateBet?.frame[3] });
    await s.waitTable(late, (t, b) => t.me.bet === b, table.stake);
    s.check('its bet came back to it', (await s.table(late)).me.bet === table.stake);
    s.check('nobody was told the round has not begun', !(await s.calls(late)).some((c) => c.fn === 'NotiView.showMessage' && c.text.includes('chưa bắt đầu')));
    await s.shot(late, 'late-comer');
    s.note('late player', latePlayer.uid);
  },
};
