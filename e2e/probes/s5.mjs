// S5 (docs/THIET-KE-P6.md §4.4 "a table that follows to the new colour", work for later; §9): a cmd 100 that nobody
// asked for arrives in the middle of a table, with lr naming ANOTHER slot. Does the client move — close the socket of
// slot 1, open slot 2's with the same token, log in, JoinRoom — and is the table there again, waiting or mid-round?
// Control: lr names a slot that servers[] does not list.
import { card, frames } from '../stub/tienlen-world.mjs';
import { sleep, sent } from './lib.mjs';

const H = { uid: 'h1', dn: 'chuban01' };
const STAYS_MS = 3_000;

export default {
  id: 'S5',
  title: 'cmd 100 with lr naming another slot, in the middle of a table: the client moves to that slot and the table is there again',
  async run(s) {
    const world = s.world;
    // The table "moves": the stub takes its JoinRoom on slot 2's path from now on, and tells the seat so on slot 1's socket.
    const moveToSlot2 = async (page, me) => {
      const seat = world.table.seat(me);
      const old = seat.bound;
      const seq = await s.seq(page);
      const from = world.front.wire.length;
      world.table.slot = 2;
      const sentAt = Date.now();
      old.send(frames.userInfo(old.player, { rid: world.table.rid, sid: 2, gid: world.table.gid }));
      const second = await world.until((w) => w.direction === 'out' && w.path === s.socketPath(2) && w.frame?.[1]?.cmd === 202
        && world.front.wire.slice(from).filter((x) => x.direction === 'out' && x.path === s.socketPath(2) && x.frame?.[1]?.cmd === 202).length >= 2,
      20_000, 'the second 202 on slot 2', from).catch(() => null);
      await sleep(600);
      const wire = world.front.wire.slice(from);
      const calls = await s.calls(page, seq);
      const cleared = calls.find((c) => c.fn === 'TienLenFullScreenGameView.initUI');
      const drawn = calls.filter((c) => c.fn === 'TienLenFullScreenGameView.handleMessage' && c.cmd === 202);
      return {
        old, sentAt, second,
        joinRooms: wire.filter((w) => w.direction === 'in' && w.frame?.[0] === 3).map((w) => ({ path: w.path, rid: w.frame[2] })),
        logIns: wire.filter((w) => w.direction === 'in' && w.frame?.[0] === 1).map((w) => w.path),
        oldClosedBy: old.closedBy, oldClosedAfterMs: old.closedAt ? old.closedAt - sentAt : null,
        blankMs: cleared && drawn.length > 0 ? drawn[0].at - cleared.at : null,
        backAfterMs: drawn.length > 0 ? drawn[0].at - sentAt : null,
        snapshotsTaken: drawn.length,
        overlayShown: calls.some((c) => c.fn === 'GamePlayManager.joinRoom' && c.sid === 2),
      };
    };

    // ---- at a waiting table ---------------------------------------------------------------------------------------------------
    world.join(H);
    const { page, player } = await s.playerAtTable({ seats: 2 });
    const me = player.uid;
    let t = await s.table(page);
    s.check('seated on slot 1: the table\'s label reads serverId then roomId', t.label.startsWith(`Bàn: 1${world.table.rid} `), t.label);
    let moved = await moveToSlot2(page, me);
    t = await s.table(page);
    let look = await s.look(page);
    s.measure('S5.waiting: the move to slot 2', { backAfterMs: moved.backAfterMs, blankMs: moved.blankMs, oldClosedAfterMs: moved.oldClosedAfterMs, joinRooms: moved.joinRooms, snapshotsTaken: moved.snapshotsTaken });
    s.check('waiting: the client closes slot 1\'s socket itself, logs in on slot 2\'s path and sends JoinRoom for the room there — twice (once on [1,true], once on slot 2\'s own cmd 100)',
      moved.oldClosedBy === 'client' && moved.logIns.join() === s.socketPath(2) && moved.joinRooms.length === 2 && moved.joinRooms.every((j) => j.path === s.socketPath(2) && j.rid === world.table.rid),
      { oldClosedBy: moved.oldClosedBy, logIns: moved.logIns, joinRooms: moved.joinRooms });
    s.check('waiting: the table is there again on slot 2 — same seats, WAITING, SẴN SÀNG up, no overlay left, the label now reads slot 2',
      look.scene === 'tlmn' && !look.overlay && t.state === 'WAITING' && t.buttons.ready && t.others[0].uid === H.uid && t.others[0].owner && t.label.startsWith(`Bàn: 2${world.table.rid} `),
      { scene: look.scene, overlay: look.overlay, state: t.state, buttons: t.buttons, label: t.label });
    await s.shot(page, 'waiting-moved');
    let from = world.front.wire.length;
    await s.ready(page);
    s.check('waiting: after the move the seat works on slot 2 (SẴN SÀNG sends cmd 5 there)', sent(world, from).some((w) => w.path === s.socketPath(2) && w.frame[0] === 5 && w.frame[3]?.cmd === 5),
      sent(world, from).map((w) => [w.path, w.frame]));

    // ---- in the middle of a round ---------------------------------------------------------------------------------------------
    await s.seatAgain(page, player, (w) => { w.table.slot = 1; w.join(H); }, { seats: 2 });
    await s.ready(page);
    await s.deal(page, player, { first: H.uid });
    world.play(H.uid, [card(9, 3)], me);
    await s.waitTable(page, (tt) => tt.onTable.length === 1 && tt.buttons.play);
    moved = await moveToSlot2(page, me);
    t = await s.table(page);
    look = await s.look(page);
    s.measure('S5.mid-round: the move to slot 2', { backAfterMs: moved.backAfterMs, blankMs: moved.blankMs, oldClosedAfterMs: moved.oldClosedAfterMs, joinRooms: moved.joinRooms, snapshotsTaken: moved.snapshotsTaken });
    s.check('mid-round: the same move (slot 1 closed by the client, LogIn and two JoinRooms on slot 2)',
      moved.oldClosedBy === 'client' && moved.logIns.join() === s.socketPath(2) && moved.joinRooms.length === 2, { oldClosedBy: moved.oldClosedBy, logIns: moved.logIns, joinRooms: moved.joinRooms });
    s.check('mid-round: the round is drawn again from slot 2\'s 202 re:1 (taken twice): PLAYING, my 13 cards once, 12 backs opposite, the card on the table, my turn with both buttons',
      look.scene === 'tlmn' && !look.overlay && t.state === 'PLAYING' && t.hand.length === 13 && t.others[0].cards === 12 && JSON.stringify(t.onTable) === JSON.stringify([card(9, 3)])
        && t.me.clock && t.buttons.play && t.buttons.pass && moved.snapshotsTaken === 2,
      { state: t.state, hand: t.hand.length, other: t.others[0].cards, onTable: t.onTable, buttons: t.buttons, clock: t.me.clock, snapshotsTaken: moved.snapshotsTaken });
    await s.shot(page, 'mid-round-moved');
    from = world.front.wire.length;
    await s.tap(page, 'pass');
    await world.until((w) => w.direction === 'in' && w.frame?.[0] === 5 && w.frame[3]?.cmd === 254, 5_000, 'cmd 254', from).catch(() => null);
    s.check('mid-round: after the move BỎ LƯỢT sends cmd 254 on slot 2', sent(world, from).some((w) => w.path === s.socketPath(2) && w.frame[3]?.cmd === 254), sent(world, from).map((w) => [w.path, w.frame]));

    // ---- control: lr names a slot servers[] does not list -----------------------------------------------------------------------
    await s.seatAgain(page, player, (w) => { w.table.slot = 1; w.join(H); }, { seats: 2 });
    const seat = world.table.seat(me);
    from = world.front.wire.length;
    const consoleFrom = s.console.length;
    seat.bound.send(frames.userInfo(seat.bound.player, { rid: world.table.rid, sid: 7, gid: world.table.gid }));
    await sleep(STAYS_MS);
    t = await s.table(page);
    look = await s.look(page);
    const said = s.console.slice(consoleFrom).filter((c) => c.text.includes('no server found')).map((c) => c.text);
    s.check('control (lr names slot 7, not in servers[]): nothing moves — slot 1\'s socket stays open, the table stays as it was, nothing is sent; the console says "no server found"',
      seat.bound !== null && seat.bound.open && look.scene === 'tlmn' && t.state === 'WAITING' && t.buttons.ready && !t.me.empty && sent(world, from).length === 0 && said.length === 1,
      { open: seat.bound?.open, scene: look.scene, state: t.state, sent: sent(world, from).map((w) => w.frame), console: said });
  },
};
