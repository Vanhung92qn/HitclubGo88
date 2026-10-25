// L5 (docs/HOP-DONG-LIENG.md §7.5, §9, §10): the end of a round. 702 {fP, ps, pots}: fP is the last move AND its seat's
// result row, ps every other seat's; each row's m is the seat's chips after the round, rM its real money (the client's
// wallet becomes the receiver's rM), mX what it won (> 0: the win's animation), rh the hand's label (rankToText: 11
// "Liêng", 3 "3 Điểm"), cs its cards turned up; pots [{id, m, uid}] go to their winners. tfeg after the 702 the table
// waits again; a seat left with less than the stake gets the buy-in popup by itself, and its OK sends 699 {m}.
import { card } from '../stub/lieng-world.mjs';
import { sleep } from './lib.mjs';

const OTHER = { uid: 'b6', dn: 'banchoi06', chips: 40_000 };
const MY_HAND = [card(12, 0), card(13, 1), card(1, 2)];        // Q♠ K♣ A♦: "Liêng"
const OTHER_HAND = [card(2, 0), card(4, 1), card(7, 3)];       // 2♠ 4♣ 7♥: "3 Điểm"

async function round(s, page, me, { bet }) {
  const world = s.world;
  world.setReady(OTHER.uid);
  world.deal({ hands: { [me]: MY_HAND } });
  await s.waitTable(page, (t) => t.hand.length === 3 && t.hand[0] !== -1);
  await sleep(2_000);
  world.open(me);
  await s.waitTable(page, (t) => t.buttons.check || t.buttons.call);
  world.act(me, 4, bet, OTHER.uid);
  world.act(OTHER.uid, 2, bet, me);
  await sleep(500);
}

export default {
  id: 'L5',
  title: '702: chips, real money, labels and cards of every seat, pots to their winners; tfeg later the table waits; too few chips → the buy-in popup',
  async run(s) {
    const world = s.world;
    const table = world.table;
    const { page, player } = await s.playerAtTable();
    const me = player.uid;
    world.join(OTHER);
    await s.waitTable(page, (t) => t.players.length === 2);

    // A round I win, with two pots: the main one to me, a second (only the other seat's) back to it.
    const bet = 10_000;
    await round(s, page, me, { bet });
    const mine = table.seat(me);
    const other = table.seat(OTHER.uid);
    const myAfter = mine.chips + 2 * bet - 400;                 // the pot, the rake off what came from the other seat
    const otherAfter = other.chips + 3_000;                     // a pot of its own coming back
    const rM = mine.realMoney;
    const seq = await s.seq(page);
    const sentAt = Date.now();
    world.endRound();
    world.toTable([5, { cmd: 702,
      fP: { uid: me, pS: 2, cb: bet, m: myAfter, mX: bet - 400, rM, rh: 11, cs: MY_HAND },
      ps: [{ uid: OTHER.uid, mX: -bet, m: otherAfter, rM: 0, rh: 3, cs: OTHER_HAND }],
      pots: [{ id: 0, m: 2 * bet, uid: me }, { id: 1, m: 3_000, uid: OTHER.uid }] }]);
    const finished = await s.call(page, 'AloneLiengFullScreenGameView.finishThisGame', seq);
    await sleep(300);
    let t = await s.table(page);
    const otherSeat = t.players.find((p) => p.uid === OTHER.uid);
    s.check('702: each seat\'s chips (m) and my real money (rM) as given', Boolean(finished) && t.me.money === myAfter && t.me.real === rM && otherSeat.money === otherAfter,
      { me: t.me, other: otherSeat });
    s.check('…the other seat\'s cards turned up (cs)', JSON.stringify(otherSeat.cards) === JSON.stringify(OTHER_HAND), { cards: otherSeat.cards });
    const labels = (await s.calls(page, seq)).filter((c) => c.fn === 'AlonePokerPlayerView.showTextFx').map((c) => ({ uid: c.uid, text: c.text, win: c.win }));
    s.check('…each hand labelled from rh: 11 "Liêng", 3 "3 Điểm"', labels.some((l) => l.uid === me && l.text === 'Liêng' && l.win) && labels.some((l) => l.uid === OTHER.uid && l.text === '3 Điểm' && !l.win),
      { labels });
    const wins = (await s.calls(page, seq)).filter((c) => c.fn === 'AlonePokerPlayerView.runWinAction').map((c) => c.uid);
    s.check('…the win\'s animation for mX > 0 alone', JSON.stringify(wins) === JSON.stringify([me]), { wins });
    const pots = await s.call(page, 'AloneLiengFullScreenGameView.updatePots', seq);
    s.check('…the pots taken (updatePots with the round\'s end)', Boolean(pots));
    await s.shot(page, 'result');

    // tfeg later: the table waits again (BBG:1191-1192).
    const waited = await s.call(page, 'AloneLiengFullScreenGameView.handlePendingPlayers', seq, () => true, table.resultMs + 5_000);
    t = await s.table(page);
    s.measure('702 sent → the table waits again (ms)', waited ? waited.at - sentAt : null);
    s.check('tfeg after the 702 the table waits again, the hands cleared', Boolean(waited) && Math.abs(waited.at - sentAt - table.resultMs) < 1_000 && t.state === 'WAITING'
      && t.players.every((p) => p.cards.length === 0), { afterMs: waited ? waited.at - sentAt : null, state: t.state });
    s.check('…with chips enough, no buy-in popup', !(await s.bookRoom(page))?.open);

    // A round I lose with less than the stake left: the popup by itself, its OK a 699 {m}.
    world.table.seat(OTHER.uid).chips = 40_000;
    await round(s, page, me, { bet: 2 * table.stake });
    const left = 500;
    const seq2 = await s.seq(page);
    world.endRound();
    world.table.seat(me).chips = left;
    world.toTable([5, { cmd: 702,
      fP: { uid: OTHER.uid, pS: 2, cb: 2 * table.stake, m: 50_000, mX: 2 * table.stake, rM: 0, rh: 3, cs: OTHER_HAND },
      ps: [{ uid: me, mX: -2 * table.stake, m: left, rM, rh: 11, cs: MY_HAND }],
      pots: [{ id: 0, m: 4 * table.stake, uid: OTHER.uid }] }]);
    const offered = await s.call(page, 'AloneBookRoomView.showIngame', seq2, () => true, table.resultMs + 5_000);
    s.check('less than the stake left: tfeg later the buy-in popup by itself, mMBI to MMBI', Boolean(offered) && offered.min === table.minBuyIn && offered.max === table.maxBuyIn
      && offered.step === table.stake, { offered });
    await sleep(800);
    const choice = (await s.bookRoom(page)).choice;
    const before = world.front.wire.length;
    if (!(await s.tap(page, 'book-ok'))) throw new Error('the popup\'s OK takes no tap');
    const bought = await world.sentRoom(699, 10_000, before);
    s.check('its OK sends 699 {m}, m the popup\'s choice', bought.frame[3].m === choice, { frame: bought.frame, choice });
    const topped = await s.waitTable(page, (tt, m) => tt.me.money === m, left + choice);
    s.check('699\'s answer: the seat\'s chips, the top-up added', topped, { me: (await s.table(page)).me });
  },
};
