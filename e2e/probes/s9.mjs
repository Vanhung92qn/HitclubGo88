// S9 (docs/THIET-KE-P6.md §5.10, §5.12, §9): why the design does not use reason 3 ("leave after the round"), and what
// the client's old end-of-round timer does after a reconnect.
//   a. [4,true,0,0,3,text] mid-round, then the 252, nothing else: the client leaves when its result phase ends.
//   b. The same, with a 202 inside the result phase: expected — the leave is cancelled.
//   c. No reason 3: the socket drops inside the result phase, the client reconnects, and the answer to its JoinRoom is
//      HELD until after the old timer has fired. Does the timer send anything on the new socket before the 202 — a
//      cmd 5 ("Tự Động Sẵn Sàng" on), a LeaveRoom (the player had asked to leave after the round)?
// The control of b is a: the same frames without the 202.
import { card, frames } from '../stub/tienlen-world.mjs';
import { departure, endRound, sleep, sent } from './lib.mjs';

const H = { uid: 'h1', dn: 'chuban01' };
const TEXT = 'Bạn đã rời bàn vì không thao tác trong ván vừa rồi.';
const WILL_LEAVE = 'Bạn sẽ rời phòng khi kết thúc ván.';      // CardGameOptionsPopup.ts:112-121
const RESULT_MS = 5000;

export default {
  id: 'S9',
  title: 'reason 3, then a 202 or a reconnect in the result phase; and what the old end-of-round timer sends on a new socket before its 202',
  async run(s) {
    const world = s.world;
    const arrange = (w) => { w.join(H); w.table.resultMs = RESULT_MS; };
    const midRound = async (page, player) => {
      await s.ready(page);
      await s.deal(page, player, { first: H.uid });
      world.play(H.uid, [card(9, 3)], player.uid);
      await s.waitTable(page, (tt) => tt.onTable.length === 1 && tt.buttons.play);
    };
    const tellReason3 = async (page, me) => {
      const seq = await s.seq(page);
      const from = world.front.wire.length;
      world.toSeat(me, frames.left(TEXT, 3));
      await s.call(page, 'TienLenFullScreenGameView.handleLeaveRoomResponse', seq);
      await sleep(1500);
      const t = await s.table(page);
      const look = await s.look(page);
      return { scene: look.scene, state: t.state, forceKick: t.forceKick, toast: look.toast?.on ? look.toast.text : null, sent: sent(world, from).map((w) => w.frame) };
    };

    // ---- a. reason 3, the 252, nothing else -----------------------------------------------------------------------------------
    arrange(world);
    const { page, player } = await s.playerAtTable({ seats: 2 });
    const me = player.uid;
    await midRound(page, player);
    let told = await tellReason3(page, me);
    s.check('a: reason 3 taken mid-round changes nothing to see — still at the table, PLAYING, no toast, nothing sent; only the flag forceKick is set',
      told.scene === 'tlmn' && told.state === 'PLAYING' && told.forceKick === true && told.toast === null && told.sent.length === 0, told);
    let seq = await s.seq(page);
    let from = world.front.wire.length;
    let socket = world.table.seat(me).bound;
    let endedAt = Date.now();
    endRound(world, { winner: H.uid, lastPlay: [card(11, 3)] });
    let got = await departure(s, page, { sentAt: endedAt, from, seq, socket, text: TEXT });
    let leftAt = got.calls.find((c) => c.fn === 'TienLenFullScreenGameView.leaveRoom');
    s.measure('S9.a reason 3 then the 252', { leftAfterMs: leftAt ? leftAt.at - endedAt : null, listAfterMs: got.listAfterMs, toastReadableMs: got.read.readableMs, sent: got.sent });
    s.check('a: tfeg after the 252 (5000-5600 ms) the client leaves by itself for the table list — WITHOUT sending LeaveRoom: the server is not told',
      leftAt !== undefined && leftAt.at - endedAt >= 5000 && leftAt.at - endedAt <= 5600 && got.scenes.join() === 'tlmn,scene_tableView' && !got.sent.some((x) => x.frame === 4),
      { leftAfterMs: leftAt ? leftAt.at - endedAt : null, scenes: got.scenes, sent: got.sent });
    s.check('a: the text of the reason-3 frame is the toast on the table list, readable for 2 s', got.read.readableMs >= 1900 && got.read.onScenes.join() === 'scene_tableView', got.read);
    // The stub still holds the seat (nobody told it), so the lobby login's cmd 100 carries lr: on the table list it is ignored.
    const lobby100 = world.front.wire.slice(from).find((w) => w.direction === 'out' && w.path === s.socketPath(0) && w.frame?.[1]?.cmd === 100);
    s.check('a: the cmd 100 of the lobby login that follows carries lr (the seat is still held) — on the table list the client ignores it: no JoinRoom',
      Boolean(lobby100 && lobby100.frame[1].lr) && !got.sent.some((x) => x.frame === 3), { lr: lobby100?.frame[1].lr ?? null, sent: got.sent });

    // ---- b. reason 3, the 252, and a 202 two seconds into the result phase -----------------------------------------------------
    await s.atList(page);
    await s.seatAgain(page, player, arrange, { seats: 2 });
    await midRound(page, player);
    told = await tellReason3(page, me);
    endedAt = Date.now();
    endRound(world, { winner: H.uid, lastPlay: [card(11, 3)] });
    await sleep(2000);
    world.snapshotTo(world.table.seat(me));
    await sleep(RESULT_MS + 500);
    let t = await s.table(page);
    let look = await s.look(page);
    s.check('b: with a 202 inside the result phase the leave does NOT happen when the phase ends — still at the table 2.5 s later, WAITING, SẴN SÀNG up',
      look.scene === 'tlmn' && t.state === 'WAITING' && t.buttons.ready, { scene: look.scene, state: t.state, buttons: t.buttons, forceKick: t.forceKick });
    s.check('b: …but the flag is still set: the leave is put off, not cancelled', t.forceKick === true, { forceKick: t.forceKick });
    await s.shot(page, 'b-still-seated');
    await midRound(page, player);
    seq = await s.seq(page);
    from = world.front.wire.length;
    socket = world.table.seat(me).bound;
    endedAt = Date.now();
    endRound(world, { winner: H.uid, lastPlay: [card(11, 3)] });
    got = await departure(s, page, { sentAt: endedAt, from, seq, socket, text: null, quietMs: RESULT_MS + 4000 });
    leftAt = got.calls.find((c) => c.fn === 'TienLenFullScreenGameView.leaveRoom');
    s.measure('S9.b the round after: does the put-off leave fire?', { leftAfterMs: leftAt ? leftAt.at - endedAt : null, scenes: got.scenes, sent: got.sent });
    s.check('b: it fires at the end of the NEXT round — the client leaves for the table list tfeg after that round\'s 252, again without LeaveRoom',
      leftAt !== undefined && leftAt.at - endedAt >= 5000 && leftAt.at - endedAt <= 5600 && got.scenes.join() === 'tlmn,scene_tableView' && !got.sent.some((x) => x.frame === 4),
      { leftAfterMs: leftAt ? leftAt.at - endedAt : null, scenes: got.scenes, sent: got.sent });

    await s.atList(page);

    // ---- b2. reason 3, the 252, and a reconnect inside the result phase, its JoinRoom answered at once -------------------------
    await s.seatAgain(page, player, arrange, { seats: 2 });
    await midRound(page, player);
    told = await tellReason3(page, me);
    endedAt = Date.now();
    endRound(world, { winner: H.uid, lastPlay: [card(11, 3)] });
    await sleep(1000);
    seq = await s.seq(page);
    world.table.seat(me).bound.cut();
    await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (call) => call.cmd === 202, 10_000);
    await sleep(Math.max(0, endedAt + RESULT_MS + 2500 - Date.now()));
    t = await s.table(page);
    look = await s.look(page);
    s.check('b2: a reconnect inside the result phase CANCELS the leave: [1,true] clears the flag and the 202 that follows stops the timer — still at the table, WAITING, forceKick off',
      look.scene === 'tlmn' && t.state === 'WAITING' && t.buttons.ready && t.forceKick === false, { scene: look.scene, state: t.state, forceKick: t.forceKick });
    await midRound(page, player);
    endRound(world, { winner: H.uid, lastPlay: [card(11, 3)] });
    await sleep(RESULT_MS + 3000);
    t = await s.table(page);
    look = await s.look(page);
    s.check('b2: …for good: the round after ends with the client still at the table', look.scene === 'tlmn' && t !== null && t.state === 'WAITING', { scene: look.scene, state: t?.state });

    // ---- c. a reconnect inside the result phase, the JoinRoom's answer held past the old timer ---------------------------------
    // Returns what the page shows and what the new socket was sent, one second after the old timer was due.
    const heldRejoin = async (prepare) => {
      await s.seatAgain(page, player, arrange, { seats: 2 });
      if (prepare.before) await prepare.before();
      await midRound(page, player);
      if (prepare.during) await prepare.during();
      const held = { connection: null, rid: null };
      // The stub's rule for a room command from a socket that is not the seat's (close it, 1012) is off here: this case is
      // about what the client SENDS on a socket whose JoinRoom has not been answered yet.
      world.auto.closeUnboundCommand = false;
      world.script.onJoinRoom = (connection, rid) => {
        world.script.onJoinRoom = null;
        Object.assign(held, { connection, rid });
        return true;
      };
      const ended = Date.now();
      endRound(world, { winner: H.uid, lastPlay: [card(11, 3)] });
      await sleep(1000);
      const wireFrom = world.front.wire.length;
      const before = await s.seq(page);
      world.table.seat(me).bound.cut();
      await world.until((w) => w.direction === 'in' && w.frame?.[0] === 3, 10_000, 'JoinRoom on the new socket', wireFrom);
      const joinAt = Date.now();
      await sleep(Math.max(0, ended + RESULT_MS + 1000 - Date.now()));
      const tt = await s.table(page);
      const seen = await s.look(page);
      const frames5 = sent(world, wireFrom).map((w) => (w.frame[0] === 6 ? `6:${w.frame[3]?.cmd}` : w.frame[0] === 5 ? `5:${w.frame[3]?.cmd}` : w.frame[0]));
      const fired = (await s.calls(page, before)).filter((c) => ['TienLenFullScreenGameView.prepareNewGame', 'TienLenFullScreenGameView.leaveRoom', 'TienLenFullScreenGameView.sendReady'].includes(c.fn))
        .map((c) => ({ fn: c.fn.split('.')[1], afterEndMs: c.at - ended }));
      return { held, ended, wireFrom, rejoinedAfterEndMs: joinAt - ended, scene: seen.scene, overlay: seen.overlay, state: tt ? tt.state : null, blank: tt ? tt.me.empty : null,
        buttons: tt ? tt.buttons : null, sent: frames5, fired };
    };

    // c0: reason 3 had been taken mid-round (the case as expected in docs/soat/p6/phep-thu-client.md)
    let c = await heldRejoin({ during: async () => { await tellReason3(page, me); } });
    s.measure('S9.c0 reconnect in the result phase, JoinRoom held (after reason 3)', { rejoinedAfterEndMs: c.rejoinedAfterEndMs, sent: c.sent, fired: c.fired, state: c.state, blank: c.blank });
    s.check('c0 (after reason 3): [1,true] has cleared the flag, so the old timer does not leave — it fires prepareNewGame on the emptied table; nothing sent but the LogIn and the JoinRoom',
      c.scene === 'tlmn' && c.blank === true && c.sent.join() === '1,3' && c.fired.some((f) => f.fn === 'prepareNewGame' && f.afterEndMs >= 5000) && !c.fired.some((f) => f.fn === 'leaveRoom'),
      { scene: c.scene, blank: c.blank, sent: c.sent, fired: c.fired });
    world.joinRoom(c.held.connection, c.held.rid, '');
    await s.waitTable(page, (tt) => !tt.me.empty, null, 10_000);

    // c1: nothing special
    c = await heldRejoin({});
    s.measure('S9.c1 reconnect in the result phase, JoinRoom held (plain)', { rejoinedAfterEndMs: c.rejoinedAfterEndMs, sent: c.sent, fired: c.fired, state: c.state, blank: c.blank, buttons: c.buttons });
    s.check('c1: the old end-of-round timer survives [1,true] and fires on the emptied table: WAITING, SẴN SÀNG up over a table with nobody on it; nothing sent but the LogIn and the JoinRoom',
      c.scene === 'tlmn' && c.blank === true && c.state === 'WAITING' && c.buttons.ready && c.sent.join() === '1,3' && c.fired.some((f) => f.fn === 'prepareNewGame' && f.afterEndMs >= 5000),
      { state: c.state, blank: c.blank, buttons: c.buttons, sent: c.sent, fired: c.fired });
    await s.shot(page, 'c1-ready-on-empty-table');
    from = world.front.wire.length;
    await s.tap(page, 'ready');
    await sleep(600);
    s.check('c1: that SẴN SÀNG, tapped, sends [5,"Simms",rid,{cmd:5}] on the new socket BEFORE any 202',
      sent(world, from).length === 1 && sent(world, from)[0].frame[0] === 5 && sent(world, from)[0].frame[3]?.cmd === 5 && sent(world, from)[0].frame[2] === world.table.rid,
      sent(world, from).map((w) => w.frame));
    world.joinRoom(c.held.connection, c.held.rid, '');
    await s.waitTable(page, (tt) => !tt.me.empty && tt.state === 'WAITING', null, 10_000);
    t = await s.table(page);
    s.check('c1: the held JoinRoom answered at last, the 202 draws the waiting table', !t.me.empty && t.state === 'WAITING' && t.others[0].uid === H.uid, { state: t.state, buttons: t.buttons });

    // c2: "Tự Động Sẵn Sàng" on
    c = await heldRejoin({ before: async () => {
      await s.tap(page, 'menu');
      await sleep(600);
      await s.tap(page, 'auto-ready');
      await sleep(400);
      await s.tap(page, 'menu-close');
      await sleep(600);
    } });
    s.measure('S9.c2 reconnect in the result phase, JoinRoom held ("Tự Động Sẵn Sàng" on)', { rejoinedAfterEndMs: c.rejoinedAfterEndMs, sent: c.sent, fired: c.fired });
    s.check('c2 ("Tự Động Sẵn Sàng" on): the old timer sends cmd 5 by itself on the new socket, before any 202',
      c.sent.join() === '1,3,5:5' && c.fired.some((f) => f.fn === 'sendReady' && f.afterEndMs >= 5000), { sent: c.sent, fired: c.fired });
    world.joinRoom(c.held.connection, c.held.rid, '');
    await s.waitTable(page, (tt) => !tt.me.empty, null, 10_000);

    // c3: the player asked to leave after the round
    let asked = null;
    c = await heldRejoin({ during: async () => {
      await s.tap(page, 'menu');
      await sleep(600);
      const wireFrom = world.front.wire.length;
      await s.tap(page, 'leave');
      await sleep(700);
      const tt = await s.table(page);
      const seen = await s.look(page);
      asked = { leaveAfterRound: tt.leaveAfterRound, toast: seen.toast?.on ? seen.toast.text : null, sent: sent(world, wireFrom).map((w) => w.frame) };
      await s.tap(page, 'menu-close');
      await sleep(500);
    } });
    s.check('c3: the leave button, tapped mid-round, sends nothing: a toast says "Bạn sẽ rời phòng khi kết thúc ván." and the client keeps it to itself',
      asked.leaveAfterRound === true && asked.toast === WILL_LEAVE && asked.sent.length === 0, asked);
    s.measure('S9.c3 reconnect in the result phase, JoinRoom held (the player asked to leave after the round)', { rejoinedAfterEndMs: c.rejoinedAfterEndMs, sent: c.sent, fired: c.fired });
    s.check('c3: the old timer sends LeaveRoom ([4,"Simms",rid]) on the new socket, before any 202',
      c.sent.join() === '1,3,4' && c.fired.some((f) => f.fn === 'leaveRoom' && f.afterEndMs >= 5000), { sent: c.sent, fired: c.fired });
    const leftList = await s.atList(page, 15_000);
    s.check('c3: answered [4,true,0,0,0,""], the client goes to the table list', leftList && (await s.look(page)).scene === 'scene_tableView', { scene: (await s.look(page)).scene });
  },
};
