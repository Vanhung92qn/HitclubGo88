// L3 (docs/HOP-DONG-LIENG.md §7.1–§7.2, §8): the deal and the squeeze. 700 {cs, lpi}: the receiver's three cards, the
// others' face down; the CLIENT takes the ante off every dealt seat's chips itself (LFS:79-84); when its deal animation is
// over it says "Bắt đầu nặn bài." and runs the table's countdown of 8 s (LFS:430-456). LẬT TẤT turns its own cards up on
// its own page only — nothing is sent; LẬT opens a popup of its cards, one chosen and OK sends 709 {cs:[code]}; two at the
// most (LFS:733, 760). 709 {uid, cs} of another seat turns that seat's card face up.
import { card } from '../stub/lieng-world.mjs';
import { sent, sleep } from './lib.mjs';

const OTHER = { uid: 'b4', dn: 'banchoi04', chips: 40_000 };
const MY_HAND = [card(12, 2), card(13, 2), card(1, 2)];       // Q♦ K♦ A♦
const OTHERS_CARD = card(7, 3);                               // 7♥, turned up by the other seat
const QUIET_MS = 1_500;

export default {
  id: 'L3',
  title: '700 deals three cards and the client takes the ante; the squeeze is 8 s; LẬT sends 709 {cs}, two cards at the most',
  async run(s) {
    const world = s.world;
    const table = world.table;
    const { page, player } = await s.playerAtTable();
    world.join(OTHER);
    world.setReady(OTHER.uid);
    await s.waitTable(page, (t) => t.players.length === 2);
    const chipsBefore = (await s.table(page)).me.money;

    const seq = await s.seq(page);
    const dealtAt = Date.now();
    world.deal({ hands: { [player.uid]: MY_HAND } });
    const took = await s.call(page, 'AloneLiengFullScreenGameView.handleMessage', seq, (c) => c.cmd === 700);
    const squeeze = await s.call(page, 'AloneLiengFullScreenGameView.finishPhatBai', seq);
    const clock = await s.call(page, 'AlonePokerTable.startCountDown', seq);
    const said = await s.call(page, 'NotiView.showMessage', seq, (c) => c.text === 'Bắt đầu nặn bài.');
    s.check('700: the client deals itself its three cards, in the order sent', JSON.stringify((await s.table(page)).hand) === JSON.stringify(MY_HAND),
      { hand: (await s.table(page)).hand });
    let t = await s.table(page);
    const other = t.players.find((p) => p.uid === OTHER.uid);
    s.check('…and three face-down cards to the other seat dealt in', other?.cards.length === 3 && other.cards.every((code) => code === -1), { other });
    s.check('the client takes the ante off every dealt seat\'s chips itself', t.me.money === chipsBefore - table.stake && t.me.bet === table.stake
      && other.money === OTHER.chips - table.stake && t.maxBet === table.stake, { me: t.me, other, maxBet: t.maxBet });
    s.check('after its deal animation: "Bắt đầu nặn bài." and the table\'s countdown of 8 s', Boolean(squeeze && said) && clock?.seconds === 8,
      { clock: clock?.seconds, said: Boolean(said) });
    s.measure('deal animation: 700 taken → squeeze begins (ms)', squeeze && took ? squeeze.at - took.at : null);
    s.measure('700 sent → taken (ms)', took ? took.at - dealtAt : null);

    // LẬT TẤT: its own cards up, on its own page — nothing sent.
    await s.waitTable(page, (tt) => tt.buttons.showAll, null, 5_000);
    const beforeAll = world.front.wire.length;
    if (!(await s.tap(page, 'showAll'))) throw new Error('LẬT TẤT takes no tap');
    await sleep(QUIET_MS);
    t = await s.table(page);
    s.check('LẬT TẤT turns its own cards up and sends nothing', sent(world, beforeAll).length === 0 && t.buttons.show && !t.buttons.showAll,
      { sent: sent(world, beforeAll).map((w) => w.frame), buttons: t.buttons });

    // LẬT: the popup of its three cards; one chosen, OK: 709 {cs:[code]}.
    const flip = async (code) => {
      if (!(await s.tap(page, 'show'))) throw new Error('LẬT takes no tap');
      if (!(await s.waitFor(page, () => { const r = window.__p6.reveal(); return Boolean(r && r.open); }))) throw new Error('the popup did not open');
      await sleep(500);
      const popup = await s.reveal(page);
      if (!(await s.tap(page, 'reveal-card', code))) throw new Error(`the card ${code} of the popup takes no tap`);
      await sleep(200);
      const before = world.front.wire.length;
      if (!(await s.tap(page, 'reveal-ok'))) throw new Error('OK takes no tap');
      const frame = await world.sentRoom(709, 10_000, before);
      return { popup, frame };
    };
    const first = await flip(MY_HAND[1]);
    s.check('LẬT opens a popup of its three cards', JSON.stringify([...first.popup.cards].sort()) === JSON.stringify([...MY_HAND].sort()), { popup: first.popup });
    s.check('one card chosen and OK send 709 {cs:[code]}', JSON.stringify(first.frame.frame[3]) === JSON.stringify({ cmd: 709, cs: [MY_HAND[1]] }), { frame: first.frame.frame });
    world.show(player.uid, [MY_HAND[1]]);
    await sleep(500);
    t = await s.table(page);
    s.check('after one card LẬT stays up', t.buttons.show && t.revealed.length === 1, { revealed: t.revealed, buttons: t.buttons });

    const second = await flip(MY_HAND[2]);
    s.check('a second card: 709 {cs:[code]} again', JSON.stringify(second.frame.frame[3]) === JSON.stringify({ cmd: 709, cs: [MY_HAND[2]] }), { frame: second.frame.frame });
    await sleep(500);
    s.check('after two cards LẬT is gone (LFS:760)', !(await s.table(page)).buttons.show);

    // 709 of another seat: that seat's card face up on this page.
    world.show(OTHER.uid, [OTHERS_CARD]);
    const shown = await s.waitTable(page, (tt, arg) => tt.players.find((p) => p.uid === arg.uid)?.cards.includes(arg.code), { uid: OTHER.uid, code: OTHERS_CARD });
    s.check('709 {uid, cs} of another seat turns that seat\'s card up', shown, { other: (await s.table(page)).players.find((p) => p.uid === OTHER.uid) });
    await s.shot(page, 'shown');
  },
};
