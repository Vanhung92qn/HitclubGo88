// B9 (docs/HOP-DONG-BLACKJACK.md §3, §9): a socket lost, each phase. The client comes back by itself (100 with lr ⇒ JoinRoom), 202 re 1 rebuilds it. Betting: its bet stands, it can bet again. Checking: its
// cards, the dealer's up card and a back, its offer, the bar. Its turn: the buttons, a clock of rmT. Another's turn: no buttons, that seat's clock alone: 🔴 a seat already done (pS 0) does not take the
// clock. A split: both hands and their bets. It never sees more of the dealer than the up card.
import { card, DEALER } from '../stub/blackjack-world.mjs';
import { namesOf, sleep, waitForRest } from './lib.mjs';

const OTHER = { uid: 'b2', dn: 'banchoi02' };
const UP = card(9, 1);

async function drop(s, page, me, what) {
  const world = s.world;
  const table = world.table;
  const from = world.front.wire.length;
  const seq = await s.seq(page);
  const at = Date.now();
  table.seat(me).bound.cut();
  const join = await world.until((w) => w.direction === 'in' && w.frame?.[0] === 3 && w.path === s.socketPath(table.slot), 40_000, 'JoinRoom', from);
  s.measure(`${what}: socket lost → JoinRoom again (ms)`, join.atMs - at);
  await s.call(page, 'AloneBlackjackFullScreenGameView.handleMessage', seq, (c) => c.cmd === 202, 10_000);
  const sent = world.front.wire.slice(from).find((w) => w.direction === 'out' && w.frame?.[1]?.cmd === 202);
  s.note(`${what}: 202`, { gS: sent?.frame[1].gS, rmT: sent?.frame[1].rmT, re: sent?.frame[1].re });
  await sleep(1_500);
  return seq;
}

export default {
  id: 'B9',
  title: 'a socket lost at each phase: 202 re 1 rebuilds what the seat had, the turn is not stolen, the hole card is nowhere',
  async run(s) {
    const world = s.world;
    const table = world.table;
    const b = table.stake;
    world.join(OTHER);
    const { page, player } = await s.playerAtTable();
    const me = player.uid;
    const seat = table.seat(me);

    // ---- Betting.
    world.openBetting(10_000);
    await s.waitTable(page, (t) => t.game === 'BETTING');
    await s.press(page, 'bet', 1001);
    await s.waitTable(page, (t, x) => t.me.bet === x, b);
    world.placeBet(OTHER.uid, 2_000);
    table.clockEndsAt = Date.now() + 30_000;
    await drop(s, page, me, 'betting');
    let t = await s.table(page);
    s.check('betting: its bet stands', t.me?.bet === b && t.me.money === seat.gold, { me: t.me });
    s.check('betting: BETTING, with the others\' bets', t.game === 'BETTING' && t.players.find((p) => p.uid === OTHER.uid)?.bet === 2_000, { game: t.game, players: t.players.map((p) => [p.uid, p.bet]) });
    await s.shot(page, 'betting-back');
    await s.press(page, 'bet', 1001);
    s.check('betting: it bets on', await s.waitTable(page, (t, x) => t.me.bet === x, 2 * b, 3_000));

    // ---- Checking.
    let seq = await s.seq(page);
    world.deal({ up: UP, hands: { [me]: [card(10), card(6)], [OTHER.uid]: [card(5), card(9)] } });
    await s.call(page, 'AloneBlackjackFullScreenGameView.finishPhatBaiBlackjack', seq);
    table.clockEndsAt = Date.now() + 6_000;
    await drop(s, page, me, 'checking');
    t = await s.table(page);
    s.check('checking: CHECKING, its cards, its bet', t.game === 'CHECKING' && JSON.stringify(t.me.cards) === JSON.stringify([card(10), card(6)]) && t.me.bet === 2 * b, { game: t.game, me: t.me });
    s.check('checking: the dealer\'s up card and a back', JSON.stringify(t.dealer) === JSON.stringify([UP, -1]), { dealer: t.dealer });
    s.check('checking: its offer and the bar', t.buttons.surrender && t.checkingBar, { buttons: t.buttons, bar: t.checkingBar });
    await s.shot(page, 'checking-back');

    // ---- Its turn.
    world.nextTurn(me);
    await s.waitTable(page, (t) => t.buttons.hit);
    await sleep(500);
    table.clockEndsAt = Date.now() + 9_000;
    seq = await drop(s, page, me, 'its turn');
    t = await s.table(page);
    const nextTurn = namesOf(await s.calls(page, seq), 'nextTurn');
    s.check('its turn: the buttons, its clock', t.game === 'PLAYING' && t.buttons.hit && t.buttons.stand && t.me.clock === true, { game: t.game, buttons: t.buttons, clock: t.me.clock });
    s.check('its turn: the clock goes on from rmT', nextTurn.length === 1 && nextTurn[0].uid === me && nextTurn[0].seconds > 5 && nextTurn[0].seconds < 9.5, { nextTurn });
    await s.shot(page, 'turn-back');

    // ---- Another's turn. The player's seat is done: pS 0, no state of a turn (the contract's §3).
    world.nextTurn(OTHER.uid, { uid: me, pS: 3, hand: seat.hand });
    await sleep(1_000);
    table.clockEndsAt = Date.now() + 9_000;
    seq = await drop(s, page, me, 'another\'s turn');
    t = await s.table(page);
    const others = namesOf(await s.calls(page, seq), 'nextTurn');
    s.check('another\'s turn: no buttons, that seat\'s clock alone', !t.buttons.hit && !t.buttons.stand && t.me.clock === false && t.players.find((p) => p.uid === OTHER.uid).clock === true, { buttons: t.buttons, clock: t.me.clock });
    s.check('🔴 the turn is not stolen by a seat that is done', others.length === 1 && others[0].uid === OTHER.uid, { others });

    // The end; the seat's money by the 1012.
    seq = await s.seq(page);
    world.finish({ dealer: [UP, card(10, 1)], results: { [me]: { returned: 0 }, [OTHER.uid]: { returned: 0 } }, last: OTHER.uid, lastState: 3 });
    await waitForRest(s, page, seq);
    s.check('it plays out to the next rest', (await s.table(page)).game === 'PREPARING');

    // ---- A split, its second hand in play.
    world.openBetting();
    await s.waitTable(page, (t) => t.game === 'BETTING');
    await s.press(page, 'bet', 1001);
    await s.waitTable(page, (t, x) => t.me.bet === x, b);
    seq = await s.seq(page);
    world.deal({ up: UP, hands: { [me]: [card(8), card(8, 1)] } });
    await s.call(page, 'AloneBlackjackFullScreenGameView.finishPhatBaiBlackjack', seq);
    await sleep(500);
    world.nextTurn(me);
    await s.waitTable(page, (t) => t.buttons.split);
    await sleep(500);
    await s.press(page, 'split', 1010);
    seat.gold -= b;
    seat.hand = { cs: [card(8, 1), card(3, 3)], bH: b, iSt: false };
    seat.second = { cs: [card(8), card(2, 3)], bH: b, iSt: false };
    world.toTable([5, { cmd: 1010, uid: me, hand: seat.hand, '2hand': seat.second, m: seat.gold }]);
    await s.waitTable(page, (t) => t.buttons.hit && t.me.split.length === 2, undefined, 8_000);
    table.clockEndsAt = Date.now() + 10_000;
    await drop(s, page, me, 'a split');
    t = await s.table(page);
    s.measure('a split, after the 202', { cards: t.me.cards, split: t.me.split, hand1: t.me.hand1, hand2: t.me.hand2, current: t.me.current, bet: t.me.bet, bet1: t.me.bet1, bet2: t.me.bet2 });
    s.check('a split: both hands are back, the bets of both', t.me.bet === 2 * b && t.me.bet1 === b && t.me.bet2 === b && t.me.cards.length + t.me.split.length === 4, { me: t.me });
    await s.shot(page, 'split-back');

    // No frame before a 1012 held the dealer's second card.
    const before1012 = world.front.wire.filter((w) => w.direction === 'out' && w.frame?.[0] === 5 && w.frame[1]?.cmd !== 1012);
    const leaked = before1012.filter((w) => (w.frame[1].ps ?? []).some((p) => p.uid === DEALER && p.hand.cs.length !== 1));
    s.check('🔴 no frame but a 1012 holds more of the dealer than one card', before1012.length > 0 && leaked.length === 0, { frames: before1012.length, leaked: leaked.length });
  },
};
