// P7 (docs/HOP-DONG-POKER.md §4): back into a round, and watching one. The socket of a seat in turn dropped; the client
// comes back on the table server's path by itself; 100 with lr makes it JoinRoom (BBG:312-320); 202 gS 4 re 1 rebuilds the
// round: its own cards (its row's cs), the board turned so far (cmc, drawn with no animation: PMM:120), the marks from D /
// sb / bb as STRINGS, the pots, the street's bets (cb) and the table's (mb), the seat in turn (pS 6) with a clock of rmT and
// its buttons — and it buys in no more (re). A player who comes in while the round runs gets what the frame can tell a
// watcher (gS 4, no re: no board, no marks, no pots, chips as at the deal — §4.3): it watches and buys in by itself (PMM:133);
// the next 753 carries the whole board, and the watcher draws all of it.
import { card } from '../stub/poker-world.mjs';
import { sent, sleep } from './lib.mjs';

const OTHER = { uid: 'c4', dn: 'banchoi13', chips: 100_000 };
const MY_HAND = [card(5, 0), card(5, 1)];                      // 5♠ 5♣
const FLOP = [card(5, 2), card(10, 3), card(13, 0)];           // 5♦ 10♥ K♠
const TURN = [card(3, 1)];                                      // 3♣

export default {
  id: 'P7',
  title: 'a dropped seat comes back: 202 re:1 rebuilds its cards, the board, the marks, the pots, its turn; a watcher sees the board at the next 753',
  async run(s) {
    const world = s.world;
    const table = world.table;
    const b = table.stake;
    const { page, player } = await s.playerAtTable();
    const me = player.uid;
    world.join(OTHER);
    world.setReady(OTHER.uid);
    await s.waitTable(page, (t) => t.players.length === 2);
    world.deal({ hands: { [me]: MY_HAND }, dealer: OTHER.uid, smallBlind: OTHER.uid, bigBlind: me, first: OTHER.uid });
    await s.waitTable(page, (t) => t.hand.length === 2 && t.hand[0] !== -1);
    await sleep(2_000);
    world.act(OTHER.uid, 2, 2 * b, me);
    world.street({ closing: { uid: me, pS: 3, bet: 2 * b }, cards: FLOP, next: me, pots: [{ id: 0, m: 4 * b }] });
    await sleep(1_500);
    world.act(me, 3, 0, OTHER.uid);
    world.act(OTHER.uid, 4, 3 * b, me);
    await s.waitTable(page, (t) => t.buttons.call);

    // The seat's socket dropped while it is its turn.
    const from = world.front.wire.length;
    const seq = await s.seq(page);
    const droppedAt = Date.now();
    table.seat(me).bound.cut();
    const join = await world.until((w) => w.direction === 'in' && w.frame?.[0] === 3 && w.path === s.socketPath(table.slot), 30_000, 'JoinRoom on the table server', from);
    s.measure('socket dropped → JoinRoom again (ms)', join.atMs - droppedAt);
    const rebuilt = await s.call(page, 'AlonePokerFullScreenGameView.reconnectLastGame', seq);
    await sleep(600);
    let t = await s.table(page);
    const calls = await s.calls(page, seq);
    s.check('100 with lr: the client JoinRooms the table again by itself', join.frame[2] === table.rid, { frame: join.frame });
    s.check('202 re 1: its own cards back, in the order sent', Boolean(rebuilt) && JSON.stringify(t.hand) === JSON.stringify(MY_HAND), { hand: t.hand });
    const drawn = calls.find((c) => c.fn === 'AlonePokerFullScreenGameView.newTurnRound');
    s.check('…the board turned so far (cmc), drawn with no animation', JSON.stringify(t.board) === JSON.stringify(FLOP) && drawn?.animate === false,
      { board: t.board, drawn });
    const other = t.players.find((p) => p.uid === OTHER.uid);
    s.check('…the marks from D / sb / bb as strings: the dealer who is the small blind shows SB, this seat BB', t.me.mark === 'BB' && other?.mark === 'SB',
      { me: t.me.mark, other: other?.mark });
    s.check('…the pots', JSON.stringify(t.pots) === JSON.stringify([{ id: 0, money: 4 * b }]), { pots: t.pots });
    s.check('…the street\'s bets (cb) and the table\'s (mb)', other?.bet === 3 * b && t.me.bet === 0 && t.maxBet === 3 * b && other.money === table.seat(OTHER.uid).chips,
      { me: t.me, other, maxBet: t.maxBet });
    const clocks = calls.filter((c) => c.fn === 'AlonePokerPlayerView.startCountDown' && c.uid === me).map((c) => Math.round(c.seconds * 10) / 10);
    s.check('…its turn back (pS 6): a clock of 1 s (PPV:155), then of rmT; THEO "3K", TỐ, ÚP', clocks[0] === 1 && clocks.some((c) => c > 15 && c <= 20)
      && t.buttons.call && t.callLabel === '3K' && t.buttons.raise && t.buttons.fold && !t.buttons.check, { clocks, buttons: t.buttons, label: t.callLabel });
    s.check('…and it buys in no more (re)', !sent(world, from).some((w) => w.frame[0] === 5 && w.frame[3]?.cmd === 699));
    await s.shot(page, 'resumed');

    // Someone comes in while the round runs: the frame's 202 for a watcher.
    const { page: watcherPage, player: watcher } = await s.playerAtList();
    const fromWatcher = world.front.wire.length;
    await s.sitDown(watcherPage);
    const bought = await world.sentRoom(699, 10_000, fromWatcher).catch(() => null);
    await sleep(800);
    let w = await s.table(watcherPage);
    const dealtSeats = w.players.filter((p) => p.uid === me || p.uid === OTHER.uid);
    s.check('a watcher\'s 202 (gS 4, no re): it watches and buys in by itself (699, PMM:133)', w.state === 'VIEWING' && Boolean(bought)
      && bought.socket === table.seat(watcher.uid).bound.id, { state: w.state, bought: bought?.frame ?? null });
    s.check('…with no board, no marks, no pots — what the frame cannot tell it (§4.3)', w.board.length === 0 && w.pots.length === 0 && dealtSeats.every((p) => p.mark === null),
      { board: w.board, pots: w.pots, marks: dealtSeats.map((p) => p.mark) });
    s.check('…each seat dealt in at its chips of the deal, no bet', dealtSeats.length === 2 && dealtSeats.every((p) => p.bet === 0 && p.money === table.seat(p.uid).chipsAtDeal),
      { seats: dealtSeats });
    await s.shot(watcherPage, 'watcher');

    // The next street: its 753 carries the whole board — the watcher draws all of it, the resumed seat the new card.
    world.street({ closing: { uid: me, pS: 2, bet: 3 * b }, cards: TURN, next: me, pots: [{ id: 0, m: 10 * b }] });
    await sleep(2_000);
    w = await s.table(watcherPage);
    t = await s.table(page);
    s.check('the next 753: the watcher draws the whole board, the pots too', JSON.stringify(w.board) === JSON.stringify([...FLOP, ...TURN])
      && JSON.stringify(w.pots) === JSON.stringify([{ id: 0, money: 10 * b }]), { board: w.board, pots: w.pots });
    s.check('…the resumed seat adds the new card alone', JSON.stringify(t.board) === JSON.stringify([...FLOP, ...TURN]), { board: t.board });
    await s.shot(watcherPage, 'watcher-turn');
  },
};
