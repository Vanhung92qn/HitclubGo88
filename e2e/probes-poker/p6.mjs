// P6 (docs/HOP-DONG-POKER.md §7.5, §9, §10): the end of a round. 752 {fP, ps, cmc, pots}: fP is the last move AND its seat's
// result row, ps every other seat's; each row's m is the seat's chips after the round, rM its real money (the client's
// wallet becomes the receiver's rM), mX what it won (> 0: the win's animation), rh the hand's label (rankToText: 2 "Thú"),
// cs its two cards turned up, ph the five cards that made it — lit, for a seat with mX > 0 (BBG:1125-1167); pots
// [{id, m, wns}] go to their winners, a pot of two winners to both. tfeg after the 752 the table waits again (the cards
// cleared a second before); a seat left with less than 2b — not b — gets the buy-in popup by itself, its OK a 699 {m}.
import { card } from '../stub/poker-world.mjs';
import { finishByFold, sleep } from './lib.mjs';

const OTHER = { uid: 'c2', dn: 'banchoi11', chips: 100_000 };
const SHORT = { uid: 'c3', dn: 'banchoi12', chips: 6_000 };
const MY_HAND = [card(1, 1), card(12, 2)];                     // A♣ Q♦
const OTHER_HAND = [card(1, 3), card(11, 1)];                  // A♥ J♣
const SHORT_HAND = [card(9, 0), card(8, 0)];                   // 9♠ 8♠
const BOARD = [card(13, 0), card(13, 3), card(7, 1), card(7, 2), card(2, 0)];   // K♠ K♥ 7♣ 7♦ 2♠
const BEST = BOARD.slice(0, 4);                                 // both winners play K K 7 7 with their own ace
const TWO_PAIR = 2;                                             // rh 2: "Thú" (PFS:2116-2120)
const LEFT = 1_500;                                             // between b and 2b

export default {
  id: 'P6',
  title: '752: chips, real money, cards, labels, lit fives of the winners; pots split between two; tfeg later the table waits; < 2b → the buy-in popup',
  async run(s) {
    const world = s.world;
    const table = world.table;
    const b = table.stake;
    const { page, player } = await s.playerAtTable();
    const me = player.uid;
    world.join(OTHER);
    world.join(SHORT);
    world.setReady(OTHER.uid);
    world.setReady(SHORT.uid);
    await s.waitTable(page, (t) => t.players.length === 3);

    // A round played to the river: the short seat all in before the flop, a side pot on the flop.
    world.deal({ hands: { [me]: MY_HAND }, dealer: OTHER.uid, smallBlind: SHORT.uid, bigBlind: me, first: OTHER.uid });
    await s.waitTable(page, (t) => t.hand.length === 2 && t.hand[0] !== -1);
    await sleep(2_500);
    world.act(OTHER.uid, 2, 2 * b, SHORT.uid);
    world.act(SHORT.uid, 5, SHORT.chips, me);
    world.act(me, 2, SHORT.chips, OTHER.uid);
    const main = { id: 0, m: 3 * SHORT.chips };
    const side = { id: 1, m: 8 * b };
    world.street({ closing: { uid: OTHER.uid, pS: 2, bet: SHORT.chips }, cards: BOARD.slice(0, 3), next: me, pots: [main] });
    await sleep(1_200);
    world.act(me, 3, 0, OTHER.uid);
    world.act(OTHER.uid, 4, 4 * b, me);
    world.street({ closing: { uid: me, pS: 2, bet: 4 * b }, cards: BOARD.slice(3, 4), next: me, pots: [main, side] });
    await sleep(1_200);
    world.act(me, 3, 0, OTHER.uid);
    world.street({ closing: { uid: OTHER.uid, pS: 3, bet: 0 }, cards: BOARD.slice(4), next: me, pots: [main, side] });
    await sleep(1_200);
    world.act(me, 3, 0, OTHER.uid);
    await sleep(500);

    // The showdown: this seat and the other tie (K K 7 7 A) and split both pots; the short seat loses (K K 7 7 9). The rake
    // (2% of what a winner takes from the others) is the stub's number: 60 each, off the main pot.
    const share = (main.m + side.m) / 2;
    const rake = 60;
    const won = share - rake;
    const mine = table.seat(me);
    const other = table.seat(OTHER.uid);
    const myAfter = mine.chips + won;
    const otherAfter = other.chips + won;
    const rM = mine.realMoney + myAfter;
    const seq = await s.seq(page);
    const sentAt = Date.now();
    world.endRound();
    world.toTable([5, { cmd: 752,
      fP: { uid: OTHER.uid, pS: 3, cb: 0, m: otherAfter, mX: won - (SHORT.chips + 4 * b), rM: other.realMoney + otherAfter, rh: TWO_PAIR, cs: OTHER_HAND, ph: [...BEST, OTHER_HAND[0]] },
      ps: [{ uid: me, pS: 3, cb: 0, m: myAfter, mX: won - (SHORT.chips + 4 * b), rM, rh: TWO_PAIR, cs: MY_HAND, ph: [...BEST, MY_HAND[0]] },
        { uid: SHORT.uid, pS: 5, cb: 0, m: 0, mX: -SHORT.chips, rM: 0, rh: TWO_PAIR, cs: SHORT_HAND }],
      cmc: BOARD, pots: [{ ...main, wns: [me, OTHER.uid] }, { ...side, wns: [me, OTHER.uid] }] }]);
    mine.chips = myAfter;
    other.chips = otherAfter;
    table.seat(SHORT.uid).chips = 0;
    const finished = await s.call(page, 'AlonePokerFullScreenGameView.finishThisGame', seq);
    await sleep(300);
    let t = await s.table(page);
    const seatOf = (uid) => t.players.find((p) => p.uid === uid);
    s.check('752: each seat\'s chips (m) and this seat\'s real money (rM) as given', Boolean(finished) && t.me.money === myAfter && t.me.real === rM
      && seatOf(OTHER.uid)?.money === otherAfter && seatOf(SHORT.uid)?.money === 0, { me: t.me, other: seatOf(OTHER.uid), short: seatOf(SHORT.uid) });
    s.check('…the other seats\' two cards turned up (cs)', JSON.stringify(seatOf(OTHER.uid)?.cards) === JSON.stringify(OTHER_HAND)
      && JSON.stringify(seatOf(SHORT.uid)?.cards) === JSON.stringify(SHORT_HAND), { other: seatOf(OTHER.uid)?.cards, short: seatOf(SHORT.uid)?.cards });
    const calls = await s.calls(page, seq);
    const labels = calls.filter((c) => c.fn === 'AlonePokerFullScreenGameView.showTextFxForPlayer').map((c) => ({ uid: c.uid, text: c.text, win: c.win }));
    s.check('…each hand labelled from rh (2 "Thú"), the winners\' as won', labels.some((l) => l.uid === me && l.text === 'Thú' && l.win)
      && labels.some((l) => l.uid === OTHER.uid && l.text === 'Thú' && l.win) && labels.some((l) => l.uid === SHORT.uid && l.text === 'Thú' && !l.win), { labels });
    const wins = calls.filter((c) => c.fn === 'AlonePokerPlayerView.runWinAction').map((c) => c.uid).sort();
    s.check('…the win\'s animation for mX > 0 alone — both winners', JSON.stringify(wins) === JSON.stringify([me, OTHER.uid].sort()), { wins });
    const lit = [...new Set(calls.filter((c) => c.fn === 'AlonePokerFullScreenGameView.sparkles').map((c) => c.code))].sort((x, y) => x - y);
    const expectedLit = [...new Set([...BEST, MY_HAND[0], OTHER_HAND[0]])].sort((x, y) => x - y);
    s.check('…the winners\' fives (ph) lit: the four board cards and each one\'s ace — not the 2♠, not Q♦ / J♣, nothing of the loser',
      JSON.stringify(lit) === JSON.stringify(expectedLit), { lit, expected: expectedLit });
    const flown = calls.find((c) => c.fn === 'AlonePokerFullScreenGameView.updatePotsFinished');
    s.check('…both pots go to their winners, each to two (wns), and the table\'s pots are gone', Boolean(flown) && flown.pots.length === 2
      && flown.pots.every((p) => JSON.stringify(p.wns) === JSON.stringify([me, OTHER.uid])) && t.pots.length === 0, { flown: flown?.pots, pots: t.pots });
    s.check('…the board stays the five cards it showed (cmc adds none)', JSON.stringify(t.board) === JSON.stringify(BOARD), { board: t.board });
    await sleep(1_500);
    await s.shot(page, 'result');

    // tfeg later: the table waits again, the cards cleared a second before (BBG:1191-1192).
    const cleared = await s.call(page, 'AlonePokerFullScreenGameView.clearCard', seq, () => true, table.resultMs + 5_000);
    const waited = await s.call(page, 'AlonePokerFullScreenGameView.handlePendingPlayers', seq, () => true, table.resultMs + 5_000);
    t = await s.table(page);
    s.measure('752 sent → the cards cleared (ms)', cleared ? cleared.at - sentAt : null);
    s.measure('752 sent → the table waits again (ms)', waited ? waited.at - sentAt : null);
    s.check('tfeg after the 752 the table waits again, the cards cleared tfeg − 1 s', Boolean(waited && cleared) && Math.abs(waited.at - sentAt - table.resultMs) < 1_000
      && Math.abs(cleared.at - sentAt - (table.resultMs - 1_000)) < 1_000 && t.state === 'WAITING' && t.players.every((p) => p.cards.length === 0 || p.cards.every((c) => c === -1)),
      { clearedMs: cleared ? cleared.at - sentAt : null, waitedMs: waited ? waited.at - sentAt : null, state: t.state });
    s.check('…with chips enough, no buy-in popup', !(await s.bookRoom(page))?.open);

    // A round lost down to 1.5b (less than 2b, more than b): the popup by itself, its OK a 699 {m}.
    world.setChips(me, LEFT + 2 * b);
    world.setReady(OTHER.uid);
    await s.waitTable(page, (tt, chips) => tt.me.money === chips, LEFT + 2 * b);
    world.deal({ seats: [me, OTHER.uid], hands: { [me]: MY_HAND }, dealer: OTHER.uid, smallBlind: OTHER.uid, bigBlind: me, first: OTHER.uid });
    await s.waitTable(page, (tt) => tt.hand.length === 2 && tt.hand[0] !== -1);
    await sleep(2_000);
    world.act(OTHER.uid, 4, 6 * b, me);
    world.move(me, 1, 2 * b);
    const seq2 = await s.seq(page);
    await finishByFold(s, page, { folder: me, winner: OTHER.uid });
    const offered = await s.call(page, 'AloneBookRoomView.showIngame', seq2, () => true, 3_000);
    s.check('1.5b left (less than 2b): tfeg later the buy-in popup by itself, mMBI to MMBI by b', Boolean(offered) && offered.min === table.minBuyIn && offered.max === table.maxBuyIn
      && offered.step === b && (await s.table(page)).me.money === LEFT, { offered, me: (await s.table(page)).me });
    await sleep(800);
    const choice = (await s.bookRoom(page))?.choice;
    const before = world.front.wire.length;
    if (!(await s.tap(page, 'book-ok'))) throw new Error('the popup\'s OK takes no tap');
    const bought = await world.sentRoom(699, 10_000, before);
    s.check('its OK sends 699 {m}, m the popup\'s choice', bought.frame[3].m === choice, { frame: bought.frame, choice });
    const topped = await s.waitTable(page, (tt, m) => tt.me.money === m, LEFT + choice);
    s.check('699\'s answer: the seat\'s chips, the top-up added', topped, { me: (await s.table(page)).me });
  },
};
