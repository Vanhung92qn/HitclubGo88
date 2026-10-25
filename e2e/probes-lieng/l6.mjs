// L6 (docs/HOP-DONG-LIENG.md §4.3, §7.6, §9.2): back into a round. The socket of a seat in turn dropped; the client comes
// back on the table server's path by itself; 100 with lr makes it JoinRoom (BBG:312-320); 202 gS 4 re 1 rebuilds the
// round: its own cards (its row's cs), the seat in turn (pS 6) with a clock of rmT, the table's bet (mb), the other seats'
// shown cards (fc), and its own buttons — and it buys in no more (re). The raise button follows the row's rM: rM 0 hides
// TỐ although the seat has chips (BBG:917) — what rM must therefore be is the contract's question §9.2.
import { card } from '../stub/lieng-world.mjs';
import { sent, sleep } from './lib.mjs';

const OTHER = { uid: 'b7', dn: 'banchoi07', chips: 40_000 };
const MY_HAND = [card(5, 0), card(5, 1), card(9, 2)];
const OTHERS_CARD = card(11, 3);

export default {
  id: 'L6',
  title: 'a dropped seat comes back: 202 re:1 rebuilds its cards, its turn (pS 6, rmT), the shown cards; rM 0 hides TỐ',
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
    world.open(OTHER.uid);
    world.show(OTHER.uid, [OTHERS_CARD]);
    world.act(OTHER.uid, 3, table.stake, me);
    await s.waitTable(page, (t) => t.buttons.check);

    // The seat's socket dropped; rM 0 in the snapshot it gets back.
    table.seat(me).realMoney = 0;
    const from = world.front.wire.length;
    const seq = await s.seq(page);
    const droppedAt = Date.now();
    table.seat(me).bound.cut();
    const join = await world.until((w) => w.direction === 'in' && w.frame?.[0] === 3 && w.path === s.socketPath(table.slot), 30_000, 'JoinRoom on the table server', from);
    s.measure('socket dropped → JoinRoom again (ms)', join.atMs - droppedAt);
    const rebuilt = await s.call(page, 'AloneLiengFullScreenGameView.reconnectLastGame', seq);
    await sleep(600);
    let t = await s.table(page);
    const clocks = (await s.calls(page, seq)).filter((c) => c.fn === 'AlonePokerPlayerView.startCountDown' && c.uid === me).map((c) => Math.round(c.seconds * 10) / 10);
    s.check('100 with lr: the client JoinRooms the table again by itself', join.frame[2] === table.rid, { frame: join.frame });
    s.check('202 re 1: its own cards back, in the order sent', Boolean(rebuilt) && JSON.stringify(t.hand) === JSON.stringify(MY_HAND), { hand: t.hand });
    s.check('…its turn back (pS 6): a clock of 1 s (PPV:155), then of rmT', clocks[0] === 1 && clocks.some((c) => c > 15 && c < 20) && t.me.clock, { clocks });
    await sleep(1_500);
    // The client's own fault (contract §13): the 1 s clock's tween is left running and puts the rmT clock out.
    s.check('…whose tween then puts the rmT clock out after ~1 s — the turn and its buttons stay', !(await s.table(page)).me.clock && (await s.table(page)).buttons.check);
    s.check('…the table\'s bet, the other seat\'s shown card', t.maxBet === table.stake && t.players.find((p) => p.uid === OTHER.uid)?.cards.includes(OTHERS_CARD),
      { maxBet: t.maxBet, other: t.players.find((p) => p.uid === OTHER.uid) });
    s.check('…XEM and ÚP for its turn — and with rM 0, no TỐ although it has chips', t.buttons.check && t.buttons.fold && !t.buttons.raise && t.me.money > 0 && t.me.real === 0,
      { buttons: t.buttons, me: t.me });
    s.check('…and it buys in no more (re)', !sent(world, from).some((w) => w.frame[0] === 5 && w.frame[3]?.cmd === 699));
    await s.shot(page, 'resumed-rM-0');

    // The same snapshot with rM above 0: TỐ is back.
    table.seat(me).realMoney = 1_000_000;
    world.toSeat(me, table.snapshot(me));
    await sleep(1_500);
    t = await s.table(page);
    s.check('the same 202 with rM above 0: TỐ is there', t.buttons.raise && t.buttons.check && t.me.real === 1_000_000, { buttons: t.buttons, me: t.me });
  },
};
