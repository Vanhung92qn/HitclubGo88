// S2 (docs/THIET-KE-P6.md §5.3, §5.10, §5.11, §9): three things MEASURED on the real client, each a number the server's
// clocks are set by.
//   1. The gap between the table list and the table: after the 202 that answers a JoinRoom, how long until a frame
//      reaches the table view — and which frames sent meanwhile are lost. Measured with markers: a chat frame (cmd 102,
//      one of the kinds the table list drops) every 25 ms after the 202. On three ways into a table: a new seat from the
//      table list, a page reloaded in the middle of a round, a socket reconnected in place.
//   2. From the 250 to the first turn's countdown: the deal's animation.
//   3. The ping's rhythm with the tab shown, and hidden.
// The waits here are the client's own: a ping every 5 s, a quick reconnect 0.5-2.5 s after a drop.
import { frames } from '../stub/tienlen-world.mjs';
import { endRound, MY_HAND, sleep, sent } from './lib.mjs';

const H = { uid: 'h1', dn: 'chuban01' };
const G = { uid: 'g2', dn: 'khach002' };
const MARKERS = 100;              // 2.5 s of them
const MARKER_EVERY_MS = 25;
const PING_WATCH_MS = 27_000;     // five pings and a margin
const HIDDEN_MS = 22_000;         // four ping periods

// Markers after the next JoinRoom the stub answers: the answer and its 202 as always, then a chat frame every 25 ms.
function markNextJoin(world, count = MARKERS) {
  const marked = { sentAt: null, done: null, wireFrom: 0, count };
  marked.done = new Promise((resolve) => {
    world.script.onJoinRoom = (connection, rid, pwd) => {
      world.script.onJoinRoom = null;
      marked.wireFrom = world.front.wire.length;
      world.joinRoom(connection, rid, pwd);
      marked.sentAt = Date.now();
      let i = 0;
      const timer = setInterval(() => {
        connection.send(frames.chat(H.uid, `k${i}`));
        i += 1;
        if (i >= count || !connection.open) {
          clearInterval(timer);
          resolve();
        }
      }, MARKER_EVERY_MS);
      return true;
    };
  });
  return marked;
}

// What became of the markers on the page: who took each (the table list drops it, the table keeps it), and the gap.
async function readMarkers(s, page, sinceSeq, marked) {
  await marked.done;
  await sleep(600);
  const calls = await s.calls(page, sinceSeq);
  const listTook = calls.filter((c) => c.fn === 'TableViewController.handleMessage' && c.cmd === 102).map((c) => Number(c.mgs.slice(1)));
  const tableTook = calls.filter((c) => c.fn === 'TienLenFullScreenGameView.handleMessage' && c.cmd === 102).map((c) => Number(c.mgs.slice(1)));
  const listGot202 = calls.find((c) => c.fn === 'TableViewController.handleMessage' && c.cmd === 202);
  const tableGot202 = calls.find((c) => c.fn === 'TienLenFullScreenGameView.handleMessage' && c.cmd === 202);
  const drawn = calls.find((c) => c.fn === 'TienLenFullScreenGameView.handleMessage' && c.cmd === 202 && c.shown === true);
  const firstKept = tableTook.length > 0 ? Math.min(...tableTook) : null;
  const wire = s.world.front.wire.slice(marked.wireFrom);
  const markerAt = (n) => wire.find((w) => w.direction === 'out' && w.frame?.[1]?.cmd === 102 && w.frame[1].mgs === `k${n}`)?.atMs ?? null;
  const snapshotAt = wire.find((w) => w.direction === 'out' && w.frame?.[1]?.cmd === 202)?.atMs ?? null;
  return {
    dropped: listTook.length, kept: tableTook.length, lost: marked.count - listTook.length - tableTook.length, firstKept,
    // On the wire: from the 202 to the first frame the table kept — what the server has to stay silent for.
    gapMs: firstKept === null || snapshotAt === null ? null : markerAt(firstKept) - snapshotAt,
    // On the page: from the 202 reaching the table list to the 202 reaching the table view, and to the table drawn from it.
    listToTableMs: listGot202 && tableGot202 ? tableGot202.at - listGot202.at : null,
    listToDrawnMs: listGot202 && drawn ? drawn.at - listGot202.at : null,
    viaList: Boolean(listGot202),
  };
}

export default {
  id: 'S2',
  title: 'measured: the gap table list -> table, the deal up to the first turn, the ping with the tab shown and hidden',
  async run(s) {
    const world = s.world;
    world.table.resultMs = 1500;      // tfeg: a short result phase, to deal again soon

    // ---- 1a. a new seat from the table list ---------------------------------------------------------------------------------
    world.join(H);
    const { page, player } = await s.playerAtList();
    const me = player.uid;
    let seq = await s.seq(page);
    let marked = markNextJoin(world);
    await s.sitDown(page, { seats: 2 });
    const fresh = await readMarkers(s, page, seq, marked);
    s.measure('S2.gap new seat from the table list', fresh);
    s.check('a new seat: the 202 goes to the table list first; the markers sent before the scene has switched are dropped by it, the later ones reach the table — none any other way',
      fresh.viaList && fresh.dropped > 0 && fresh.kept > 0 && fresh.lost === 0, fresh);
    s.check('a new seat: the gap from the 202 to the first frame the table keeps is between 250 ms (the client\'s fade) and 1500 ms',
      fresh.gapMs !== null && fresh.gapMs >= 250 && fresh.gapMs <= 1500, { gapMs: fresh.gapMs });

    // ---- 2. the deal up to the first turn, at a 2-seat table ---------------------------------------------------------------
    const deals = [];
    for (const first of [me, H.uid, me]) {
      await s.ready(page);
      const d = await s.deal(page, player, { first });
      deals.push({ seats: 2, first: first === me ? 'me' : 'other', sentToFirstTurnMs: d.firstTurnAt - d.sentAt, takenToFirstTurnMs: d.firstTurnAt - d.takenAt });
      await sleep(300);
      const t = await s.table(page);
      s.check(`dealt (${first === me ? 'I act first' : 'the other acts first'}): PLAYING, 13 cards in the order sent, 13 backs opposite, the countdown on the seat to act, ${first === me ? 'ĐÁNH BÀI up and BỎ LƯỢT down' : 'no button'}`,
        t.state === 'PLAYING' && JSON.stringify(t.hand) === JSON.stringify(MY_HAND) && t.others[0].cards === 13 && (first === me ? t.me.clock : t.others[0].clock)
          && t.buttons.play === (first === me) && !t.buttons.pass, { state: t.state, hand: t.hand, buttons: t.buttons });
      endRound(world, { winner: H.uid, lastPlay: [50] });
      await s.waitTable(page, (tt) => tt.state === 'WAITING' && tt.buttons.ready, null, 15_000);
    }

    // ---- 1b. a page reloaded in the middle of a round -----------------------------------------------------------------------
    await s.ready(page);
    await s.deal(page, player, { first: H.uid });
    world.play(H.uid, [51], me);
    await s.waitTable(page, (tt) => tt.onTable.length === 1 && tt.buttons.play);
    marked = markNextJoin(world);
    const reloadAt = Date.now();
    await page.reload({ waitUntil: 'commit' });
    await s.waitFor(page, () => Boolean(window.__p6 && window.__p6.table() && window.__p6.table().shown && window.__p6.table().hand.length > 0), null, 120_000);
    const reloaded = await readMarkers(s, page, 0, marked);
    reloaded.reloadToJoinMs = marked.sentAt - reloadAt;
    s.measure('S2.gap page reloaded mid-round (lobby -> table list -> table)', reloaded);
    let t = await s.table(page);
    s.check('a page reloaded mid-round comes back by itself: lobby login, cmd 100 with lr, the table list, JoinRoom on the slot\'s path, the 202 with re:1 through the table list',
      reloaded.viaList && reloaded.kept > 0 && reloaded.lost === 0, reloaded);
    s.check('…and the round is drawn again from the 202: PLAYING, my 13 cards, the other\'s 12 backs, the card on the table, my turn with both buttons',
      t.state === 'PLAYING' && JSON.stringify(t.hand) === JSON.stringify(MY_HAND) && t.others[0].cards === 12 && JSON.stringify(t.onTable) === '[51]' && t.me.clock && t.buttons.play && t.buttons.pass,
      { state: t.state, hand: t.hand, onTable: t.onTable, buttons: t.buttons, other: t.others[0].cards });
    s.check('a page reloaded mid-round: the gap from the 202 to the first frame the table keeps is between 250 ms and 1500 ms',
      reloaded.gapMs !== null && reloaded.gapMs >= 250 && reloaded.gapMs <= 1500, { gapMs: reloaded.gapMs });
    await s.shot(page, 'reloaded-mid-round');

    // ---- 1c. a socket reconnected in place, mid-round -----------------------------------------------------------------------
    seq = await s.seq(page);
    marked = markNextJoin(world);
    const cutAt = Date.now();
    world.table.seat(me).bound.cut();
    await marked.done;
    const inPlace = await readMarkers(s, page, seq, marked);
    inPlace.cutToJoinMs = marked.sentAt - cutAt;
    s.measure('S2.gap socket reconnected in place', inPlace);
    t = await s.table(page);
    s.check('a socket reconnected in place: the 202 goes straight to the table view, and so does every frame after it — nothing is dropped',
      !inPlace.viaList && inPlace.dropped === 0 && inPlace.kept === MARKERS, inPlace);
    s.check('…and the round is drawn again: PLAYING, 13 cards, the card on the table, my turn',
      t.state === 'PLAYING' && t.hand.length === 13 && JSON.stringify(t.onTable) === '[51]' && t.buttons.play, { state: t.state, onTable: t.onTable, buttons: t.buttons });

    // ---- 3. the ping, the tab shown ----------------------------------------------------------------------------------------
    const pingsOf = (from) => sent(world, from, { pings: true }).filter((w) => w.frame[0] === 7).map((w) => w.atMs);
    const gaps = (times) => times.slice(1).map((at, i) => at - times[i]);
    let from = world.front.wire.length;
    const drawnBefore = await page.evaluate(() => window.__p6.frames());
    await sleep(PING_WATCH_MS);
    const drawnAfter = await page.evaluate(() => window.__p6.frames());
    s.measure('S2.frames a second the page drew while measured', Math.round((drawnAfter.total - drawnBefore.total) * 1000 / (drawnAfter.at - drawnBefore.at)));
    const shown = gaps(pingsOf(from));
    s.measure('S2.ping gaps ms, tab shown (mid-round)', shown);
    s.check('tab shown: a ping every 5 s (each gap between 4900 and 5600 ms)', shown.length >= 4 && shown.every((g) => g >= 4900 && g <= 5600), shown);

    // ---- 3. the ping, the tab hidden — mid-round ------------------------------------------------------------------------------
    from = world.front.wire.length;
    let hidden = await s.hideTab(page);
    const hiddenAt = Date.now();
    await sleep(HIDDEN_MS / 2);
    world.pass(H.uid, me);                     // a frame for the hidden tab: is it taken?
    await sleep(HIDDEN_MS / 2);
    const whileHidden = sent(world, from, { pings: true }).map((w) => w.frame);
    t = await s.table(page);
    s.measure('S2.frames sent in 22 s with the tab hidden mid-round', whileHidden);
    s.check('tab hidden mid-round: the engine is paused and NOTHING is sent — no ping at all in 22 s; a frame that arrives is still taken (its "Bỏ" is on the seat)',
      hidden.paused && whileHidden.length === 0 && t.others[0].bubble === 'Bỏ', { paused: hidden.paused, sent: whileHidden, bubble: t.others[0].bubble });
    from = world.front.wire.length;
    seq = await s.seq(page);
    const shownAt = Date.now();
    await s.showTab(page);
    await world.until((w) => w.direction === 'in' && w.frame?.[0] === 3, 15_000, 'JoinRoom after the tab came back', from).catch(() => null);
    await s.waitTable(page, (tt) => tt.state === 'PLAYING' && tt.hand.length === 13, null, 10_000);
    const back = sent(world, from, { pings: true }).map((w) => (w.frame[0] === 6 ? `6:${w.frame[3]?.cmd}` : w.frame[0]));
    const sockets = await s.sockets(page);
    const closedByClient = world.front.wire.slice(from).find((w) => w.direction === 'closed' && w.by === 'client');
    s.measure('S2.tab shown again mid-round', { hiddenForMs: shownAt - hiddenAt, sent: back, oldSocketClosedAfterMs: closedByClient ? closedByClient.atMs - shownAt : null });
    s.check('tab shown again mid-round: the client closes its socket itself and comes back through LogIn and JoinRoom (no LeaveRoom)',
      closedByClient !== undefined && back.includes(1) && back.includes(3) && !back.includes(4), { sent: back, sockets: sockets.length });

    // ---- the round over; then the ping with the tab hidden while WAITING --------------------------------------------------------
    endRound(world, { winner: H.uid, lastPlay: [49] });
    await s.waitTable(page, (tt) => tt.state === 'WAITING' && tt.buttons.ready, null, 15_000);
    await s.tap(page, 'menu');
    await sleep(600);
    await s.tap(page, 'auto-ready');
    await sleep(400);
    await s.tap(page, 'menu-close');
    await sleep(600);
    from = world.front.wire.length;
    hidden = await s.hideTab(page);
    await sleep(6_000);
    world.snapshotTo(world.table.seat(me));      // a 202 for a hidden tab whose "Tự Động Sẵn Sàng" is on
    await sleep(6_000);
    const hiddenWaiting = sent(world, from, { pings: true }).map((w) => w.frame);
    s.measure('S2.frames sent in 12 s with the tab hidden while waiting, a 202 in between ("Tự Động Sẵn Sàng" on)', hiddenWaiting);
    s.check('tab hidden while waiting, "Tự Động Sẵn Sàng" on: no ping — but a 202 that arrives makes the hidden tab send cmd 5 all the same',
      hidden.paused && hiddenWaiting.length === 1 && hiddenWaiting[0][0] === 5 && hiddenWaiting[0][3]?.cmd === 5, { sent: hiddenWaiting });
    from = world.front.wire.length;
    await s.showTab(page);
    const left = await world.until((w) => w.direction === 'in' && w.frame?.[0] === 4, 10_000, 'LeaveRoom after the tab came back', from).catch(() => null);
    s.check('tab shown again while waiting: the first thing the client sends is LeaveRoom ([4,"Simms",rid]), at once',
      left !== null && sent(world, from, { pings: true })[0].frame[0] === 4 && left.frame[2] === world.table.rid, left ? left.frame : null);
    await s.atList(page);
    s.check('…and is back on the table list', (await s.look(page)).scene === 'scene_tableView', (await s.look(page)).scene);

    // ---- 2. the deal up to the first turn, at a 4-seat table --------------------------------------------------------------------
    world.resetTable({ seats: 4, resultMs: 1500 });
    world.join(H);
    world.join(G);
    await s.sitDown(page, { seats: 4 });
    for (const first of [me, G.uid]) {
      world.setReady(G.uid);
      await s.ready(page);
      const d = await s.deal(page, player, { first });
      deals.push({ seats: 4, first: first === me ? 'me' : 'other', sentToFirstTurnMs: d.firstTurnAt - d.sentAt, takenToFirstTurnMs: d.firstTurnAt - d.takenAt });
      await sleep(300);
      t = await s.table(page);
      s.check(`dealt at a 4-seat table (${first === me ? 'I act first' : 'another acts first'}): PLAYING, the others no longer anonymous, 13 backs each`,
        t.state === 'PLAYING' && t.others.filter((o) => !o.empty).every((o) => !o.anonymous && o.cards === 13) && t.hand.length === 13,
        { state: t.state, others: t.others.filter((o) => !o.empty).map((o) => ({ uid: o.uid, anonymous: o.anonymous, cards: o.cards, name: o.name })) });
      world.play(H.uid, [50], G.uid);
      endRound(world, { winner: H.uid, lastPlay: [49] });
      await s.waitTable(page, (tt) => tt.state === 'WAITING' && tt.buttons.ready, null, 15_000);
    }
    s.measure('S2.deal: from the 250 to the first turn\'s countdown', deals);
    s.check('the first turn\'s countdown starts between 1500 and 2600 ms after the 250 is sent — whoever acts first, 2 seats or 4',
      deals.every((d) => d.sentToFirstTurnMs >= 1500 && d.sentToFirstTurnMs <= 2600), deals.map((d) => d.sentToFirstTurnMs));

    // ---- 1a and 2 again on a slowed page: what a slower device does to the two numbers ------------------------------------------
    // Not a measurement of any phone — every frame of the page is held up 25, then 45 ms — but it tells which part of a
    // number is the client's timer (it does not move) and which is work (it stretches).
    const slowed = [];
    for (const heldMs of [25, 45]) {
      world.remove(me, '');
      await s.atList(page);
      world.resetTable({ seats: 2, resultMs: 1500 });
      world.join(H);
      await s.holdFrames(page, heldMs);
      seq = await s.seq(page);
      marked = markNextJoin(world, 240);
      await s.sitDown(page, { seats: 2 });
      const gap = await readMarkers(s, page, seq, marked);
      await s.ready(page);
      const d = await s.deal(page, player, { first: me });
      const drawn0 = await page.evaluate(() => window.__p6.frames());
      await sleep(2000);
      const drawn1 = await page.evaluate(() => window.__p6.frames());
      slowed.push({ heldMs, gapMs: gap.gapMs, dropped: gap.dropped, listToDrawnMs: gap.listToDrawnMs, dealToFirstTurnMs: d.firstTurnAt - d.sentAt,
        framesASecond: Math.round((drawn1.total - drawn0.total) * 1000 / (drawn1.at - drawn0.at)) });
      await s.holdFrames(page, 0);
      endRound(world, { winner: H.uid, lastPlay: [50] });
      await s.waitTable(page, (tt) => tt.state === 'WAITING' && tt.buttons.ready, null, 20_000);
    }
    s.measure('S2.the gap and the deal with every frame of the page held up 25 and 45 ms', slowed);
    s.check('slowed down (under 30 frames a second), the client works the same way: the gap is still over 250 ms with every later frame kept, and the deal still reaches its first turn',
      slowed.every((x) => x.framesASecond < 30 && x.gapMs !== null && x.gapMs >= 250 && x.dealToFirstTurnMs >= 1500), slowed);
  },
};
