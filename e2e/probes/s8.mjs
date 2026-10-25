// S8 (docs/THIET-KE-P6.md §5.12, §4.4, §9): a [4,true,0,0,0,<text>] that nobody asked for.
//   a. In the middle of a round, at the table: does the client leave at once, and is the text read on the table list?
//   b. The SAME frame when the client is already on the table list: the design expects the main lobby, and no text.
//   c. How long does the slot's socket stay open after the client has begun to leave?
// Control — the reason for the rule "unbind first, send ONE frame": the frame sent twice, the second one landing when
// the client is on the table list with the slot's socket still open.
import { card, frames } from '../stub/tienlen-world.mjs';
import { departure, sleep, sent } from './lib.mjs';

const H = { uid: 'h1', dn: 'chuban01' };
const TEXT = 'Máy chủ vừa được nâng cấp. Mời bạn chọn bàn để chơi tiếp.';

export default {
  id: 'S8',
  title: 'an unasked [4,true,0,0,0,text]: mid-round at the table; the same frame on the table list; how long the slot\'s socket outlives it',
  async run(s) {
    const world = s.world;
    const arrange = (w) => { w.join(H); };
    const midRound = async (page, player) => {
      await s.ready(page);
      await s.deal(page, player, { first: H.uid });
      world.play(H.uid, [card(9, 3)], player.uid);
      await s.waitTable(page, (tt) => tt.onTable.length === 1 && tt.buttons.play);
    };

    // ---- a + c: in the middle of a round -----------------------------------------------------------------------------------------
    arrange(world);
    const { page, player } = await s.playerAtTable({ seats: 2 });
    const me = player.uid;
    await midRound(page, player);
    // The player has picked a card — the 10 of clubs, for the 9 of hearts on the table — when the frame comes, and, not
    // told anything yet, taps ĐÁNH BÀI.
    await s.tap(page, 'card', card(10, 1));
    await sleep(300);
    let seq = await s.seq(page);
    let from = world.front.wire.length;
    let socket = world.table.seat(me).bound;
    let sentAt = Date.now();
    world.remove(me, TEXT);
    const playTapped = await s.tap(page, 'play');
    let got = await departure(s, page, { sentAt, from, seq, socket, text: TEXT });
    await s.shot(page, 'a-after');
    s.measure('S8.a mid-round', { tookAfterMs: got.tookAfterMs, tableStillShownMs: got.tableStillShownMs, listAfterMs: got.listAfterMs, toastAfterListMs: got.toastAfterListMs,
      toastReadableMs: got.read.readableMs, toastOnScreenMs: got.read.onScreenMs, slotSocketClosedAfterMs: got.socketClosedAfterMs, lobbyLogInAfterMs: got.lobbyLogInAfterMs, sent: got.sent });
    s.check('a: the frame, taken PLAYING, makes the client leave at once — no LeaveRoom, no reconnect: the next scene is the table list',
      got.took !== null && got.took.ok === true && got.scenes.join() === 'tlmn,scene_tableView' && !got.sent.some((x) => x.frame === 4) && !got.sent.some((x) => x.frame === 3),
      { tookAfterMs: got.tookAfterMs, scenes: got.scenes, sent: got.sent });
    s.check('a: the text is a toast on the table list, readable for 2 s (between 1900 and 2600 ms), on no other scene',
      got.read.readableMs >= 1900 && got.read.readableMs <= 2600 && got.read.onScenes.join() === 'scene_tableView', got.read);
    s.check('c: the slot\'s socket is closed by the client itself, only once the table list is up — it outlives the frame by more than a second (1.5-3.5 s when recorded)',
      got.socketClosedBy === 'client' && got.socketClosedAfterMs > 1000 && got.socketClosedAfterMs >= got.listAfterMs && got.socketClosedAfterMs <= 9000,
      { closedBy: got.socketClosedBy, closedAfterMs: got.socketClosedAfterMs, listAfterMs: got.listAfterMs });
    const stillPlayed = got.sent.filter((x) => x.frame === '5:253' && x.path === s.socketPath(1)).length;
    s.check('c: until its loader starts the fade the table stays on the screen as it was, and a card played then IS sent — cmd 253 on the slot\'s socket, for a seat that is gone',
      playTapped && stillPlayed === 1 && got.tableStillShownMs > 500, { playTapped, sent253: stillPlayed, tableStillShownMs: got.tableStillShownMs });

    // ---- b: the same frame when the client is on the table list -----------------------------------------------------------------
    world.resetTable();
    arrange(world);
    world.script.onJoinRoom = (connection) => {
      world.script.onJoinRoom = null;
      connection.send(frames.joined(world.table.rid));
      connection.send(frames.left(TEXT));
      return true;
    };
    seq = await s.seq(page);
    from = world.front.wire.length;
    sentAt = Date.now();
    await s.tapTile(page, { seats: 2 });
    await s.waitFor(page, () => window.__p6.look().scene === 'game', null, 20_000);
    await s.loggedIn(page);
    await sleep(3500);
    let look = await s.look(page);
    let calls = await s.calls(page, seq);
    const leftList = calls.find((c) => c.fn === 'BaseFullScreenGameView.handleLeaveRoomResponse');
    const samples = await s.samples(page, sentAt);
    const shownText = samples.some((x) => x.toast && x.toast.on && x.toast.text === TEXT);
    const open = world.sockets().map((z) => z.path);
    s.measure('S8.b on the table list', { view: leftList?.view ?? null, sceneAfter: look.scene, toastOfTheText: shownText, cardGameSocketsOpen: open,
      sent: sent(world, from).map((w) => [w.path, w.frame[0] === 6 ? `6:${w.frame[3]?.cmd}` : w.frame[0]]) });
    s.check('b: taken by the table list (it has no handler of its own), the frame throws the client out to the MAIN LOBBY; its text is never shown',
      leftList !== undefined && leftList.view === 'TableViewController' && look.scene === 'game' && !shownText, { view: leftList?.view, scene: look.scene, shownText });
    s.check('b: …and the lobby it lands in is still on the SLOT\'s socket (no socket of the lobby\'s path is opened): the lobby\'s commands now go to the slot',
      open.length === 1 && open[0] === s.socketPath(1), { open });
    await s.shot(page, 'b-main-lobby');
    from = world.front.wire.length;
    await s.openTableList(page);
    const asked = sent(world, from).filter((w) => w.frame[0] === 6 && w.frame[3]?.cmd === 300).map((w) => w.path);
    s.check('b: from there the table list is asked (cmd 300) on the slot\'s path', asked.length >= 1 && asked.every((p) => p === s.socketPath(1)), asked);
    world.resetTable();
    arrange(world);
    await s.sitDown(page, { seats: 2 });
    s.check('b: and a tile still leads to a seat (cmd 313 on the slot\'s socket, ri.sid is the slot it is on: JoinRoom goes out on the same socket)',
      (await s.table(page)).state === 'WAITING' && world.sockets().length === 1, { sockets: world.sockets().map((z) => z.path) });

    // ---- b2: the frame 100 ms after the 202 of a JoinRoom — the client has its seat and is still on the table list -------------
    world.remove(me, '');
    await s.atList(page);
    world.resetTable();
    arrange(world);
    world.script.onJoinRoom = (connection, rid, pwd) => {
      world.script.onJoinRoom = null;
      world.joinRoom(connection, rid, pwd);
      setTimeout(() => world.remove(String(connection.player.id), TEXT), 100);
      return true;
    };
    seq = await s.seq(page);
    sentAt = Date.now();
    await s.tapTile(page, { seats: 2 });
    await sleep(9000);
    look = await s.look(page);
    calls = await s.calls(page, seq);
    const early = { handledBy: calls.filter((c) => c.fn.endsWith('.handleLeaveRoomResponse')).map((c) => `${c.fn.split('.')[0]}@${c.view}`),
      scenes: [...new Set((await s.samples(page, sentAt)).map((x) => x.scene))], sceneAfter: look.scene, table: look.table ? { state: look.table.state, seated: !look.table.me.empty } : null,
      textShown: (await s.samples(page, sentAt)).some((x) => x.toast && x.toast.on && x.toast.text === TEXT), overlay: look.overlay };
    s.measure('S8.b2 the frame 100 ms after the 202 of a JoinRoom', early);
    s.check('b2: a seat taken away within the 0.3 s it takes the client to get from the table list to the table: the frame is taken by the table list — the client ends in the main lobby, the text never shown',
      early.handledBy.join() === 'BaseFullScreenGameView@TableViewController' && early.sceneAfter === 'game' && !early.textShown, early);
    await s.shot(page, 'b2-after');
    await s.openTableList(page);
    world.resetTable();
    arrange(world);
    await s.sitDown(page, { seats: 2 });

    // ---- the frame sent TWICE, the second when the client is on the table list with the slot's socket still open ---------------
    await midRound(page, player);
    seq = await s.seq(page);
    from = world.front.wire.length;
    socket = world.table.seat(me).bound;
    sentAt = Date.now();
    world.remove(me, TEXT);
    const onList = await s.waitFor(page, () => window.__p6.look().scene === 'scene_tableView', null, 15_000);
    const secondAt = Date.now();
    const stillOpen = socket.open;
    socket.send(frames.left(TEXT));
    got = await departure(s, page, { sentAt, from, seq, socket, text: TEXT });
    look = await s.look(page);
    const twice = got.calls.filter((c) => c.fn.endsWith('.handleLeaveRoomResponse')).map((c) => `${c.fn.split('.')[0]}@${c.view}`);
    s.measure('S8.the frame twice', { secondAfterMs: secondAt - sentAt, slotSocketStillOpen: stillOpen, handledBy: twice, scenes: got.scenes, listAfterMs: got.listAfterMs,
      toastReadableMs: got.read.readableMs });
    // The table list does take the second frame and does ask for the main lobby (BaseFullScreenGameView.leaveRoom) — but
    // the client's loader is still busy with the change of scene (the slot's socket is closed the moment it is not), and
    // the request is put aside (LobbyViewController.ts:596-601 -> BundleManager.onCompleted) and never run.
    s.check('the frame twice: the second one lands on the table list while the slot\'s socket is still open and is taken there — and nothing comes of it: the client stays on the table list and the text is read',
      onList && stillOpen && twice.join() === 'TienLenFullScreenGameView@TienLenFullScreenGameView,BaseFullScreenGameView@TienLenFullScreenGameView,BaseFullScreenGameView@TableViewController'
        && got.scenes.join() === 'tlmn,scene_tableView' && look.scene === 'scene_tableView' && got.read.readableMs >= 1900, { onList, stillOpen, scenes: got.scenes, handledBy: twice, readableMs: got.read.readableMs });
    // Is the request put aside run later? Where does the player land the NEXT time a table is left?
    world.resetTable();
    arrange(world);
    await s.sitDown(page, { seats: 2 });
    await sleep(3000);
    const seatedScene = (await s.look(page)).scene;
    seq = await s.seq(page);
    from = world.front.wire.length;
    socket = world.table.seat(me).bound;
    sentAt = Date.now();
    world.remove(me, '');
    const later = await departure(s, page, { sentAt, from, seq, socket, text: null, quietMs: 9000 });
    look = await s.look(page);
    s.measure('S8.the frame twice: the next time a table is left', { seatedScene, scenes: later.scenes, sceneAfter: look.scene, listAfterMs: later.listAfterMs, lobbyAfterMs: later.lobbyAfterMs });
    s.check('the frame twice: …and it is not run later either: sat at a table again and sent away with one plain [4,true,0,0,0,""], the client lands on the table list as always',
      seatedScene === 'tlmn' && later.scenes.join() === 'tlmn,scene_tableView' && look.scene === 'scene_tableView', { seatedScene, scenes: later.scenes, sceneAfter: look.scene });
  },
};
