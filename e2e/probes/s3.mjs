// S3 (docs/THIET-KE-P6.md §5.10, §9): a seat that sits at the table and is NOT dealt in — it gets a 202 with gS:3 and no
// re — watches the round. What does the client show it, through a round played out and through an instant win, and
// what does the 202 at the end of the result phase do? A 4-seat table: H owns it and plays G (both the probe's); the
// real client is seated and not ready.
// Control: no 202 gS:3 at the deal — the client stays WAITING through the round.
import { card } from '../stub/tienlen-world.mjs';
import { endRound, instantWin, sleep, sent, spansWhere } from './lib.mjs';

const H = { uid: 'h1', dn: 'chuban01', gold: 500_000 };
const G = { uid: 'g2', dn: 'khach002', gold: 300_000 };
const RESULT_MS = 4000;           // tfeg of the probe's table

export default {
  id: 'S3',
  title: 'a seat not dealt in watches by 202 gS:3: what it sees in a round, at a normal end, at an instant win, and after the 202 that follows',
  async run(s) {
    const world = s.world;
    const other = (t, uid) => t.others.find((o) => o.uid === uid) ?? null;
    const arrange = (w) => { w.join(H); w.join(G); w.table.resultMs = RESULT_MS; };
    const amounts = (t) => ({ me: t.me.amount, h: other(t, H.uid)?.amount ?? null, g: other(t, G.uid)?.amount ?? null });
    const money = (t) => ({ me: t.me.money, h: other(t, H.uid)?.money ?? null, g: other(t, G.uid)?.money ?? null });

    // ---- 1. seated before the deal, SẴN SÀNG never tapped --------------------------------------------------------------------
    world.table.seats = 4;
    arrange(world);
    const { page, player } = await s.playerAtTable({ seats: 4 });
    const me = player.uid;
    world.setReady(G.uid);
    await s.waitTable(page, (tt, uid) => tt.others.some((o) => o.uid === uid && o.ready), G.uid);
    let seq = await s.seq(page);
    world.deal({ first: H.uid });
    await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 202);
    await sleep(400);
    let t = await s.table(page);
    s.check('1a (202 gS:3, no re, at the deal): VIEWING; the other seats are no longer anonymous; no card is drawn for anyone; no countdown yet',
      t.state === 'VIEWING' && other(t, H.uid)?.anonymous === false && other(t, G.uid)?.anonymous === false && t.hand.length === 0
        && t.others.every((o) => o.cards === 0 && !o.clock) && (await s.tookSince(page, seq)).join() === '202',
      { state: t.state, took: await s.tookSince(page, seq), others: t.others.filter((o) => !o.empty).map((o) => ({ uid: o.uid, anonymous: o.anonymous, name: o.name, cards: o.cards, clock: o.clock })) });
    s.check('1a: the SẴN SÀNG button that was up before the deal is STILL up for the watching seat (a 202 only ever puts it up, TLFS:1476)', t.buttons.ready, t.buttons);
    await s.shot(page, '1-watching-after-deal');
    let from = world.front.wire.length;
    await s.tap(page, 'ready');
    await sleep(700);
    t = await s.table(page);
    const tapped = sent(world, from).map((w) => w.frame);
    s.check('1a: tapped in the middle of the round, it sends [5,"Simms",rid,{cmd:5}]; with no echo nothing changes on the page',
      tapped.length === 1 && tapped[0][0] === 5 && tapped[0][3]?.cmd === 5 && t.buttons.ready && !t.me.ready && t.state === 'VIEWING', { sent: tapped, buttons: t.buttons });

    seq = await s.seq(page);
    world.play(H.uid, [card(5, 1)], G.uid);
    await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 251);
    await sleep(500);
    t = await s.table(page);
    s.check('1b (a play by H): the countdown moves to G; no card shows on the table (the play pops from an empty stack)',
      other(t, G.uid)?.clock === true && other(t, H.uid)?.clock === false && t.onTable.length === 0, { g: other(t, G.uid), onTable: t.onTable });
    await s.shot(page, '1-watching-a-play');
    const passAt = Date.now();
    world.pass(G.uid, H.uid, { newTrick: true });
    await sleep(1800);
    t = await s.table(page);
    const bubble = spansWhere(await s.samples(page, passAt), (x) => Boolean(x.table && x.table.others.some((o) => o.uid === G.uid && o.bubble === 'Bỏ')), Date.now());
    s.measure('S3.1 "Bỏ" on a seat, as a watcher sees it (ms)', bubble.map((b) => b.ms));
    s.check('1b (a pass by G): "Bỏ" shows on G\'s seat, for under a second (the watcher counts no opponent with cards, so every pass is a new trick to it); the countdown moves to H',
      bubble.length === 1 && bubble[0].ms >= 500 && bubble[0].ms <= 1300 && other(t, H.uid)?.clock === true, { bubbleMs: bubble.map((b) => b.ms), h: other(t, H.uid)?.clock });

    seq = await s.seq(page);
    const endedAt = Date.now();
    endRound(world, { winner: H.uid, lastPlay: [card(9, 2)] });
    await s.call(page, 'TienLenFullScreenGameView.finishThisGame', seq);
    await sleep(700);
    t = await s.table(page);
    s.check('1c (252 with fP): the result shows — "+" on the winner\'s seat, "-" on the loser\'s, nothing on mine — and the seats\' money is the 252\'s',
      String(amounts(t).h).startsWith('+') && String(amounts(t).g).startsWith('-') && amounts(t).me === null && t.state === 'VIEWING',
      { amounts: amounts(t), money: money(t), state: t.state });
    await s.shot(page, '1-watching-result');
    await s.waitTable(page, (tt) => tt.state === 'WAITING', null, RESULT_MS + 5_000);
    const waitingAt = Date.now();
    t = await s.table(page);
    s.measure('S3.1 from the 252 to WAITING on the watcher\'s page (ms; tfeg 4000)', waitingAt - endedAt);
    s.check('1c: tfeg after the 252 the watching client is WAITING by itself, SẴN SÀNG up', t.state === 'WAITING' && t.buttons.ready && !t.me.ready, { state: t.state, buttons: t.buttons });
    seq = await s.seq(page);
    world.setReady(G.uid);
    world.snapshotTo(world.table.seat(me));
    await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 5);
    await sleep(300);
    t = await s.table(page);
    s.check('1d (the 202 of a waiting table + the replays, after the result phase): WAITING, SẴN SÀNG up, the ready icon of G on — and the seats are NOT anonymous again: once shown, a seat that stays is shown for good',
      t.state === 'WAITING' && t.buttons.ready && other(t, G.uid)?.ready === true && other(t, G.uid)?.anonymous === false && other(t, H.uid)?.anonymous === false,
      { state: t.state, buttons: t.buttons, g: other(t, G.uid) });
    from = world.front.wire.length;
    await s.ready(page);
    s.check('1d: SẴN SÀNG, tapped, gets the seat ready for the next round', (await s.table(page)).me.ready && sent(world, from).length === 1, sent(world, from).map((w) => w.frame));

    // ---- 2. sat down in the middle of a round ---------------------------------------------------------------------------------
    await s.seatAgain(page, player, (w) => {
      arrange(w);
      w.setReady(G.uid);
      w.deal({ first: H.uid });
      w.play(H.uid, [card(5, 1)], G.uid);
    }, { seats: 4 });
    await sleep(400);
    t = await s.table(page);
    s.check('2 (sat down mid-round: the 202 of the JoinRoom says gS:3): VIEWING, NO SẴN SÀNG button, the others not anonymous, no cards, no countdown',
      t.state === 'VIEWING' && !t.buttons.ready && other(t, H.uid)?.anonymous === false && t.others.every((o) => o.cards === 0 && !o.clock) && t.hand.length === 0,
      { state: t.state, buttons: t.buttons, others: t.others.filter((o) => !o.empty).map((o) => ({ uid: o.uid, anonymous: o.anonymous, cards: o.cards, clock: o.clock })) });
    await s.shot(page, '2-sat-down-mid-round');
    seq = await s.seq(page);
    endRound(world, { winner: G.uid, lastPlay: [card(9, 2)] });
    await s.call(page, 'TienLenFullScreenGameView.finishThisGame', seq);
    await sleep(700);
    t = await s.table(page);
    s.check('2 (252 with fP): the result shows on the two seats', String(amounts(t).g).startsWith('+') && String(amounts(t).h).startsWith('-'), amounts(t));
    await s.waitTable(page, (tt) => tt.state === 'WAITING', null, RESULT_MS + 5_000);
    t = await s.table(page);
    s.check('2: tfeg after the 252 the client is WAITING and puts SẴN SÀNG up by itself — before any 202', t.state === 'WAITING' && t.buttons.ready, { state: t.state, buttons: t.buttons });

    // ---- 3. an instant win, watched: 202 gS:3 then the 252 without fP ----------------------------------------------------------
    await s.seatAgain(page, player, arrange, { seats: 4 });
    world.setReady(G.uid);
    await s.waitTable(page, (tt, uid) => tt.others.some((o) => o.uid === uid && o.ready), G.uid);
    seq = await s.seq(page);
    instantWin(world, { winner: H.uid });
    await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 252);
    await sleep(RESULT_MS + 4_500);
    t = await s.table(page);
    let calls = await s.calls(page, seq);
    s.check('3 (instant win watched, 202 gS:3 first): the client goes to WAITING at once and shows NOTHING of it — no result on any seat, the money at the seats still that of before the round, finishThisGame never runs',
      t.state === 'WAITING' && amounts(t).h === null && amounts(t).g === null && money(t).h === '500K' && money(t).g === '300K'
        && !calls.some((c) => c.fn === 'TienLenFullScreenGameView.finishThisGame') && calls.some((c) => c.fn === 'TienLenFullScreenGameView.startGame' && c.instantWin && c.cards === 0),
      { state: t.state, amounts: amounts(t), money: money(t), took: await s.tookSince(page, seq) });
    s.check('3: SẴN SÀNG, up since before the deal, is still up; the ready icons are gone', t.buttons.ready && other(t, G.uid)?.ready === false, { buttons: t.buttons, g: other(t, G.uid)?.ready });
    await s.shot(page, '3-instant-win-watched');
    seq = await s.seq(page);
    world.snapshotTo(world.table.seat(me));
    await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 202);
    await sleep(300);
    t = await s.table(page);
    s.check('3 (the 202 after the result phase): only now do the seats show the money of after the round (526K and 274K)',
      t.state === 'WAITING' && t.buttons.ready && money(t).h === '526K' && money(t).g === '274K', { money: money(t) });

    // ---- 4. an instant win, and the watching seat gets NO 202 gS:3: the 252 alone ----------------------------------------------
    await s.seatAgain(page, player, arrange, { seats: 4 });
    world.setReady(G.uid);
    await s.waitTable(page, (tt, uid) => tt.others.some((o) => o.uid === uid && o.ready), G.uid);
    seq = await s.seq(page);
    instantWin(world, { winner: H.uid, watchersSnapshot: false });
    await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 252);
    await sleep(RESULT_MS + 4_500);
    t = await s.table(page);
    calls = await s.calls(page, seq);
    s.check('4 (instant win, the 252 alone): the same nothing — WAITING, no result, SẴN SÀNG up, the seats still anonymous',
      t.state === 'WAITING' && amounts(t).h === null && t.buttons.ready && !calls.some((c) => c.fn === 'TienLenFullScreenGameView.finishThisGame') && other(t, H.uid)?.anonymous === true,
      { state: t.state, amounts: amounts(t), buttons: t.buttons, anonymous: other(t, H.uid)?.anonymous });

    // ---- control: a round played out, and the seat not dealt in gets no 202 gS:3 -----------------------------------------------
    await s.seatAgain(page, player, arrange, { seats: 4 });
    world.setReady(G.uid);
    await s.waitTable(page, (tt, uid) => tt.others.some((o) => o.uid === uid && o.ready), G.uid);
    seq = await s.seq(page);
    world.deal({ first: H.uid, watchersSnapshot: false });
    world.play(H.uid, [card(5, 1)], G.uid);
    await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 251);
    await sleep(500);
    t = await s.table(page);
    s.check('control (no 202 gS:3 at the deal): the client stays WAITING while the round runs, the seats stay anonymous; the countdown still follows the 251',
      t.state === 'WAITING' && other(t, H.uid)?.anonymous === true && other(t, G.uid)?.clock === true, { state: t.state, anonymous: other(t, H.uid)?.anonymous, clock: other(t, G.uid)?.clock });
    seq = await s.seq(page);
    endRound(world, { winner: H.uid, lastPlay: [card(9, 2)] });
    await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 252);
    await sleep(1200);
    t = await s.table(page);
    calls = await s.calls(page, seq);
    s.check('control: the 252 of a round played out is taken as an instant win — a deal of no cards (startGame), finishThisGame never runs, NO result on any seat',
      amounts(t).h === null && amounts(t).g === null && !calls.some((c) => c.fn === 'TienLenFullScreenGameView.finishThisGame')
        && calls.some((c) => c.fn === 'TienLenFullScreenGameView.startGame' && c.instantWin && c.cards === 0), { amounts: amounts(t), state: t.state });
    await s.shot(page, 'control-no-gs3-result');
  },
};
