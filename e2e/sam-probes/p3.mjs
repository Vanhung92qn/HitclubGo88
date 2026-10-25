// P3 (docs/HOP-DONG-SAM-LOC.md §3): a dealt seat that comes back to its round — a 202 with re:1 — while the seats are asked
// (gS 3) and while they play (gS 4); a 202 that says gS 3 in the middle of the play (why the play is gS 4); and a seat that
// was not dealt in and watches (gS 3, no re).
import { MY_HAND, endWith, plainEnd } from './hands.mjs';
import { sleep } from './lib.mjs';

const H = { uid: 'h1', dn: 'chuban01' };

export default {
  id: 'P3',
  title: 'a seat that comes back to its round while the seats are asked and while they play; a seat that watches',
  async run(s) {
    const world = s.world;
    world.join(H);
    const { page, player } = await s.playerAtTable({ seats: 2 });
    const me = player.uid;
    const seatOf = (uid) => world.table.seat(uid);

    // ---- a. asked, not answered yet ---------------------------------------------------------------------------------------------
    await s.ready(page);
    let seq = await s.samSeq(page);
    world.deal({ hands: { [me]: MY_HAND }, declaringMs: 7_000 });
    await s.samCall(page, 'SamFullScreenGameView.finishPhatBai', seq);
    seq = await s.samSeq(page);
    world.snapshotTo(seatOf(me));
    const back = await s.samCall(page, 'SamFullScreenGameView.setBaoSamState', seq);
    const resumed = await s.samCall(page, 'SamFullScreenGameView.reconnectLastGame', seq);
    await sleep(300);
    let t = await s.sam(page);
    s.check('gS 3, re 1, my row without icbs: my ten cards, the opponent\'s ten backs, the two buttons and the bar — the bar from rmT, not from the top',
      back !== null && resumed !== null && t.state === 'PLAYING' && t.hand.join() === MY_HAND.join() && t.others[0].cards === 10
      && t.buttons.sam && t.buttons.noSam && t.bar.on && Number(t.bar.progress) < 1 && Number(t.bar.progress) > 0,
      { resumed, state: t.state, hand: t.hand.length, others: t.others[0].cards, buttons: t.buttons, bar: t.bar, remaining: t.remaining });

    // ---- b. asked, and I said "Không Sâm"; so did the other seat ---------------------------------------------------------------
    seatOf(me).answer = 'declined';
    seatOf(H.uid).answer = 'declined';
    seq = await s.samSeq(page);
    world.snapshotTo(seatOf(me));
    await s.samCall(page, 'SamFullScreenGameView.setBaoSamState', seq);
    await sleep(300);
    t = await s.sam(page);
    const words = (await s.samCalls(page, seq)).filter((c) => c.fn === 'GameBaiPlayerView.showResultText').map((c) => `${c.uid}:${c.text}`);
    s.check('icbs on my row and on the other: "Huỷ Sâm" under both, and my two buttons stay down',
      words.includes(`${me}:Huỷ Sâm`) && words.includes(`${H.uid}:Huỷ Sâm`) && !t.buttons.sam && !t.buttons.noSam, { words, buttons: t.buttons });

    // ---- c. playing: the other seat declared and leads -------------------------------------------------------------------------
    world.open(H.uid, { declared: true });
    await sleep(500);
    seq = await s.samSeq(page);
    world.snapshotTo(seatOf(me));
    await s.samCall(page, 'SamFullScreenGameView.reconnectLastGame', seq);
    await sleep(300);
    t = await s.sam(page);
    let said = (await s.samCalls(page, seq)).filter((c) => c.fn === 'GameBaiPlayerView.showResultText').map((c) => `${c.uid}:${c.text}`);
    s.check('gS 4, ib on the declarer\'s row: "Báo Sâm" under it, its clock running (pS 3); no bar, no button of mine',
      said.includes(`${H.uid}:Báo Sâm`) && t.others[0].clock && !t.bar.on && !t.buttons.sam && !t.buttons.play && t.state === 'PLAYING',
      { said, clock: t.others[0].clock, bar: t.bar, buttons: t.buttons });

    // ---- d. playing, my turn to lead -------------------------------------------------------------------------------------------
    world.turn(me);
    seq = await s.samSeq(page);
    world.snapshotTo(seatOf(me));
    await s.samCall(page, 'SamFullScreenGameView.reconnectLastGame', seq);
    await sleep(300);
    t = await s.sam(page);
    s.check('gS 4, my row pS 3, nothing on the table: my clock, ĐÁNH BÀI, no BỎ LƯỢT, no Sâm button',
      t.me.clock && t.buttons.play && !t.buttons.pass && !t.buttons.sam, { clock: t.me.clock, buttons: t.buttons });

    // ---- f. not dealt in: it watches ---------------------------------------------------------------------------------------------
    await endWith(s, page, plainEnd(s, H.uid, me));
    seq = await s.samSeq(page);
    world.deal({ hands: {} });   // H owns the table and is dealt; I am not ready, so I watch
    await s.samCall(page, 'SamFullScreenGameView.handleMessage', seq, (c) => c.cmd === 202);
    await sleep(2_500);
    t = await s.sam(page);
    s.check('a seat not dealt in gets gS 3 without re: VIEWING, no card, no Sâm button, no bar',
      t.state === 'VIEWING' && t.hand.length === 0 && !t.buttons.sam && !t.bar.on, { state: t.state, hand: t.hand.length, buttons: t.buttons, bar: t.bar });

    // ---- e. a 202 that says gS 3 in the middle of the play (last: the two buttons it brings back stay up) -----------------------
    await endWith(s, page, plainEnd(s, H.uid, me));
    await s.ready(page);
    seq = await s.samSeq(page);
    world.deal({ hands: { [me]: MY_HAND } });
    await s.samCall(page, 'SamFullScreenGameView.finishPhatBai', seq);
    world.open(me);
    await sleep(500);
    const frame = world.table.snapshot(me);
    frame[1].gS = 3;
    for (const r of frame[1].ps) if (r.uid === H.uid) r.icbs = true;
    seq = await s.samSeq(page);
    seatOf(me).bound.send(frame);
    await s.samCall(page, 'SamFullScreenGameView.setBaoSamState', seq);
    await sleep(300);
    t = await s.sam(page);
    said = (await s.samCalls(page, seq)).filter((c) => c.fn === 'GameBaiPlayerView.showResultText').map((c) => `${c.uid}:${c.text}`);
    s.check('a seat told gS 3 while it plays: the two Sâm buttons and the bar come back over ĐÁNH BÀI, "Huỷ Sâm" under a row with icbs',
      t.buttons.sam && t.buttons.noSam && t.bar.on && t.buttons.play && said.includes(`${H.uid}:Huỷ Sâm`), { buttons: t.buttons, bar: t.bar, said });
  },
};
