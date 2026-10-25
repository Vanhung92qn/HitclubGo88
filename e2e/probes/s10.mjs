// S10 (docs/THIET-KE-P6.md §5.9 "two tabs", §9): tab A holds a seat; a second tab B of the same browser (the same login)
// is opened. Does B walk into the table by itself and take the seat (the newest socket wins); is A left silent; and when
// A sends a room command and the server closes its socket with 1012, does A take the seat back — with no ping-pong as
// long as nobody taps?
// A browser hides the tab the player leaves and shows the one they go to. Playwright's Chromium never does; the probe
// fires the page's own visibilitychange where a player would switch tabs (page-probe.mjs), and says so in each step.
// Control: the server does NOT close A's socket on its command.
import { card } from '../stub/tienlen-world.mjs';
import { sleep, sent } from './lib.mjs';

const H = { uid: 'h1', dn: 'chuban01' };
const G = { uid: 'g2', dn: 'khach002' };
const QUIET_MS = 12_000;          // past a ping period and a quick reconnect: anything that would loop has looped

export default {
  id: 'S10',
  title: 'a second tab of a seated player walks into the table and takes the seat; the first tab is silent until it sends a command; no ping-pong',
  async run(s) {
    const world = s.world;
    const arrange = (w) => { w.join(H); };
    const bound = () => world.table.seat(String(world.table.players.find((p) => p.real).uid)).bound;
    const joinsSince = (from) => sent(world, from).filter((w) => w.frame[0] === 3).map((w) => w.path);
    // A second page of the same browser context: it logs in by itself with the stored login.
    const openTab = async () => {
      const page = await s.newPage();
      await page.goto(s.pageUrl, { waitUntil: 'commit' });
      return page;
    };
    const atTable = (page, timeoutMs = 120_000) => s.waitTable(page, (t) => t.shown && !t.me.empty, null, timeoutMs);

    // ---- 1. two windows side by side, a waiting table (no tab is ever hidden) ---------------------------------------------------
    arrange(world);
    const { page: a, player } = await s.playerAtTable({ seats: 4 });
    const me = player.uid;
    const socketA = bound();
    let from = world.front.wire.length;
    const b = await openTab();
    const bSeated = await atTable(b);
    await sleep(800);
    const socketB = bound();
    let tb = await s.table(b);
    const lobby100 = world.front.wire.slice(from).find((w) => w.direction === 'out' && w.path === s.socketPath(0) && w.frame?.[1]?.cmd === 100);
    const bScenes = [...new Set((await s.samples(b)).map((x) => x.scene))].filter(Boolean);
    s.measure('S10.1 the second tab', { scenes: bScenes, lr: lobby100?.frame[1].lr ?? null, joinRooms: joinsSince(from) });
    s.check('1: tab B, opened while A is seated, gets cmd 100 with lr on its lobby login and walks in by itself — lobby, the table list, JoinRoom on the slot\'s path, the table',
      bSeated && Boolean(lobby100?.frame[1].lr) && joinsSince(from).join() === s.socketPath(1) && bScenes.join() === 'web,game,scene_tableView,tlmn' && tb.state === 'WAITING' && tb.buttons.ready,
      { bSeated, lr: lobby100?.frame[1].lr ?? null, joinRooms: joinsSince(from), scenes: bScenes, state: tb?.state });
    s.check('1: the seat is B\'s socket now; A\'s socket is still open and was told nothing', socketB !== socketA && socketB.open && socketA.open
      && !world.front.wire.slice(from).some((w) => w.socket === socketA.id && w.direction === 'out' && w.frame?.[0] !== 6), { a: socketA.id, b: socketB.id });
    // Something happens at the table: only the bound socket hears of it.
    world.join(G);
    await s.waitTable(b, (t, uid) => t.others.some((o) => o.uid === uid), G.uid);
    from = world.front.wire.length;
    await sleep(QUIET_MS);
    let ta = await s.table(a);
    const pingsA = world.front.wire.slice(from).filter((w) => w.socket === socketA.id && w.direction === 'in' && w.frame?.[0] === 7).length;
    s.check('1: A is silent and stale — it still shows the table as it was (no second guest), goes on pinging its open socket, and nobody sends JoinRoom for 12 s: no ping-pong',
      ta.state === 'WAITING' && !ta.others.some((o) => o.uid === G.uid) && pingsA >= 2 && joinsSince(from).length === 0 && bound() === socketB,
      { aSees: ta.others.filter((o) => !o.empty).map((o) => o.uid), pingsA, joinRooms: joinsSince(from) });
    await s.shot(a, '1-a-stale');
    // A command from A: SẴN SÀNG.
    from = world.front.wire.length;
    let seq = await s.seq(a);
    const tappedAt = Date.now();
    await s.tap(a, 'ready');
    await s.call(a, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 202, 15_000);
    await sleep(600);
    ta = await s.table(a);
    const aSockets = await s.sockets(a);
    const closed = aSockets.find((x) => x.closedAt !== null && x.closedAt >= tappedAt);
    const backAt = (await s.calls(a, seq)).find((c) => c.fn === 'TienLenFullScreenGameView.handleMessage' && c.cmd === 202)?.at ?? null;
    s.measure('S10.1 A takes the seat back', { closeCodeReadByA: closed?.code ?? null, backAfterMs: backAt === null ? null : backAt - tappedAt, sent: sent(world, from).map((w) => (w.frame[0] === 5 ? `5:${w.frame[3]?.cmd}` : w.frame[0])) });
    s.check('1: A\'s SẴN SÀNG goes out as cmd 5 on its unbound socket; closed 1012 for it, A reconnects (0.5-2.5 s), gets lr, sends JoinRoom and holds the seat again — the table as it is now (the second guest shows)',
      closed !== undefined && closed.code === 1012 && bound() !== socketB && bound() !== socketA && bound().open && ta.others.some((o) => o.uid === G.uid)
        && sent(world, from).map((w) => w.frame[0]).join() === '5,1,3', { code: closed?.code, sent: sent(world, from).map((w) => w.frame[0]), aSees: ta.others.filter((o) => !o.empty).map((o) => o.uid) });
    s.check('1: the tap itself was lost with the socket: A is not ready, SẴN SÀNG is up again', !ta.me.ready && ta.buttons.ready, { buttons: ta.buttons, ready: ta.me.ready });
    from = world.front.wire.length;
    await sleep(QUIET_MS);
    tb = await s.table(b);
    s.check('1: now B is the silent one: 12 s with no JoinRoom from anyone, its socket open, its table stale',
      joinsSince(from).length === 0 && socketB.open && bound() !== socketB && tb.state === 'WAITING', { joinRooms: joinsSince(from), bOpen: socketB.open });

    // ---- control: the server does not close an unbound socket on its command ----------------------------------------------------
    world.auto.closeUnboundCommand = false;
    from = world.front.wire.length;
    await s.tap(b, 'ready');
    await sleep(4000);
    tb = await s.table(b);
    s.check('control (the unbound socket is not closed on its command): B\'s cmd 5 goes out and nothing comes of it — B stays stale, not ready, the seat stays A\'s',
      sent(world, from).map((w) => w.frame[0]).join() === '5' && socketB.open && bound() !== socketB && !tb.me.ready && tb.buttons.ready, { sent: sent(world, from).map((w) => w.frame[0]), buttons: tb.buttons });
    world.auto.closeUnboundCommand = true;

    // ---- 2. one window, two tabs — the tab left is hidden, the tab come back to is shown — at a waiting table -------------------
    // The seat is A's and the player is looking at A: B is hidden. Then the player goes to tab B.
    await s.hideTab(b);
    await sleep(500);
    from = world.front.wire.length;
    seq = await s.seq(b);
    await s.hideTab(a);
    await s.showTab(b);
    await s.waitFor(b, () => window.__p6.look().scene === 'scene_tableView', null, 15_000);
    await sleep(1500);
    let look = await s.look(b);
    let switched = sent(world, from).map((w) => (w.frame[0] === 6 ? `6:${w.frame[3]?.cmd}` : w.frame[0]));
    let answer = (await s.calls(b, seq)).find((c) => c.fn === 'TienLenFullScreenGameView.handleLeaveRoomResponse');
    s.measure('S10.2 a tab shown again at a waiting table whose seat is the other tab\'s', { sent: switched, answer: answer ? { ok: answer.ok, reason: answer.reason } : null, sceneAfter: look.scene });
    s.check('2: the tab the player comes back to (B: unbound, WAITING) sends LeaveRoom by itself; answered [4,true,0,0,0,""] — the seat is not touched — it lands on the table list',
      switched[0] === 4 && answer !== undefined && look.scene === 'scene_tableView' && world.table.seat(me) !== null && bound() !== socketB && bound().open,
      { sent: switched, scene: look.scene, seatHeld: world.table.seat(me) !== null });
    await s.atList(b);
    from = world.front.wire.length;
    await s.sitDown(b, { seats: 4 });
    tb = await s.table(b);
    s.check('2: from there a tile leads B to the seat the player already holds (cmd 313, JoinRoom with the pool number): the seat is B\'s socket now, the table as it is',
      tb.state === 'WAITING' && bound().open && joinsSince(from).length === 1 && tb.others.some((o) => o.uid === G.uid), { state: tb.state, joinRooms: joinsSince(from) });

    // ---- 3. the same switch in the middle of a round, to a tab that never saw the round -------------------------------------------
    // B holds the seat and is shown; A is hidden, its table stale and WAITING. A round is dealt; then the player goes to A.
    world.remove(G.uid);
    await s.ready(b);
    await s.deal(b, player, { first: H.uid });
    world.play(H.uid, [card(9, 3)], me);
    await s.waitTable(b, (t) => t.onTable.length === 1 && t.buttons.play);
    const socketB2 = bound();
    from = world.front.wire.length;
    seq = await s.seq(a);
    await s.hideTab(b);
    await s.showTab(a);
    await s.waitFor(a, () => window.__p6.look().scene === 'scene_tableView', null, 15_000);
    await sleep(1500);
    look = await s.look(a);
    switched = sent(world, from).map((w) => (w.frame[0] === 6 ? `6:${w.frame[3]?.cmd}` : w.frame[0]));
    answer = (await s.calls(a, seq)).find((c) => c.fn === 'TienLenFullScreenGameView.handleLeaveRoomResponse');
    s.measure('S10.3 a tab that never saw the round, shown again mid-round', { sent: switched, answer: answer ? { ok: answer.ok, reason: answer.reason } : null, sceneAfter: look.scene });
    s.check('3: A — WAITING to its own eyes — sends LeaveRoom although the seat is in a round; answered [4,true,0,0,0,""] (the seat is another socket\'s) it lands on the table list; the seat and its round stay B\'s',
      switched[0] === 4 && answer !== undefined && answer.ok === true && look.scene === 'scene_tableView' && bound() === socketB2 && world.table.playing,
      { sent: switched, scene: look.scene, seatStillBs: bound() === socketB2 });
    await s.atList(a);
    from = world.front.wire.length;
    await s.tapTile(a, { seats: 4 });
    await s.waitTable(a, (t) => t.shown && t.state === 'PLAYING' && t.hand.length === 13, null, 20_000);
    await sleep(500);
    ta = await s.table(a);
    s.check('3: a tile then leads A into the running round: JoinRoom, the 202 with re:1 through the table list — PLAYING, 13 cards, the card on the table, my turn; the seat is A\'s socket',
      ta !== null && ta.state === 'PLAYING' && ta.hand.length === 13 && JSON.stringify(ta.onTable) === JSON.stringify([card(9, 3)]) && ta.buttons.play && bound() !== socketB2 && bound().open,
      { state: ta?.state, hand: ta?.hand.length, onTable: ta?.onTable, buttons: ta?.buttons, joinRooms: joinsSince(from) });
    await s.shot(a, '3-a-in-the-round');

    // ---- 4. …and to a tab that was itself in the round ------------------------------------------------------------------------------
    // A holds the seat and is shown; B is hidden, PLAYING to its own eyes. The player goes back to B.
    const socketA2 = bound();
    from = world.front.wire.length;
    seq = await s.seq(b);
    const shownAt = Date.now();
    await s.hideTab(a);
    await s.showTab(b);
    const redrawn = await s.call(b, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 202, 15_000);
    await sleep(500);
    tb = await s.table(b);
    switched = sent(world, from).map((w) => (w.frame[0] === 6 ? `6:${w.frame[3]?.cmd}` : w.frame[0]));
    s.measure('S10.4 a tab that was in the round, shown again', { sent: switched, backAfterMs: redrawn ? redrawn.at - shownAt : null });
    s.check('4: B — PLAYING to its own eyes — closes its socket and reconnects by itself: LogIn, lr, JoinRoom, the 202 with re:1. No tap: the seat is B\'s again, the round drawn',
      redrawn !== null && switched.join() === '1,3' && bound() !== socketA2 && bound().open && tb.state === 'PLAYING' && tb.hand.length === 13 && tb.buttons.play,
      { sent: switched, state: tb.state, hand: tb.hand.length, buttons: tb.buttons });
    from = world.front.wire.length;
    await sleep(QUIET_MS);
    s.check('4: A, hidden, does nothing: 12 s with no frame at all from it, and no JoinRoom from anyone',
      joinsSince(from).length === 0 && !world.front.wire.slice(from).some((w) => w.socket === socketA2.id && w.direction === 'in'), { joinRooms: joinsSince(from) });
  },
};
