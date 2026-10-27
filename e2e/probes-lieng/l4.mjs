// L4 (docs/HOP-DONG-LIENG.md §7.3–§7.4): the betting, turn by turn. 701 without fP ends the squeeze — the client turns its
// own cards up — and gives tP the turn: a 20 s clock on that seat; with the table's bet the seat to act gets XEM, TỐ, ÚP
// (no THEO). TỐ opens the raise popup: its most is what the richest OTHER seat still in could answer (AlonePokerRaisePopup
// setBetsListView), its step the stake; the popup's value goes up as 704 {b} — what the raise puts in ABOVE a call. 701
// with fP {uid, pS, cb, m}: that seat's bet and chips as given. Facing a raise: THEO, its label what calling takes, no XEM.
// THEO 705, XEM 710, ÚP 706 — bodies with nothing but cmd. Nobody left to answer (the other seat all in): no TỐ.
import { card } from '../stub/lieng-world.mjs';
import { sleep } from './lib.mjs';

const OTHER = { uid: 'b5', dn: 'banchoi05', chips: 40_000 };
const MY_HAND = [card(2, 0), card(3, 1), card(7, 2)];

export default {
  id: 'L4',
  title: '701 opens the betting; buttons by the bets; 704 {b} is the raise above a call, at most what others can answer; 705 / 710 / 706',
  async run(s) {
    const world = s.world;
    const table = world.table;
    const { page, player } = await s.playerAtTable();
    const me = player.uid;
    world.join(OTHER);
    world.setReady(OTHER.uid);
    await s.waitTable(page, (t) => t.players.length === 2);
    world.deal({ hands: { [me]: MY_HAND } });
    await s.waitTable(page, (t) => t.hand.length === 3 && t.hand[0] !== -1);
    await sleep(2_000);

    // 701 without fP: the squeeze over, the turn to me.
    let seq = await s.seq(page);
    world.open(me);
    const turnedUp = await s.call(page, 'AloneLiengFullScreenGameView.latBaiLieng', seq, (c) => c.uid === me);
    const clock = await s.call(page, 'AlonePokerPlayerView.startCountDown', seq, (c) => c.uid === me);
    await s.waitTable(page, (t) => t.buttons.raise || t.buttons.check);
    let t = await s.table(page);
    s.check('701 without fP: the client turns its own cards up and gives tP a 20 s clock', Boolean(turnedUp) && clock?.seconds === 20, { clock: clock?.seconds });
    s.check('with the table\'s bet: XEM, TỐ, ÚP — no THEO', t.buttons.check && t.buttons.raise && t.buttons.fold && !t.buttons.call, { buttons: t.buttons });
    await s.shot(page, 'my-turn');

    // TỐ: the popup, its most what the other seat could answer, its step the stake; 704 {b} = the popup's value.
    const chips = t.me.money;
    if (!(await s.tap(page, 'raise'))) throw new Error('TỐ takes no tap');
    await s.waitFor(page, () => { const r = window.__p6.raise(); return Boolean(r && r.open); });
    await sleep(400);
    const popup = await s.raise(page);
    const answerable = OTHER.chips - table.stake;           // the other seat's chips after the ante, all at the table's bet
    s.check('the raise popup: at most what the other seat could answer, in steps of the stake', popup.limit === Math.min(chips, answerable) && popup.step === table.stake,
      { popup, chips, answerable });
    const before = world.front.wire.length;
    if (!(await s.tap(page, 'raise-send'))) throw new Error('the popup\'s TỐ takes no tap');
    const raised = await world.sentRoom(704, 10_000, before);
    s.check('704 {b}: b is the popup\'s value, what the raise puts above a call', raised.frame[3].b === popup.value && popup.value > 0 && Object.keys(raised.frame[3]).length === 2,
      { frame: raised.frame, value: popup.value });

    // 701 with fP: my bet and chips as given; the clock to the other seat; no button for me.
    const myBet = table.stake + popup.value;
    seq = await s.seq(page);
    world.act(me, 4, myBet, OTHER.uid);
    const otherClock = await s.call(page, 'AlonePokerPlayerView.startCountDown', seq, (c) => c.uid === OTHER.uid);
    await sleep(600);
    t = await s.table(page);
    s.check('701 fP {uid, pS, cb, m}: the seat\'s bet and chips as given, the clock to tP', t.me.bet === myBet && t.me.money === table.seat(me).chips
      && Boolean(otherClock) && !t.buttons.raise && !t.buttons.call && !t.buttons.check && t.maxBet === myBet, { me: t.me, maxBet: t.maxBet });

    // The other seat raises: THEO with what calling takes, no XEM.
    const otherBet = myBet + 10_000;
    world.act(OTHER.uid, 4, otherBet, me);
    await s.waitTable(page, (tt) => tt.buttons.call || tt.buttons.check);
    t = await s.table(page);
    s.check('facing a raise: THEO, labelled with what calling takes — no XEM', t.buttons.call && !t.buttons.check && t.callLabel === '10K' && t.buttons.raise,
      { buttons: t.buttons, label: t.callLabel });
    let mark = world.front.wire.length;
    if (!(await s.tap(page, 'call'))) throw new Error('THEO takes no tap');
    const called = await world.sentRoom(705, 10_000, mark);
    s.check('THEO sends 705 with nothing but cmd', JSON.stringify(called.frame[3]) === JSON.stringify({ cmd: 705 }), { frame: called.frame });

    // Both at the table's bet again: XEM sends 710.
    world.act(me, 2, otherBet, OTHER.uid);
    world.act(OTHER.uid, 3, otherBet, me);
    await s.waitTable(page, (tt) => tt.buttons.check);
    mark = world.front.wire.length;
    if (!(await s.tap(page, 'check'))) throw new Error('XEM takes no tap');
    const checked = await world.sentRoom(710, 10_000, mark);
    s.check('XEM sends 710 with nothing but cmd', JSON.stringify(checked.frame[3]) === JSON.stringify({ cmd: 710 }), { frame: checked.frame });

    // The other seat all in: nobody left to answer a raise — no TỐ; ÚP sends 706.
    world.act(me, 3, otherBet, OTHER.uid);
    world.act(OTHER.uid, 5, otherBet + table.seat(OTHER.uid).chips, me);
    await s.waitTable(page, (tt) => tt.buttons.call || tt.buttons.fold);
    await sleep(300);
    t = await s.table(page);
    s.check('the other seat all in: THEO and ÚP, no TỐ', t.buttons.call && t.buttons.fold && !t.buttons.raise, { buttons: t.buttons, me: t.me });
    mark = world.front.wire.length;
    if (!(await s.tap(page, 'fold'))) throw new Error('ÚP takes no tap');
    const folded = await world.sentRoom(706, 10_000, mark);
    s.check('ÚP sends 706 with nothing but cmd', JSON.stringify(folded.frame[3]) === JSON.stringify({ cmd: 706 }), { frame: folded.frame });
  },
};
