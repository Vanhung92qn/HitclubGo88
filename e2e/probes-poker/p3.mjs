// P3 (docs/HOP-DONG-POKER.md §7.1, §8, §10): the deal. 750 {cs, lpi, tP, D, sb, bb}: the receiver's two cards, two face-down
// cards to every other seat dealt in; one mark a seat — BB over SB over D (PFS:2319-2325), so heads-up the dealer shows SB;
// the CLIENT takes the blinds off the chips it shows itself — b from SB, 2b from BB (PFS:2086-2093) — and the table's bet
// is 2b (BBG:1017); the turn goes to tP only when its deal animation is over (finishPhatBai, PFS:2247-2251, 2308-2312): the
// animation is measured for 2 and for 4 seats dealt in against 0.8 + 0.18 × (2n − 1) s (the receiver at seat 0 deals last).
// A seat with chips NOT dealt in gets 750 cs []: it watches, its chips untouched, and buys nothing.
import { card } from '../stub/poker-world.mjs';
import { finishByFold, sent, sleep } from './lib.mjs';

const OTHER = { uid: 'b4', dn: 'banchoi04', chips: 100_000 };
const THIRD = { uid: 'b5', dn: 'banchoi05', chips: 100_000 };
const FOURTH = { uid: 'b6', dn: 'banchoi06', chips: 100_000 };
const MY_HAND = [card(1, 0), card(13, 2)];                    // A♠ K♦
const SECOND_HAND = [card(9, 3), card(9, 1)];                 // 9♥ 9♣
const QUIET_MS = 2_500;
const RESULT_MS = 3_000;
const SLACK_MS = 400;

// The deal animation's end on the page of the seat dealt LAST (PFS:2236-2251, e = 0.6 s from BBG:1059), ms.
const dealAnimationMs = (n) => 800 + 180 * (2 * n - 1);

export default {
  id: 'P3',
  title: '750 deals two cards, marks D/SB/BB; the client takes the blinds; the turn only after the deal animation; cs [] watches',
  async run(s) {
    const world = s.world;
    const table = world.table;
    table.resultMs = RESULT_MS;
    const { page, player } = await s.playerAtTable();
    const me = player.uid;
    world.join(OTHER);
    world.setReady(OTHER.uid);
    await s.waitTable(page, (t) => t.players.length === 2);
    const chipsBefore = (await s.table(page)).me.money;
    const b = table.stake;

    // Heads-up: the dealer is the small blind (Hold'em), this seat the big blind; the small blind acts first.
    let seq = await s.seq(page);
    let dealtAt = Date.now();
    world.deal({ hands: { [me]: MY_HAND }, dealer: OTHER.uid, smallBlind: OTHER.uid, bigBlind: me, first: OTHER.uid });
    let took = await s.call(page, 'AlonePokerFullScreenGameView.handleMessage', seq, (c) => c.cmd === 750);
    let over = await s.call(page, 'AlonePokerFullScreenGameView.finishPhatBai', seq);
    let turn = await s.call(page, 'AlonePokerFullScreenGameView.nextTurn', seq, (c) => c.uid === OTHER.uid);
    const clock = await s.call(page, 'AlonePokerPlayerView.startCountDown', seq, (c) => c.uid === OTHER.uid);
    let t = await s.table(page);
    s.check('750: the client deals itself its two cards, in the order sent', JSON.stringify(t.hand) === JSON.stringify(MY_HAND), { hand: t.hand });
    let other = t.players.find((p) => p.uid === OTHER.uid);
    s.check('…and two face-down cards to the other seat dealt in', other?.cards.length === 2 && other.cards.every((code) => code === -1), { other });
    s.check('heads-up: the dealer who is the small blind shows SB, this seat BB (BB > SB > D)', t.me.mark === 'BB' && other?.mark === 'SB',
      { me: t.me.mark, other: other?.mark });
    s.check('the client takes the blinds off the chips itself: b from SB, 2b from BB; the table\'s bet is 2b',
      t.me.money === chipsBefore - 2 * b && t.me.bet === 2 * b && other.money === OTHER.chips - b && other.bet === b && t.maxBet === 2 * b,
      { me: t.me, other, maxBet: t.maxBet });
    s.check('the turn goes to tP only when the deal animation is over (finishPhatBai → nextTurn), with a 20 s clock',
      Boolean(over && turn) && over.uid === OTHER.uid && turn.seq > over.seq && turn.at - took.at >= 1_000 && clock?.seconds === 20,
      { over: over?.uid, afterMs: turn && took ? turn.at - took.at : null, clock: clock?.seconds });
    const twoSeats = over && took ? over.at - took.at : null;
    s.measure('deal animation, 2 seats dealt in: 750 taken → finishPhatBai (ms)', twoSeats);
    s.measure('750 sent → taken (ms)', took ? took.at - dealtAt : null);
    s.check('…which lasts 0.8 + 0.18 × (2n − 1) s for this seat (dealt last): n = 2 → 1.34 s', twoSeats !== null && Math.abs(twoSeats - dealAnimationMs(2)) <= SLACK_MS,
      { measured: twoSeats, expected: dealAnimationMs(2) });
    s.check('not its turn: no TỐ / THEO / XEM / ÚP; "Theo tất" and "Xem–Úp" to tick instead (BBG:928-931)',
      !t.buttons.raise && !t.buttons.call && !t.buttons.check && !t.buttons.fold && t.buttons.callAny && t.buttons.checkFold, { buttons: t.buttons });
    await s.shot(page, 'dealt-heads-up');
    await finishByFold(s, page, { folder: OTHER.uid, winner: me });

    // Four seats: the dealer, the blinds after it, the seat after the big blind first — this one.
    world.join(THIRD);
    world.join(FOURTH);
    for (const uid of [OTHER.uid, THIRD.uid, FOURTH.uid]) world.setReady(uid);
    await s.waitTable(page, (tt) => tt.players.length === 4);
    const myChips = (await s.table(page)).me.money;
    seq = await s.seq(page);
    dealtAt = Date.now();
    world.deal({ hands: { [me]: SECOND_HAND }, dealer: OTHER.uid, smallBlind: THIRD.uid, bigBlind: FOURTH.uid, first: me });
    took = await s.call(page, 'AlonePokerFullScreenGameView.handleMessage', seq, (c) => c.cmd === 750);
    over = await s.call(page, 'AlonePokerFullScreenGameView.finishPhatBai', seq);
    turn = await s.call(page, 'AlonePokerFullScreenGameView.nextTurn', seq, (c) => c.uid === me);
    await s.waitTable(page, (tt) => tt.buttons.fold);
    t = await s.table(page);
    const seat = (uid) => t.players.find((p) => p.uid === uid);
    s.check('four seats: D, SB, BB each on its seat, none on this one', seat(OTHER.uid)?.mark === 'D' && seat(THIRD.uid)?.mark === 'SB' && seat(FOURTH.uid)?.mark === 'BB' && t.me.mark === null,
      { marks: t.players.map((p) => [p.uid, p.mark]) });
    const atDeal = (uid) => table.seat(uid).chipsAtDeal;
    s.check('…the blinds off the small and big blinds\' chips alone', t.me.money === myChips && t.me.bet === 0 && seat(THIRD.uid).money === atDeal(THIRD.uid) - b
      && seat(FOURTH.uid).money === atDeal(FOURTH.uid) - 2 * b && seat(OTHER.uid).money === atDeal(OTHER.uid) && t.maxBet === 2 * b, { players: t.players, maxBet: t.maxBet });
    const fourSeats = over && took ? over.at - took.at : null;
    s.measure('deal animation, 4 seats dealt in: 750 taken → finishPhatBai (ms)', fourSeats);
    s.check('…the deal animation of 4 seats: 0.8 + 0.18 × 7 = 2.06 s, then the turn', fourSeats !== null && Math.abs(fourSeats - dealAnimationMs(4)) <= SLACK_MS
      && Boolean(turn) && turn.seq > over.seq, { measured: fourSeats, expected: dealAnimationMs(4) });
    s.check('its turn facing the big blind: THEO "2K", TỐ, ÚP — no XEM', t.buttons.call && t.callLabel === '2K' && t.buttons.raise && t.buttons.fold && !t.buttons.check,
      { buttons: t.buttons, label: t.callLabel });
    await s.shot(page, 'dealt-four');
    world.move(me, 1, 0);
    world.move(OTHER.uid, 1, 0);
    world.move(THIRD.uid, 1, b);
    await finishByFold(s, page, { folder: THIRD.uid, winner: FOURTH.uid });

    // This seat, with chips, not dealt in: 750 cs [] — it watches and buys nothing.
    for (const uid of [OTHER.uid, THIRD.uid, FOURTH.uid]) world.setReady(uid);
    const chips = (await s.table(page)).me.money;
    const from = world.front.wire.length;
    seq = await s.seq(page);
    world.deal({ seats: [OTHER.uid, THIRD.uid, FOURTH.uid], dealer: THIRD.uid, smallBlind: FOURTH.uid, bigBlind: OTHER.uid, first: THIRD.uid });
    await s.call(page, 'AlonePokerFullScreenGameView.startGame', seq);
    await sleep(QUIET_MS);
    t = await s.table(page);
    s.check('750 cs [] to a seat not dealt in: it watches (VIEWING), its chips untouched, no cards of its own', t.state === 'VIEWING' && t.me.money === chips && t.me.bet === 0,
      { state: t.state, me: t.me });
    s.check('…and it buys nothing', !sent(world, from).some((w) => w.frame[0] === 5 && w.frame[3]?.cmd === 699), { sent: sent(world, from).map((w) => w.frame) });
  },
};
