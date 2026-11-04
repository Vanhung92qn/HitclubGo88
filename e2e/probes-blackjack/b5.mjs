// B5 (docs/HOP-DONG-BLACKJACK.md §5, §6): the moves. Round 1: hit (1008), hit and bust (1004 fP pS 2). Round 2: stand (1004 fP pS 3). Round 3: double: 1011 and 1004 fP pS 4 (no wallet move at the
// fP). Round 4: a split of 10-K, which must show the K first and the 10 second; a hit, the first hand's stand (1009), a double on the second, the 1012 fP. Round 5: a split whose first hand is
// doubled: 1011 with hand.iSt true — the client moves to the second by itself. All are read off the client's own state: the hands, their bets, its turn, the buttons.
import { card } from '../stub/blackjack-world.mjs';
import { moneySet, sleep, waitForRest } from './lib.mjs';

const OTHER = { uid: 'b2', dn: 'banchoi02' };

async function myTurn(s, page, me, hand, up = card(9, 1)) {
  const world = s.world;
  world.openBetting();
  await s.waitTable(page, (t) => t.game === 'BETTING');
  await s.press(page, 'bet', 1001);
  await s.waitTable(page, (t, x) => t.me.bet === x, world.table.stake);
  world.placeBet(OTHER.uid, 2_000);
  const seq = await s.seq(page);
  world.deal({ up, hands: { [me]: hand, [OTHER.uid]: [card(5), card(9)] } });
  await s.call(page, 'AloneBlackjackFullScreenGameView.finishPhatBaiBlackjack', seq);
  await sleep(300);
  world.nextTurn(me);
  await s.waitTable(page, (t) => t.buttons.hit && t.buttons.stand && t.game === 'PLAYING');
  await sleep(500);
}

// The rest of a round after the player's last move, the frame of it being the 1004's fP: the other seat stands, the 1012.
async function finishWithOther(s, page, seq, dealer, results) {
  s.world.finish({ dealer, results, last: OTHER.uid, lastState: 3 });
  await waitForRest(s, page, seq);
}

export default {
  id: 'B5',
  title: 'hit, bust, stand, double, split 10-K in the client\'s order, stand of the first hand, double after a split',
  async run(s) {
    const world = s.world;
    const table = world.table;
    const b = table.stake;
    world.join(OTHER);
    const { page, player } = await s.playerAtTable();
    const me = player.uid;
    const seat = table.seat(me);

    // ---- Round 1: hit, hit, bust.
    await myTurn(s, page, me, [card(5, 1), card(6, 1)]);
    let t = await s.table(page);
    s.check('2 cards: Rút, Ngưng, Gấp đôi; no pair, no Tách', t.buttons.hit && t.buttons.stand && t.buttons.double && !t.buttons.split, { buttons: t.buttons });
    s.check('the clock runs on its seat', t.me.clock === true, { clock: t.me.clock });
    let up = await s.press(page, 'hit', 1008);
    s.check('Rút sends 1008', Boolean(up));
    seat.hand = { cs: [card(5, 1), card(6, 1), card(4, 1)], bH: b, iSt: false };
    world.toTable([5, { cmd: 1008, uid: me, pS: 2, hand: seat.hand }]);
    await s.waitTable(page, (t) => t.me.cards.length === 3);
    await sleep(600);
    t = await s.table(page);
    s.check('1008: its third card, no Gấp đôi any more', t.me.cards[2] === card(4, 1) && !t.buttons.double && t.buttons.hit, { me: t.me.cards, buttons: t.buttons });
    await s.shot(page, 'hit');
    up = await s.press(page, 'hit', 1008);
    seat.hand = { cs: [...seat.hand.cs, card(13, 1)], bH: b, iSt: true };
    let seq = await s.seq(page);
    world.nextTurn(OTHER.uid, { uid: me, pS: 2, hand: seat.hand });
    await s.waitTable(page, (t) => t.me.cards.length === 4);
    await sleep(1_500);
    t = await s.table(page);
    s.check('bust told in the 1004\'s fP: its card, its turn over', t.me.point === 25 && !t.buttons.hit && !t.buttons.stand && t.me.clock === false, { point: t.me.point, buttons: t.buttons, clock: t.me.clock });
    await s.shot(page, 'bust');
    await finishWithOther(s, page, seq, [card(9, 1), card(10, 1)], { [me]: { returned: 0 }, [OTHER.uid]: { returned: 0 } });

    // ---- Round 2: stand.
    await myTurn(s, page, me, [card(10, 2), card(9, 2)]);
    up = await s.press(page, 'stand', 1009);
    s.check('Ngưng sends 1009', Boolean(up));
    seq = await s.seq(page);
    world.nextTurn(OTHER.uid, { uid: me, pS: 3, hand: seat.hand });
    await sleep(1_500);
    t = await s.table(page);
    s.check('a stand told in the 1004\'s fP: its turn over', !t.buttons.hit && !t.buttons.stand && t.me.cards.length === 2, { buttons: t.buttons });
    await finishWithOther(s, page, seq, [card(9, 1), card(10, 1)], { [me]: { returned: 2 * b }, [OTHER.uid]: { returned: 0 } });

    // ---- Round 3: double, the last move of its turn.
    await myTurn(s, page, me, [card(5, 3), card(6, 3)]);
    up = await s.press(page, 'double', 1011);
    s.check('Gấp đôi sends 1011', Boolean(up));
    seat.gold -= b;
    seat.hand = { cs: [card(5, 3), card(6, 3), card(10, 3)], bH: 2 * b, iSt: true };
    seq = await s.seq(page);
    world.toTable([5, { cmd: 1011, uid: me, hand: seat.hand, m: seat.gold }]);
    await s.waitTable(page, (t, x) => t.me.bet === x, 2 * b);
    t = await s.table(page);
    s.check('1011: the bet doubled, the wallet m', t.me.bet === 2 * b && t.me.money === seat.gold, { me: t.me });
    world.nextTurn(OTHER.uid, { uid: me, pS: 4, hand: seat.hand, m: seat.gold });
    await sleep(1_500);
    t = await s.table(page);
    s.check('1004 fP pS 4: one card dealt, the bet and the wallet as they were', t.me.cards.length === 3 && t.me.bet === 2 * b && t.me.money === seat.gold, { cards: t.me.cards, bet: t.me.bet, money: t.me.money });
    s.check('its turn is over', !t.buttons.hit && !t.buttons.stand, { buttons: t.buttons });
    await s.shot(page, 'doubled');
    await finishWithOther(s, page, seq, [card(9, 1), card(10, 1)], { [me]: { returned: 4 * b }, [OTHER.uid]: { returned: 0 } });

    // ---- Round 4: a split of 10-K. The contract: hand holds the SECOND card (K), plays first; 2hand the first (10).
    const ten = card(10, 0);
    const king = card(13, 0);
    await myTurn(s, page, me, [ten, king]);
    t = await s.table(page);
    s.check('10-K: Tách is offered', t.buttons.split, { buttons: t.buttons });
    await s.shot(page, 'split-offered');
    up = await s.press(page, 'split', 1010);
    s.check('Tách sends 1010', Boolean(up));
    const toFirst = card(5, 2);
    const toSecond = card(4, 2);
    seat.gold -= b;
    seat.hand = { cs: [king, toFirst], bH: b, iSt: false };
    seat.second = { cs: [ten, toSecond], bH: b, iSt: false };
    seq = await s.seq(page);
    world.toTable([5, { cmd: 1010, uid: me, hand: seat.hand, '2hand': seat.second, m: seat.gold }]);
    await s.waitTable(page, (t) => t.me.current === 1 && t.me.cards.length === 2 && t.me.split.length === 2, undefined, 8_000);
    await sleep(800);
    t = await s.table(page);
    s.measure('after 1010: the hand in play and the other', { cards: t.me.cards, split: t.me.split, current: t.me.current, hand1: t.me.hand1, hand2: t.me.hand2 });
    s.check('🔴 the K stays where the hand in play is, the 10 goes aside: no card changes place', t.me.cards[0] === king && t.me.split[0] === ten, { cards: t.me.cards, split: t.me.split });
    s.check('the new cards fall where the contract says', t.me.cards[1] === toFirst && t.me.split[1] === toSecond, { cards: t.me.cards, split: t.me.split });
    s.check('the bets: two hands of b, the wallet m', t.me.bet === 2 * b && t.me.bet1 === b && t.me.bet2 === b && t.me.money === seat.gold, { bet: t.me.bet, bet1: t.me.bet1, bet2: t.me.bet2, money: t.me.money });
    await s.waitTable(page, (t) => t.buttons.hit && t.buttons.stand, undefined, 6_000);
    await s.shot(page, 'split');

    up = await s.press(page, 'hit', 1008);
    const toFirst2 = card(3, 2);
    seat.hand = { cs: [king, toFirst, toFirst2], bH: b, iSt: false };
    world.toTable([5, { cmd: 1008, uid: me, pS: 2, hand: seat.hand, '2hand': seat.second }]);
    await s.waitTable(page, (t) => t.me.cards.length === 3);
    await sleep(500);
    t = await s.table(page);
    s.check('1008 on a split: the card goes to the hand in play', t.me.cards[2] === toFirst2 && t.me.split.length === 2 && t.buttons.hit, { cards: t.me.cards, split: t.me.split });

    up = await s.press(page, 'stand', 1009);
    s.check('Ngưng on the first hand sends 1009', Boolean(up));
    seat.hand = { ...seat.hand, iSt: true };
    world.toTable([5, { cmd: 1009, uid: me, pS: 3 }]);
    await s.waitTable(page, (t) => t.me.current === 2);
    await sleep(800);
    t = await s.table(page);
    s.check('1009: the second hand comes into play, the first aside', t.me.cards[0] === ten && t.me.cards[1] === toSecond && t.me.split.length === 3 && t.me.stood1 === true, { cards: t.me.cards, split: t.me.split, stood1: t.me.stood1 });
    s.check('its clock runs again, and Gấp đôi is back on 2 cards', t.me.clock === true && t.buttons.double && t.buttons.hit, { clock: t.me.clock, buttons: t.buttons });
    await s.shot(page, 'second-hand');

    up = await s.press(page, 'double', 1011);
    seat.gold -= b;
    seat.second = { cs: [ten, toSecond, card(6, 2)], bH: 2 * b, iSt: true };
    world.toTable([5, { cmd: 1011, uid: me, hand: seat.hand, '2hand': seat.second, m: seat.gold }]);
    await s.waitTable(page, (t) => t.me.cards.length === 3 && t.me.bet === 3 * t.bet);
    t = await s.table(page);
    s.check('1011 on a second hand: the card and the bet on it', t.me.cards[2] === card(6, 2) && t.me.bet === 3 * b && t.me.money === seat.gold, { cards: t.me.cards, bet: t.me.bet, money: t.me.money });
    seq = await s.seq(page);
    world.finish({ dealer: [card(9, 1), card(10, 1)], results: { [me]: { returned: 2 * b + 4 * b }, [OTHER.uid]: { returned: 0 } }, last: me, lastState: 4 });
    await waitForRest(s, page, seq);
    s.check('the 1012: the wallet set to m alone', moneySet(await s.calls(page, seq), me).every((m) => m === seat.gold), { set: moneySet(await s.calls(page, seq), me), m: seat.gold });

    // ---- Round 5: a split, its first hand doubled: hand.iSt moves the client on by itself.
    const eight = card(8, 0);
    const eight2 = card(8, 1);
    await myTurn(s, page, me, [eight, eight2]);
    up = await s.press(page, 'split', 1010);
    seat.gold -= b;
    seat.hand = { cs: [eight2, card(3, 3)], bH: b, iSt: false };
    seat.second = { cs: [eight, card(2, 3)], bH: b, iSt: false };
    world.toTable([5, { cmd: 1010, uid: me, hand: seat.hand, '2hand': seat.second, m: seat.gold }]);
    await s.waitTable(page, (t) => t.me.current === 1 && t.me.cards.length === 2 && t.me.split.length === 2, undefined, 8_000);
    await s.waitTable(page, (t) => t.buttons.hit && t.buttons.stand, undefined, 6_000);
    await sleep(800);
    t = await s.table(page);
    s.check('a pair of eights by its order: the second eight plays', t.me.cards[0] === eight2 && t.me.split[0] === eight, { cards: t.me.cards, split: t.me.split });
    up = await s.press(page, 'double', 1011);
    s.check('Gấp đôi on the first hand of a split sends 1011', Boolean(up));
    seat.gold -= b;
    seat.hand = { cs: [eight2, card(3, 3), card(9, 3)], bH: 2 * b, iSt: true };
    world.toTable([5, { cmd: 1011, uid: me, hand: seat.hand, '2hand': seat.second, m: seat.gold }]);
    await s.waitTable(page, (t) => t.me.current === 2, undefined, 6_000);
    await sleep(1_000);
    t = await s.table(page);
    s.check('hand.iSt: the client moves to the second hand by itself', t.me.current === 2 && t.me.cards[0] === eight && t.me.bet === 3 * b && t.buttons.hit, { current: t.me.current, cards: t.me.cards, bet: t.me.bet, buttons: t.buttons });
    s.check('its bet labels follow', t.me.money === seat.gold, { money: t.me.money, bet1: t.me.bet1, bet2: t.me.bet2 });
    await s.shot(page, 'first-hand-doubled');
  },
};
