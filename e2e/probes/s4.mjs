// S4 (docs/THIET-KE-P6.md §5.10, §5.12, §9): a seat taken away at the end of the result phase with ONE
// [4,true,0,0,0,<text>]. Does the client leave, and can the text be read on the table list for 2 s — after a round
// played out and after an instant win? A 2-seat table, tfeg 5000 (a result phase of 5 s); the server's side of the
// result phase is the design's: tfeg + 1500 ms, and tfeg + 2000 + 2500 + 1500 ms after an instant win (§5.3).
// Control: the same frame with reason 3 (what an earlier draft meant to send) at a waiting table — the client stays.
import { card, frames } from '../stub/tienlen-world.mjs';
import { endRound, instantWin, sceneTrail, sleep, sent, spansWhere, toastReadable } from './lib.mjs';

const H = { uid: 'h1', dn: 'chuban01' };
const TEXT = 'Số dư không đủ cho ván tiếp theo ở mức cược này.';
const TEXT_3 = 'Bạn đã rời bàn vì chưa sẵn sàng.';
const RESULT_MS = 5000;
const TOAST_MS = 2500;            // NotiView: 0.2 s in, 2 s held, 0.3 s out

// The seat taken away now; what the page did and showed, up to the toast's end.
async function removedAndRead(s, page, player, label) {
  const world = s.world;
  const seq = await s.seq(page);
  const from = world.front.wire.length;
  const slotSocket = world.table.seat(player.uid).bound;
  const sentAt = Date.now();
  world.remove(player.uid, TEXT);
  const took = await s.call(page, 'TienLenFullScreenGameView.handleLeaveRoomResponse', seq);
  await s.waitFor(page, (text) => { const t = window.__p6.toast(); return Boolean(t && t.on && t.text === text); }, TEXT, 15_000);
  await sleep(1000);
  await s.shot(page, `${label}-toast`);
  await sleep(TOAST_MS + 500);
  const endAt = Date.now();
  const samples = await s.samples(page, sentAt);
  const read = toastReadable(samples, TEXT, endAt);
  const trail = sceneTrail(samples);
  const list = trail.find((x) => x.scene === 'scene_tableView');
  const lobbyLogIn = world.front.wire.slice(from).find((w) => w.direction === 'in' && w.frame?.[0] === 1 && w.path === s.socketPath(0));
  return {
    took, read,
    leftAfterMs: took ? took.at - sentAt : null,
    listAfterMs: list ? list.at - sentAt : null,
    toastAfterListMs: list && read.firstOnAt ? read.firstOnAt - list.at : null,
    slotSocketClosedAfterMs: slotSocket.closedAt ? slotSocket.closedAt - sentAt : null,
    slotSocketClosedBy: slotSocket.closedBy,
    lobbyLogInAfterMs: lobbyLogIn ? lobbyLogIn.atMs - sentAt : null,
    asked: sent(world, from).map((w) => (w.frame[0] === 6 ? `6:${w.frame[3]?.cmd}` : w.frame[0])),
    scenes: trail.map((x) => x.scene),
  };
}

export default {
  id: 'S4',
  title: 'a seat taken away at the end of the result phase by [4,true,0,0,0,text]: the client leaves and the text is read on the table list',
  async run(s) {
    const world = s.world;
    const arrange = (w) => { w.join(H); w.table.resultMs = RESULT_MS; };
    const recorded = (label, got) => {
      s.measure(`S4.${label}`, { leftAfterMs: got.leftAfterMs, listAfterMs: got.listAfterMs, toastAfterListMs: got.toastAfterListMs, toastOnScreenMs: got.read.onScreenMs,
        toastReadableMs: got.read.readableMs, readOn: got.read.scenes, slotSocketClosedAfterMs: got.slotSocketClosedAfterMs, lobbyLogInAfterMs: got.lobbyLogInAfterMs, sent: got.asked });
      // How long the scene takes to change is the client's loader's: 1.5-3.1 s when recorded. Not a behaviour to pin tighter.
      s.check(`${label}: the table view takes the frame and leaves at once (the next scene is the table list, within 8 s)`,
        got.took !== null && got.took.ok === true && got.listAfterMs !== null && got.listAfterMs <= 8000 && got.scenes.join() === 'tlmn,scene_tableView',
        { leftAfterMs: got.leftAfterMs, listAfterMs: got.listAfterMs, scenes: got.scenes });
      s.check(`${label}: the text is a toast on the table list, readable for 2 s (between 1900 and 2600 ms), and on no other scene`,
        got.read.readableMs >= 1900 && got.read.readableMs <= 2600 && got.read.scenes.join() === 'scene_tableView' && got.read.onScenes.join() === 'scene_tableView', got.read);
      s.check(`${label}: the client closes the slot's socket itself, logs in on the lobby's path and asks for the table list (cmd 300)`,
        got.slotSocketClosedBy === 'client' && got.lobbyLogInAfterMs !== null && got.asked.includes('6:300') && !got.asked.includes(4), { closedBy: got.slotSocketClosedBy, sent: got.asked });
    };

    // ---- after a round played out ---------------------------------------------------------------------------------------------
    arrange(world);
    const { page, player } = await s.playerAtTable({ seats: 2 });
    const me = player.uid;
    await s.ready(page);
    await s.deal(page, player, { first: H.uid });
    world.play(H.uid, [card(5, 1)], H.uid);
    let seq = await s.seq(page);
    let endedAt = Date.now();
    endRound(world, { winner: H.uid, lastPlay: [card(9, 2)] });
    await s.call(page, 'TienLenFullScreenGameView.finishThisGame', seq);
    await sleep(1500);
    let t = await s.table(page);
    // "Cóng" (13 cards never played): put up by the result, and taken down 0.75 s later by the hide the result itself
    // had scheduled just before (finishThisGame: hideImmedialyResultText, then showResultText).
    const frozen = (samples) => spansWhere(samples, (x) => Boolean(x.table && x.table.me && x.table.me.bubble === 'Cóng'), Date.now()).map((span) => span.ms);
    let bubble = frozen(await s.samples(page, endedAt));
    s.measure('S4.normal: "Cóng" on my seat (ms)', bubble);
    s.check('a round played out: the 252 shows "+" on the winner and "-" on me, the money at the seats is the 252\'s, and "Cóng" shows on my seat for under a second',
      String(t.others[0].amount).startsWith('+') && String(t.me.amount).startsWith('-') && bubble.length === 1 && bubble[0] >= 500 && bubble[0] <= 1300 && t.state === 'PLAYING',
      { other: t.others[0].amount, me: t.me.amount, bubbleMs: bubble, money: [t.me.money, t.others[0].money], state: t.state });
    await s.shot(page, 'normal-result');
    await s.waitTable(page, (tt) => tt.state === 'WAITING', null, RESULT_MS + 5_000);
    s.measure('S4.normal: from the 252 to WAITING on the page (ms; tfeg 5000)', Date.now() - endedAt);
    await sleep(Math.max(0, endedAt + RESULT_MS + 1500 - Date.now()));
    t = await s.table(page);
    s.check('a round played out: when the server\'s result phase ends (tfeg + 1500 ms) the client is WAITING, SẴN SÀNG up', t.state === 'WAITING' && t.buttons.ready, { state: t.state, buttons: t.buttons });
    recorded('normal', await removedAndRead(s, page, player, 'normal'));

    // ---- after an instant win ---------------------------------------------------------------------------------------------------
    await s.seatAgain(page, player, arrange, { seats: 2 });
    await s.ready(page);
    seq = await s.seq(page);
    endedAt = Date.now();
    instantWin(world, { winner: H.uid });
    const dealtOut = await s.call(page, 'TienLenFullScreenGameView.finishThisGame', seq, () => true, 10_000);
    await sleep(1500);
    t = await s.table(page);
    bubble = frozen(await s.samples(page, endedAt));
    s.check('an instant win (252 without fP): the client deals the 13 cards itself, then shows the result — "+" on the winner, "-" on me, "Cóng" for under a second — and stays WAITING all along',
      dealtOut !== null && t.hand.length === 13 && String(t.others[0].amount).startsWith('+') && String(t.me.amount).startsWith('-') && bubble.length === 1 && bubble[0] <= 1300 && t.state === 'WAITING',
      { afterMs: dealtOut ? dealtOut.at - endedAt : null, hand: t.hand.length, other: t.others[0].amount, me: t.me.amount, bubbleMs: bubble, state: t.state });
    await s.shot(page, 'instant-win-result');
    await s.waitTable(page, (tt) => tt.buttons.ready, null, RESULT_MS + 8_000);
    s.measure('S4.instant win: from the 252 to the result shown, and to SẴN SÀNG up again (ms; tfeg 5000)', { resultShown: dealtOut ? dealtOut.at - endedAt : null, readyAgain: Date.now() - endedAt });
    const serverPhase = RESULT_MS + 2000 + 2500 + 1500;
    s.check('an instant win: the client is through its own result phase (its deal, tfeg + 2 s) before the server\'s ends (tfeg + 6 s)', Date.now() - endedAt < serverPhase, { clientMs: Date.now() - endedAt, serverMs: serverPhase });
    await sleep(Math.max(0, endedAt + serverPhase - Date.now()));
    recorded('instant win', await removedAndRead(s, page, player, 'instant-win'));

    // ---- control: reason 3 at a waiting table -------------------------------------------------------------------------------------
    await s.seatAgain(page, player, arrange, { seats: 2 });
    seq = await s.seq(page);
    const from = world.front.wire.length;
    const sentAt = Date.now();
    world.toSeat(me, frames.left(TEXT_3, 3));
    await s.call(page, 'TienLenFullScreenGameView.handleLeaveRoomResponse', seq);
    await sleep(3500);
    t = await s.table(page);
    const look = await s.look(page);
    const read = toastReadable(await s.samples(page, sentAt), TEXT_3, Date.now());
    s.check('control (reason 3 at a waiting table): the client does NOT leave — still at the table, WAITING, the flag forceKick set, no toast, nothing sent',
      look.scene === 'tlmn' && t.state === 'WAITING' && t.forceKick === true && read.onScreenMs === 0 && sent(world, from).length === 0,
      { scene: look.scene, state: t.state, forceKick: t.forceKick, toastMs: read.onScreenMs, sent: sent(world, from).map((w) => w.frame) });
    // Its text was put aside all the same (TLFS:542): it shows the next time a table list loads, whatever sent the player there.
    const leftAt = Date.now();
    world.remove(me, '');
    await s.atList(page);
    await sleep(TOAST_MS + 800);
    const late = toastReadable(await s.samples(page, leftAt), TEXT_3, Date.now());
    s.check('control: the text of the reason-3 frame was kept, and is the toast of the next table list', late.readableMs >= 1900 && late.scenes.join() === 'scene_tableView', late);
  },
};
