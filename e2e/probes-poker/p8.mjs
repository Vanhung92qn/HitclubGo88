// P8 (docs/HOP-DONG-POKER.md §7.3, §7.5): the run-out — nobody left able to bet. Facing an all in bigger than its chips the
// seat gets THEO as "all in" and ÚP, no TỐ; THEO sends 758 with nothing but cmd. Then each street left comes as a 753
// WITHOUT tP (PFS:2398: no turn is given): the board grows card by card, no button, no clock — and the client names no hand
// of its own (it does only when a turn is given, PFS:2427); then a 752 without fP settles it, the board as it is. The
// fallback, after a second all in: no 753 at all — one 752 carrying the five cards draws them all (PMM:182).
import { card } from '../stub/poker-world.mjs';
import { sleep } from './lib.mjs';

const OTHER = { uid: 'c5', dn: 'banchoi14', chips: 80_000 };
const MY_CHIPS = 50_000;
const MY_HAND = [card(1, 0), card(1, 3)];                      // A♠ A♥
const OTHER_HAND = [card(13, 0), card(13, 3)];                 // K♠ K♥
const BOARD = [card(2, 1), card(7, 2), card(9, 0), card(11, 3), card(4, 1)];    // 2♣ 7♦ 9♠ J♥ 4♣
const SECOND_HAND = [card(1, 1), card(1, 2)];                  // A♣ A♦
const OTHER_SECOND = [card(12, 2), card(11, 2)];               // Q♦ J♦
const SECOND_BOARD = [card(2, 2), card(7, 2), card(9, 2), card(13, 1), card(3, 0)];   // 2♦ 7♦ 9♦ K♣ 3♠: a flush for Q♦ J♦
const PAIR = 1;                                                // rh 1 "Đôi"
const FLUSH = 5;                                               // rh 5 "Thùng"
const STREET_GAP_MS = 1_500;                                   // the server's clock between run-out streets (proposed)

export default {
  id: 'P8',
  title: 'a run-out: THEO all in sends 758; 753 without tP ×3 turns the board, no turn, no label; 752 without fP; the fallback 752 with all five',
  async run(s) {
    const world = s.world;
    const table = world.table;
    table.resultMs = 3_000;
    const { page, player } = await s.playerAtTable();
    const me = player.uid;
    world.join(OTHER);
    world.setReady(OTHER.uid);
    world.setChips(me, MY_CHIPS);
    await s.waitTable(page, (t, chips) => t.players.length === 2 && t.me.money === chips, MY_CHIPS);
    world.deal({ hands: { [me]: MY_HAND }, dealer: OTHER.uid, smallBlind: OTHER.uid, bigBlind: me, first: OTHER.uid });
    await s.waitTable(page, (t) => t.hand.length === 2 && t.hand[0] !== -1);
    await sleep(2_000);

    // The other seat all in for more than this seat has: THEO as "all in", ÚP, no TỐ; THEO sends 758.
    world.act(OTHER.uid, 5, OTHER.chips, me);
    await s.waitTable(page, (t) => t.buttons.call || t.buttons.fold);
    await sleep(300);
    let t = await s.table(page);
    s.check('facing an all in bigger than its chips: THEO marked "all in" (BBG:926), ÚP — no TỐ, no XEM', t.buttons.call && t.buttons.allInCall && t.buttons.fold
      && !t.buttons.raise && !t.buttons.check, { buttons: t.buttons });
    s.check('…a mark nobody sees: THEO shows neither "all in" nor an amount (btn_call > moving is inactive in the prefab, §13)', !t.callShown,
      { callShown: t.callShown });
    const mark = world.front.wire.length;
    if (!(await s.tap(page, 'call'))) throw new Error('THEO takes no tap');
    const called = await world.sentRoom(758, 10_000, mark);
    s.check('THEO sends 758 with nothing but cmd', JSON.stringify(called.frame[3]) === JSON.stringify({ cmd: 758 }), { frame: called.frame });

    // The run-out: three 753 without tP, a street apart.
    const seq = await s.seq(page);
    const pots = [{ id: 0, m: 2 * MY_CHIPS }, { id: 1, m: OTHER.chips - MY_CHIPS }];
    const boards = [];
    const buttonsSeen = [];
    world.street({ closing: { uid: me, pS: 5, bet: MY_CHIPS }, cards: BOARD.slice(0, 3), pots });
    for (const cards of [BOARD.slice(3, 4), BOARD.slice(4), null]) {
      await sleep(STREET_GAP_MS);
      const seen = await s.table(page);
      boards.push(seen.board);
      buttonsSeen.push(seen.buttons);
      if (cards !== null) world.street({ cards, pots });
    }
    let calls = await s.calls(page, seq);
    s.check('753 without tP, street by street: the board grows 3 → 4 → 5 cards, in its order', JSON.stringify(boards) === JSON.stringify([BOARD.slice(0, 3), BOARD.slice(0, 4), BOARD]),
      { boards });
    s.check('…nobody is given the turn: no nextTurn, no button, no clock', !calls.some((c) => c.fn === 'AlonePokerFullScreenGameView.nextTurn')
      && buttonsSeen.every((bt) => !bt.raise && !bt.call && !bt.check && !bt.fold) && !calls.some((c) => c.fn === 'AlonePokerPlayerView.startCountDown'),
      { buttons: buttonsSeen });
    s.check('…and the client names no hand of its own (only when a turn is given, PFS:2427)', !calls.some((c) => c.fn === 'AlonePokerFullScreenGameView.showTextFxForPlayer'),
      { labels: calls.filter((c) => c.fn === 'AlonePokerFullScreenGameView.showTextFxForPlayer') });
    await s.shot(page, 'run-out');

    // 752 without fP: this seat's aces win the pot it could match; the rest of the other seat's all in comes back to it.
    const rake = MY_CHIPS * 2 / 100;
    const myAfter = 2 * MY_CHIPS - rake;
    const otherAfter = OTHER.chips - MY_CHIPS;
    const seqEnd = await s.seq(page);
    world.endRound();
    world.toTable([5, { cmd: 752,
      ps: [{ uid: me, pS: 5, cb: 0, m: myAfter, mX: myAfter - MY_CHIPS, rM: table.seat(me).realMoney + myAfter, rh: PAIR, cs: MY_HAND,
        ph: [MY_HAND[0], MY_HAND[1], BOARD[3], BOARD[2], BOARD[1]] },
      { uid: OTHER.uid, pS: 5, cb: 0, m: otherAfter, mX: -MY_CHIPS, rM: 0, rh: PAIR, cs: OTHER_HAND }],
      cmc: BOARD, pots: [{ ...pots[0], wns: [me] }, { ...pots[1], wns: [OTHER.uid] }] }]);
    table.seat(me).chips = myAfter;
    table.seat(OTHER.uid).chips = otherAfter;
    const finished = await s.call(page, 'AlonePokerFullScreenGameView.finishThisGame', seqEnd);
    await sleep(500);
    t = await s.table(page);
    calls = await s.calls(page, seqEnd);
    s.check('752 without fP settles the run-out: chips as given, the other seat\'s cards up, the labels; the board still the five cards',
      Boolean(finished) && t.me.money === myAfter && t.players.find((p) => p.uid === OTHER.uid)?.money === otherAfter
      && JSON.stringify(t.players.find((p) => p.uid === OTHER.uid)?.cards) === JSON.stringify(OTHER_HAND) && JSON.stringify(t.board) === JSON.stringify(BOARD)
      && calls.some((c) => c.fn === 'AlonePokerFullScreenGameView.showTextFxForPlayer' && c.uid === me && c.text === 'Đôi' && c.win),
      { me: t.me, board: t.board, labels: calls.filter((c) => c.fn === 'AlonePokerFullScreenGameView.showTextFxForPlayer') });
    await s.shot(page, 'run-out-result');
    await s.call(page, 'AlonePokerFullScreenGameView.handlePendingPlayers', seqEnd, () => true, table.resultMs + 5_000);
    await sleep(500);

    // The fallback: the other seat all in again, called — no 753; one 752 carries the five cards.
    world.setReady(OTHER.uid);
    world.deal({ hands: { [me]: SECOND_HAND }, dealer: OTHER.uid, smallBlind: OTHER.uid, bigBlind: me, first: OTHER.uid });
    await s.waitTable(page, (tt) => tt.hand.length === 2 && tt.hand[0] !== -1 && tt.board.length === 0);
    await sleep(2_000);
    world.act(OTHER.uid, 5, otherAfter, me);
    await s.waitTable(page, (tt) => tt.buttons.call);
    const seqFallback = await s.seq(page);
    world.move(me, 2, otherAfter);
    const pot = 2 * otherAfter;
    const otherWon = pot - pot / 100;
    world.endRound();
    world.toTable([5, { cmd: 752,
      fP: { uid: me, pS: 2, cb: otherAfter, m: myAfter - otherAfter, mX: -otherAfter, rM: table.seat(me).realMoney + myAfter - otherAfter, rh: PAIR, cs: SECOND_HAND },
      ps: [{ uid: OTHER.uid, pS: 5, cb: otherAfter, m: otherWon, mX: otherWon - otherAfter, rM: 0, rh: FLUSH, cs: OTHER_SECOND,
        ph: [OTHER_SECOND[0], OTHER_SECOND[1], SECOND_BOARD[2], SECOND_BOARD[1], SECOND_BOARD[0]] }],
      cmc: SECOND_BOARD, pots: [{ id: 0, m: pot, wns: [OTHER.uid] }] }]);
    await s.call(page, 'AlonePokerFullScreenGameView.finishThisGame', seqFallback);
    await sleep(1_500);
    t = await s.table(page);
    calls = await s.calls(page, seqFallback);
    const lit = [...new Set(calls.filter((c) => c.fn === 'AlonePokerFullScreenGameView.sparkles').map((c) => c.code))].sort((x, y) => x - y);
    s.check('the fallback: one 752 with all five cards draws them all, in order, with no turn given', JSON.stringify(t.board) === JSON.stringify(SECOND_BOARD)
      && !calls.some((c) => c.fn === 'AlonePokerFullScreenGameView.nextTurn'), { board: t.board });
    s.check('…the winner\'s five lit, its label "Thùng"', JSON.stringify(lit) === JSON.stringify([...OTHER_SECOND, ...SECOND_BOARD.slice(0, 3)].sort((x, y) => x - y))
      && calls.some((c) => c.fn === 'AlonePokerFullScreenGameView.showTextFxForPlayer' && c.uid === OTHER.uid && c.text === 'Thùng' && c.win), { lit });
    await s.shot(page, 'fallback-result');
  },
};
