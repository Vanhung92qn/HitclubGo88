// P4 (docs/HOP-DONG-POKER.md §7.2, §7.4): the betting, turn by turn. 751 {fP, tP, mb}: fP's bet of the street and chips as
// given, tP's turn with a 20 s clock. The big blind's option before the flop: everyone only called, the turn comes back to
// it — XEM, TỐ, ÚP, no THEO. TỐ opens the raise popup: its step b; its most what this seat has after calling, but — when
// this seat is the richest of those still in — what the next richest has after calling (RP:151-164); its least the
// slider's first notch (b, grown by b until the popup has at most 100 notches: RP:82-101); its value goes up as 757 {b} —
// what the raise puts in ABOVE a call. Facing a bet: THEO labelled with what calling takes, no XEM. XEM 760, ÚP 759 —
// bodies with nothing but cmd (THEO 758: P8). The only other seat still in all in: no TỐ.
import { card } from '../stub/poker-world.mjs';
import { sleep } from './lib.mjs';

const OTHER = { uid: 'b7', dn: 'banchoi07', chips: 400_000 };   // richer than this seat
const THIRD = { uid: 'b8', dn: 'banchoi08', chips: 200_000 };   // poorer than this seat
const MY_CHIPS = 250_000;
const MY_HAND = [card(10, 0), card(11, 0)];                     // 10♠ J♠
const FLOP = [card(2, 1), card(7, 2), card(13, 3)];             // 2♣ 7♦ K♥
const TURN = [card(5, 0)];                                       // 5♠

// The raise popup's least, as RP:82-101 makes its notches.
function least(limit, b) {
  let step = b;
  while (limit / step > 100) step += b;
  return limit <= step ? limit : step;
}

export default {
  id: 'P4',
  title: 'BB option; buttons by the bets; the raise popup: step b, most = min(own, next richest) after a call; 757 {b} above a call; 760 / 759',
  async run(s) {
    const world = s.world;
    const table = world.table;
    const b = table.stake;
    const { page, player } = await s.playerAtTable();
    const me = player.uid;
    world.join(OTHER);
    world.join(THIRD);
    world.setReady(OTHER.uid);
    world.setReady(THIRD.uid);
    world.setChips(me, MY_CHIPS);
    await s.waitTable(page, (t, chips) => t.players.length === 3 && t.me.money === chips, MY_CHIPS);
    world.deal({ hands: { [me]: MY_HAND }, dealer: OTHER.uid, smallBlind: THIRD.uid, bigBlind: me, first: OTHER.uid });
    await s.waitTable(page, (t) => t.hand.length === 2 && t.hand[0] !== -1);
    await sleep(2_500);

    // Everyone calls the big blind: the turn comes back to it — its option.
    let seq = await s.seq(page);
    world.act(OTHER.uid, 2, 2 * b, THIRD.uid);
    world.act(THIRD.uid, 2, 2 * b, me);
    const clock = await s.call(page, 'AlonePokerPlayerView.startCountDown', seq, (c) => c.uid === me);
    await s.waitTable(page, (t) => t.buttons.raise || t.buttons.check);
    let t = await s.table(page);
    s.check('the big blind\'s option: 751 tP gives it a 20 s clock — XEM, TỐ, ÚP, no THEO', clock?.seconds === 20 && t.buttons.check && t.buttons.raise && t.buttons.fold
      && !t.buttons.call && t.maxBet === 2 * b && t.me.bet === 2 * b, { clock: clock?.seconds, buttons: t.buttons, maxBet: t.maxBet, me: t.me });
    await s.shot(page, 'big-blind-option');

    // TỐ: not the richest still in — the most is what this seat has after calling.
    const raise = async () => {
      if (!(await s.tap(page, 'raise'))) throw new Error('TỐ takes no tap');
      await s.waitFor(page, () => { const r = window.__p6.raise(); return Boolean(r && r.open); });
      await sleep(400);
      const popup = await s.raise(page);
      const before = world.front.wire.length;
      if (!(await s.tap(page, 'raise-send'))) throw new Error('the popup\'s TỐ takes no tap');
      const sentRaise = await world.sentRoom(757, 10_000, before);
      return { popup, body: sentRaise.frame[3] };
    };
    let mine = t.me.money - (t.maxBet - t.me.bet);
    const first = await raise();
    s.check('not the richest still in: the popup\'s most is its own chips after a call, its step b', first.popup.limit === mine && first.popup.step === b,
      { popup: first.popup, mine });
    s.check('…its least is the slider\'s first notch: b, grown by b until at most 100 notches', first.popup.least === least(first.popup.limit, b) && first.popup.least > 0,
      { least: first.popup.least, expected: least(first.popup.limit, b) });
    s.check('757 {b}: b is the popup\'s value, what the raise puts above a call — nothing else in the body',
      first.body.b === first.popup.value && first.popup.value > 0 && JSON.stringify(Object.keys(first.body)) === '["cmd","b"]', { body: first.body, value: first.popup.value });

    // 751 with fP: this seat's bet and chips as given; the clock to the next; no button for it.
    const myBet = 2 * b + first.popup.value;
    seq = await s.seq(page);
    world.act(me, 4, myBet, OTHER.uid);
    const otherClock = await s.call(page, 'AlonePokerPlayerView.startCountDown', seq, (c) => c.uid === OTHER.uid);
    await sleep(600);
    t = await s.table(page);
    s.check('751 fP {uid, pS, cb, m}: the seat\'s bet and chips as given, the clock to tP, the table\'s bet mb', t.me.bet === myBet && t.me.money === table.seat(me).chips
      && Boolean(otherClock) && !t.buttons.raise && !t.buttons.call && !t.buttons.check && !t.buttons.fold && t.maxBet === myBet, { me: t.me, maxBet: t.maxBet });

    // The richer seat folds, the poorer calls: the flop, the poorer first; it checks — XEM sends 760.
    world.act(OTHER.uid, 1, 2 * b, THIRD.uid);
    world.street({ closing: { uid: THIRD.uid, pS: 2, bet: myBet }, cards: FLOP, next: THIRD.uid, pots: [{ id: 0, m: 2 * myBet + 2 * b }] });
    await sleep(1_500);
    world.act(THIRD.uid, 3, 0, me);
    await s.waitTable(page, (tt) => tt.buttons.check);
    t = await s.table(page);
    s.check('a new street, nothing bet: XEM, TỐ, ÚP for this seat', t.buttons.check && t.buttons.raise && t.buttons.fold && !t.buttons.call, { buttons: t.buttons });
    let mark = world.front.wire.length;
    if (!(await s.tap(page, 'check'))) throw new Error('XEM takes no tap');
    const checked = await world.sentRoom(760, 10_000, mark);
    s.check('XEM sends 760 with nothing but cmd', JSON.stringify(checked.frame[3]) === JSON.stringify({ cmd: 760 }), { frame: checked.frame });

    // The turn; the poorer seat bets: THEO with what calling takes, no XEM; TỐ — now the richest still in: the most is what
    // the poorer seat has after calling.
    world.street({ closing: { uid: me, pS: 3, bet: 0 }, cards: TURN, next: THIRD.uid, pots: [{ id: 0, m: 2 * myBet + 2 * b }] });
    await sleep(1_500);
    world.act(THIRD.uid, 4, 3 * b, me);
    await s.waitTable(page, (tt) => tt.buttons.call || tt.buttons.check);
    t = await s.table(page);
    s.check('facing a bet: THEO, labelled with what calling takes — no XEM', t.buttons.call && !t.buttons.check && t.callLabel === '3K' && t.buttons.raise && t.buttons.fold,
      { buttons: t.buttons, label: t.callLabel });
    s.check('…a label nobody sees: THEO shows no amount (btn_call > moving is inactive in prefab_poker.prefab, §13)', !t.callShown, { callShown: t.callShown });
    mine = t.me.money - (t.maxBet - t.me.bet);
    const poorer = table.seat(THIRD.uid).chips;
    const second = await raise();
    s.check('the richest still in: the popup\'s most is the next richest\'s chips after a call', second.popup.limit === poorer && poorer < mine && second.popup.step === b,
      { popup: second.popup, poorer, mine });
    s.check('…757 {b} again the popup\'s value, within it', second.body.b === second.popup.value && second.popup.value > 0 && second.popup.value <= poorer,
      { body: second.body, value: second.popup.value });

    // The poorer seat all in over it: THEO and ÚP, no TỐ (nobody left to answer); ÚP sends 759.
    world.act(me, 4, 3 * b + second.popup.value, THIRD.uid);
    world.act(THIRD.uid, 5, table.seat(THIRD.uid).bet + table.seat(THIRD.uid).chips, me);
    await s.waitTable(page, (tt) => tt.buttons.call || tt.buttons.fold);
    await sleep(300);
    t = await s.table(page);
    s.check('the only other seat still in all in: THEO and ÚP, no TỐ', t.buttons.call && t.buttons.fold && !t.buttons.raise, { buttons: t.buttons, me: t.me });
    mark = world.front.wire.length;
    if (!(await s.tap(page, 'fold'))) throw new Error('ÚP takes no tap');
    const folded = await world.sentRoom(759, 10_000, mark);
    s.check('ÚP sends 759 with nothing but cmd', JSON.stringify(folded.frame[3]) === JSON.stringify({ cmd: 759 }), { frame: folded.frame });
  },
};
