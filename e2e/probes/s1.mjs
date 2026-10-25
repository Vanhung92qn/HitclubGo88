// S1 (docs/THIET-KE-P6.md §5.10, §9): does the chain 203 -> 202 -> cmd 5 leave every button of the client right — for a
// seat that stayed bound through the change of owner, and for a seat just bound again (its own ready flag gone with its
// old socket)? A 4-seat table: H owns it, G is a guest (both played by the probe), the real client is the third.
// Controls: the 202 after the 203 left out (the design's own example), and the cmd 5 replays left out.
import { frames } from '../stub/tienlen-world.mjs';
import { sleep, sent } from './lib.mjs';

const H = { uid: 'h1', dn: 'chuban01' };
const G = { uid: 'g2', dn: 'khach002' };
const SETTLE_MS = 400;            // the replays after a 202 are frames of the same burst
const STAYS_MS = 2_500;           // long enough for anything the client would do by itself
const NOT_ALL_READY = 'Có người chơi chưa sẵn sàng, bạn có muốn chơi không?';   // TLFS:248
const K = { uid: 'k3', dn: 'khach003' };

export default {
  id: 'S1',
  title: '203 -> 202 -> cmd 5 leaves every button right, for a seat that stayed bound and for one bound again',
  async run(s) {
    const world = s.world;
    const other = (t, uid) => t.others.find((o) => o.uid === uid) ?? null;
    // The owner leaves: 200 t=2, then the chain (world.remove). What the table view took, and what it shows after.
    const ownerLeaves = async (page) => {
      const seq = await s.seq(page);
      world.remove(H.uid);
      await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 203);
      await sleep(SETTLE_MS);
      return { took: await s.tookSince(page, seq), table: await s.table(page) };
    };

    // ---- e: stayed bound, NOT ready, G becomes the owner -------------------------------------------------------------------
    world.table.seats = 4;
    world.join(H);
    world.join(G);
    const { page, player } = await s.playerAtTable({ seats: 4 });
    const me = player.uid;
    let t = await s.table(page);
    s.check('seated third at a 4-seat table: SẴN SÀNG is up, the others are anonymous until a deal',
      t.state === 'WAITING' && t.buttons.ready && !t.buttons.start && t.seats === 4 && other(t, H.uid)?.anonymous === true && other(t, G.uid)?.anonymous === true,
      { state: t.state, buttons: t.buttons, label: t.label });
    await s.shot(page, 'e-seated');
    let got = await ownerLeaves(page);
    t = got.table;
    s.check('e: the table view took 200, 203, 202 in that order', JSON.stringify(got.took) === JSON.stringify([200, 203, 202]), got.took);
    s.check('e (not ready, another seat owns the table now): SẴN SÀNG is up again after the 202, no BẮT ĐẦU, WAITING',
      t.state === 'WAITING' && t.buttons.ready && !t.buttons.start && !t.me.ready && !t.me.owner && other(t, G.uid)?.owner === true && other(t, H.uid) === null,
      { buttons: t.buttons, me: { ready: t.me.ready, owner: t.me.owner }, g: other(t, G.uid) });
    await s.shot(page, 'e-after-chain');
    let from = world.front.wire.length;
    await s.ready(page);
    s.check('e: the button, tapped, sends [5,"Simms",rid,{cmd:5}] and the echo lights the icon',
      sent(world, from).some((w) => w.frame[0] === 5 && w.frame[2] === world.table.rid && w.frame[3]?.cmd === 5), sent(world, from).map((w) => w.frame));

    // ---- control 1: the 202 after the 203 left out -------------------------------------------------------------------------
    await s.seatAgain(page, player, (w) => { w.join(H); w.join(G); }, { seats: 4 });
    let seq = await s.seq(page);
    world.table.unseat(H.uid);
    world.toTable(frames.gone(H.uid));
    world.changeOwner(G.uid, { snapshot: false });
    await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 203);
    await sleep(STAYS_MS);
    t = await s.table(page);
    s.check('control (203 without its 202): SẴN SÀNG is gone and does not come back — the client cannot get ready',
      !t.buttons.ready && !t.me.ready && t.state === 'WAITING', { buttons: t.buttons, me: { ready: t.me.ready } });
    await s.shot(page, 'control-no-202');

    // ---- a: stayed bound, READY, G becomes the owner -----------------------------------------------------------------------
    await s.seatAgain(page, player, (w) => { w.join(H); w.join(G); }, { seats: 4 });
    await s.ready(page);
    got = await ownerLeaves(page);
    t = got.table;
    s.check('a: the table view took 200, 203, 202, then the cmd 5 of the real seat', JSON.stringify(got.took) === JSON.stringify([200, 203, 202, 5]), got.took);
    s.check('a (ready, another seat owns the table now): SẴN SÀNG down, my ready icon ON, the new owner marked and not ready, no BẮT ĐẦU',
      t.state === 'WAITING' && !t.buttons.ready && !t.buttons.start && t.me.ready && !t.me.owner && other(t, G.uid)?.owner === true && other(t, G.uid)?.ready === false,
      { buttons: t.buttons, me: { ready: t.me.ready, owner: t.me.owner }, g: other(t, G.uid) });
    await s.shot(page, 'a-after-chain');

    // ---- b: stayed bound, READY, the real seat becomes the owner, G is ready ------------------------------------------------
    await s.seatAgain(page, player, (w) => { w.join(H); }, { seats: 4 });
    seq = await s.seq(page);
    world.join(G);
    await s.waitTable(page, (tt, uid) => tt.others.some((o) => o.uid === uid), G.uid);
    world.setReady(G.uid);
    await s.waitTable(page, (tt, uid) => tt.others.some((o) => o.uid === uid && o.ready), G.uid);
    t = await s.table(page);
    s.check('a seat that sits down later (200 t=1) and gets ready (cmd 5) shows at the table, its ready icon on',
      other(t, G.uid)?.ready === true && (await s.tookSince(page, seq)).join() === '200,5', await s.tookSince(page, seq));
    await s.ready(page);
    got = await ownerLeaves(page);
    t = got.table;
    s.check('b: the table view took 200, 203, 202, then the cmd 5 of G', JSON.stringify(got.took) === JSON.stringify([200, 203, 202, 5]), got.took);
    s.check('b (ready, I own the table now): SẴN SÀNG down, my ready icon OFF, I am marked owner, BẮT ĐẦU is up',
      t.state === 'WAITING' && !t.buttons.ready && t.buttons.start && !t.me.ready && t.me.owner && other(t, G.uid)?.ready === true,
      { buttons: t.buttons, me: { ready: t.me.ready, owner: t.me.owner }, g: other(t, G.uid) });
    await s.shot(page, 'b-after-chain');
    from = world.front.wire.length;
    await s.tap(page, 'start');
    await world.until((w) => w.direction === 'in' && w.frame?.[0] === 5 && w.frame[3]?.cmd === 5, 5_000, 'the cmd 5 of BẮT ĐẦU', from).catch(() => null);
    t = await s.table(page);
    s.check('b: BẮT ĐẦU, tapped, sends [5,"Simms",rid,{cmd:5}] — the same command as SẴN SÀNG — and hides itself',
      sent(world, from).filter((w) => w.frame[0] === 5 && w.frame[3]?.cmd === 5).length === 1 && !t.buttons.start, { sent: sent(world, from).map((w) => w.frame), buttons: t.buttons });

    // ---- control 2: the cmd 5 replays after the 202 left out ----------------------------------------------------------------
    await s.seatAgain(page, player, (w) => { w.join(H); }, { seats: 4 });
    world.join(G);
    world.setReady(G.uid);
    await s.waitTable(page, (tt, uid) => tt.others.some((o) => o.uid === uid && o.ready), G.uid);
    await s.ready(page);
    world.auto.readyReplay = false;
    got = await ownerLeaves(page);
    await sleep(STAYS_MS);
    world.auto.readyReplay = true;
    t = await s.table(page);
    // The 203 naming the new owner had already put BẮT ĐẦU up (G's icon was still on then); the 202 clears the icons and
    // never touches that button: it stays, over a table that shows nobody ready.
    s.check('control (202 without the cmd 5 replays): no ready icon on G although G is ready at the server; BẮT ĐẦU is up all the same, left there by the 203',
      t.buttons.start && t.me.owner && other(t, G.uid)?.ready === false && got.took.join() === '200,203,202', { took: got.took, buttons: t.buttons, g: other(t, G.uid) });
    await s.shot(page, 'control-no-replay');
    from = world.front.wire.length;
    await s.tap(page, 'start');
    await s.waitFor(page, () => window.__p6.look().popup !== null, null, 5_000);
    const asked = (await s.look(page)).popup;
    s.check('control: BẮT ĐẦU, tapped then, sends nothing and asks "Có người chơi chưa sẵn sàng, bạn có muốn chơi không?"',
      asked === NOT_ALL_READY && sent(world, from).length === 0, { popup: asked, sent: sent(world, from).map((w) => w.frame) });
    await s.shot(page, 'control-no-replay-asked');
    await s.tap(page, 'popup-cancel');
    await s.waitFor(page, () => window.__p6.look().popup === null, null, 5_000);
    await sleep(500);

    // ---- c: bound again (the socket dropped while waiting), not the owner, G is ready ---------------------------------------
    await s.seatAgain(page, player, (w) => { w.join(H); w.join(G); }, { seats: 4 });
    world.setReady(G.uid);
    await s.ready(page);
    seq = await s.seq(page);
    from = world.front.wire.length;
    const droppedAt = Date.now();
    world.table.seat(me).bound.cut();
    const again = await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 202);
    await sleep(SETTLE_MS);
    t = await s.table(page);
    const reconnect = sent(world, from).map((w) => (w.frame[0] === 6 ? `6:${w.frame[3]?.cmd}` : w.frame[0]));
    s.check('c: the dropped socket is opened again on the slot\'s path, logged in, and — on cmd 100 with lr — JoinRoom is sent for the room',
      again !== null && reconnect.includes(1) && sent(world, from).some((w) => w.frame[0] === 3 && w.frame[2] === world.table.rid && w.path === s.socketPath(1)),
      { sent: reconnect, backAfterMs: again ? again.at - droppedAt : null });
    s.check('c (bound again, my flag gone with the old socket): SẴN SÀNG is up, my ready icon off, G\'s ready icon on',
      t.state === 'WAITING' && t.buttons.ready && !t.me.ready && other(t, G.uid)?.ready === true && other(t, H.uid)?.owner === true,
      { buttons: t.buttons, me: { ready: t.me.ready }, g: other(t, G.uid) });
    const cleared = (await s.calls(page, seq)).find((c) => c.fn === 'TienLenFullScreenGameView.initUI');
    s.measure('S1.c table blank for ms (from [1,true] to the 202 taken)', again && cleared ? again.at - cleared.at : null);
    await s.shot(page, 'c-bound-again');
    await s.ready(page);
    t = await s.table(page);
    s.check('c: getting ready again works (cmd 5 sent, echo, icon)', t.me.ready && !t.buttons.ready, { buttons: t.buttons });

    // ---- d: bound again, the real seat OWNS the table, G is ready ------------------------------------------------------------
    await s.seatAgain(page, player, null, { seats: 4 });
    world.join(G);
    world.setReady(G.uid);
    await s.waitTable(page, (tt) => tt.buttons.start);
    t = await s.table(page);
    s.check('the first to sit owns the table: no SẴN SÀNG; BẮT ĐẦU comes up when another seat gets ready',
      t.me.owner && !t.buttons.ready && t.buttons.start, { buttons: t.buttons, me: { owner: t.me.owner } });
    seq = await s.seq(page);
    world.table.seat(me).bound.cut();
    await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 202);
    await sleep(SETTLE_MS);
    t = await s.table(page);
    s.check('d (bound again, I own the table): BẮT ĐẦU is up again after the 202 and the cmd 5 of G',
      t.me.owner && t.buttons.start && !t.buttons.ready && other(t, G.uid)?.ready === true, { buttons: t.buttons, g: other(t, G.uid) });
    await s.shot(page, 'd-bound-again-owner');

    // ---- f: stayed bound, the real seat OWNED the table and it is handed to G (an owner that sat still, §5.10) --------------
    await s.seatAgain(page, player, null, { seats: 4 });
    world.join(G);
    world.join(K);
    world.setReady(G.uid);
    world.setReady(K.uid);
    await s.waitTable(page, (tt) => tt.buttons.start);
    seq = await s.seq(page);
    world.changeOwner(G.uid);
    await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 202);
    await sleep(STAYS_MS);
    t = await s.table(page);
    s.check('f: the table view took 203, 202, then the cmd 5 of K', (await s.tookSince(page, seq)).join() === '203,202,5', await s.tookSince(page, seq));
    s.check("f (I owned the table, it is now G's table): G is marked owner, K ready, I am not; SẴN SÀNG is up — and BẮT ĐẦU is STILL up: neither a 203 naming another seat nor a 202 takes it down",
      !t.me.owner && other(t, G.uid)?.owner === true && other(t, K.uid)?.ready === true && t.buttons.ready && t.buttons.start,
      { buttons: t.buttons, me: { owner: t.me.owner, ready: t.me.ready }, g: other(t, G.uid) });
    await s.shot(page, 'f-old-owner');
    from = world.front.wire.length;
    await s.tap(page, 'start');
    await s.waitFor(page, () => window.__p6.look().popup !== null, null, 5_000);
    const question = (await s.look(page)).popup;
    s.check('f: the stale BẮT ĐẦU, tapped, sends nothing and asks "Có người chơi chưa sẵn sàng, bạn có muốn chơi không?" (the new owner has no ready icon)',
      question === NOT_ALL_READY && sent(world, from).length === 0, { popup: question, sent: sent(world, from).map((w) => w.frame) });
    await s.shot(page, 'f-old-owner-asked');
    await sleep(500);
    await s.tap(page, 'popup-ok');
    await s.waitTable(page, (tt) => tt.me.ready, null, 5_000);
    await sleep(500);
    t = await s.table(page);
    s.check('f: answered yes, it sends [5,"Simms",rid,{cmd:5}] — to the server a seat getting ready — and the echo leaves the old owner ready, both buttons down',
      sent(world, from).filter((w) => w.frame[0] === 5 && w.frame[3]?.cmd === 5).length === 1 && !t.buttons.start && !t.buttons.ready && t.me.ready,
      { sent: sent(world, from).map((w) => w.frame), buttons: t.buttons, ready: t.me.ready });
    // What takes a stale BẮT ĐẦU down without a reconnect or a deal: any 200 t=2 (removePlayer ends in checkBeginButtonState,
    // TLFS:1449-1457) — here one naming a uid that sits nowhere. An observation for whoever decides, not a design.
    await s.seatAgain(page, player, null, { seats: 4 });
    world.join(G);
    world.join(K);
    world.setReady(G.uid);
    world.setReady(K.uid);
    await s.waitTable(page, (tt) => tt.buttons.start);
    seq = await s.seq(page);
    world.changeOwner(G.uid);
    await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 202);
    await sleep(SETTLE_MS);
    world.toSeat(me, frames.gone('nobody-sits-here'));
    await sleep(SETTLE_MS);
    t = await s.table(page);
    s.check('f: a 200 t=2 naming a uid that sits nowhere takes the stale BẮT ĐẦU down and changes nothing else (SẴN SÀNG up, three seats, K ready)',
      !t.buttons.start && t.buttons.ready && other(t, G.uid)?.owner === true && other(t, K.uid)?.ready === true && t.others.filter((o) => !o.empty).length === 2,
      { buttons: t.buttons, others: t.others.map((o) => ({ uid: o.uid, owner: o.owner, ready: o.ready })) });
    await s.shot(page, 'f-after-200');

    // ---- "Tự Động Sẵn Sàng": the client answers every 202 of a waiting table with a cmd 5 of its own -------------------------
    await s.seatAgain(page, player, (w) => { w.join(H); w.join(G); }, { seats: 4 });
    await s.tap(page, 'menu');
    await sleep(600);
    from = world.front.wire.length;
    await s.tap(page, 'auto-ready');
    await sleep(600);
    t = await s.table(page);
    s.check('the toggle "Tự Động Sẵn Sàng", turned on at a waiting table, sends nothing by itself', t.autoReady && sent(world, from).length === 0 && t.buttons.ready,
      { autoReady: t.autoReady, sent: sent(world, from).map((w) => w.frame) });
    await s.tap(page, 'menu-close');
    await sleep(600);
    from = world.front.wire.length;
    got = await ownerLeaves(page);
    await sleep(SETTLE_MS);
    t = await s.table(page);
    s.check('with the toggle on, the 202 of the chain makes the client send cmd 5 itself: ready with no tap',
      sent(world, from).filter((w) => w.frame[0] === 5 && w.frame[3]?.cmd === 5).length === 1 && t.me.ready && !t.buttons.ready,
      { sent: sent(world, from).map((w) => w.frame), took: got.took, buttons: t.buttons });
  },
};
