// S11 (docs/THIET-KE-P6.md §5.10; review FC-1 of the card-table frame's core): a START the server REFUSES. The click
// hides BẮT ĐẦU before the server has said a word (TLFS:244-255), and an error frame (cmd 1) is a toast and nothing else
// (TLFS:790-792). Does the button come back by what the server sends after a refusal — the error, and then the ready
// marks told AGAIN to the owner (a cmd 5 of every seat that is ready: TLFS:628-633 looks at the button when a cmd 5 of
// somebody else arrives while this page owns the table)? A table the real client OWNS; G and K are guests the probe plays.
// Control (case a): the error alone — the dead end the replay exists for.
// Case g asks the other thing the liveness rule of the deal rests on: an OWNER's page never sends cmd 5 by itself, with
// "Tự Động Sẵn Sàng" on and the tab hidden — while the same page, once it is a guest, does.
import { sleep, sent } from './lib.mjs';

const G = { uid: 'g2', dn: 'khach002' };
const K = { uid: 'k3', dn: 'khach003' };
const SETTLE_MS = 400;            // frames of one burst
const STAYS_MS = 2_500;           // long enough for anything the client would do by itself
const GAME_CLOSED = 'Game đang tạm dừng để bảo trì. Vui lòng quay lại sau.';   // TableWords.GameClosed
const BUSY = 'Hệ thống đang bận, vui lòng thử lại.';                            // TableWords.Busy
const NOT_ALL_READY = 'Có người chơi chưa sẵn sàng, bạn có muốn chơi không?';   // TLFS:248

export default {
  id: 'S11',
  title: 'a START the server refuses: the error alone leaves the owner no button; the ready marks told again bring BẮT ĐẦU back',
  async run(s) {
    const world = s.world;
    const other = (t, uid) => t.others.find((o) => o.uid === uid) ?? null;
    const starts = (from) => sent(world, from).filter((w) => w.frame[0] === 5 && w.frame[3]?.cmd === 5);
    const toastIs = (page, text) => s.waitFor(page, (wanted) => {
      const t = window.__p6.toast();
      return Boolean(t && t.on && t.text === wanted);
    }, text, 5_000);
    // BẮT ĐẦU tapped, up to its cmd 5 on the wire: the frames the client sent, and the table right after.
    const tapStart = async (page) => {
      const from = world.front.wire.length;
      if (!(await s.tap(page, 'start'))) throw new Error('BẮT ĐẦU takes no tap');
      await world.until((w) => w.direction === 'in' && w.frame?.[0] === 5 && w.frame[3]?.cmd === 5, 5_000, 'the cmd 5 of BẮT ĐẦU', from).catch(() => null);
      await sleep(SETTLE_MS);
      return { sent: starts(from), table: await s.table(page) };
    };

    // ---- a (control): refused with words alone --------------------------------------------------------------------------------
    world.table.seats = 4;
    const { page, player } = await s.playerAtTable({ seats: 4 });
    const me = player.uid;
    world.join(G);
    world.setReady(G.uid);
    await s.waitTable(page, (tt) => tt.buttons.start);
    let t = await s.table(page);
    s.check('the first to sit owns the table: BẮT ĐẦU comes up when a guest gets ready, no SẴN SÀNG',
      t.me.owner && t.buttons.start && !t.buttons.ready && other(t, G.uid)?.ready === true && t.state === 'WAITING', { buttons: t.buttons, me: { owner: t.me.owner } });
    let got = await tapStart(page);
    s.check('a: BẮT ĐẦU, tapped, sends exactly one [5,"Simms",rid,{cmd:5}] and hides itself before the server has answered',
      got.sent.length === 1 && got.sent[0].frame[2] === world.table.rid && !got.table.buttons.start, { sent: got.sent.map((w) => w.frame), buttons: got.table.buttons });
    let from = world.front.wire.length;
    let seq = await s.seq(page);
    world.toSeat(me, [5, { cmd: 1, mgs: GAME_CLOSED }]);
    const toastA = await toastIs(page, GAME_CLOSED);
    await sleep(STAYS_MS);
    t = await s.table(page);
    s.check('a (control — the refusal is words alone): the toast shows them; BẮT ĐẦU is down and STAYS down; no SẴN SÀNG; G is still marked ready; the client sends nothing: nobody has a button to press',
      toastA && !t.buttons.start && !t.buttons.ready && other(t, G.uid)?.ready === true && t.me.owner && t.state === 'WAITING' && sent(world, from).length === 0
      && (await s.tookSince(page, seq)).join() === '1',
      { toast: toastA, buttons: t.buttons, g: other(t, G.uid), sent: sent(world, from).map((w) => w.frame), took: await s.tookSince(page, seq) });
    await s.shot(page, 'a-refused-words-alone');

    // ---- b: the ready mark told again -----------------------------------------------------------------------------------------
    seq = await s.seq(page);
    world.toSeat(me, [5, { cmd: 5, uid: G.uid }]);
    const backB = await s.waitTable(page, (tt) => tt.buttons.start, null, 5_000);
    await sleep(SETTLE_MS);
    t = await s.table(page);
    s.check('b: a cmd 5 of the ready guest, told again, brings BẮT ĐẦU back; G\'s icon is on as before; the owner is not marked ready',
      backB && t.buttons.start && !t.buttons.ready && other(t, G.uid)?.ready === true && !t.me.ready && t.me.owner && (await s.tookSince(page, seq)).join() === '5',
      { buttons: t.buttons, g: other(t, G.uid), took: await s.tookSince(page, seq) });
    await s.shot(page, 'b-start-is-back');
    got = await tapStart(page);
    s.check('b: tapped again, it sends exactly one cmd 5 and hides itself', got.sent.length === 1 && !got.table.buttons.start,
      { sent: got.sent.map((w) => w.frame), buttons: got.table.buttons });

    // ---- e: through the "not everybody is ready" question ------------------------------------------------------------------------
    world.join(K);
    await s.waitTable(page, (tt, uid) => tt.others.some((o) => o.uid === uid), K.uid);
    world.toSeat(me, [5, { cmd: 5, uid: G.uid }]);
    await s.waitTable(page, (tt) => tt.buttons.start, null, 5_000);
    from = world.front.wire.length;
    await s.tap(page, 'start');
    await s.waitFor(page, () => window.__p6.look().popup !== null, null, 5_000);
    const asked = (await s.look(page)).popup;
    const beforeYes = sent(world, from).length;
    await sleep(500);
    await s.tap(page, 'popup-ok');
    await world.until((w) => w.direction === 'in' && w.frame?.[0] === 5 && w.frame[3]?.cmd === 5, 5_000, 'the cmd 5 after the question', from).catch(() => null);
    await s.waitFor(page, () => window.__p6.look().popup === null, null, 5_000);
    await sleep(SETTLE_MS);
    t = await s.table(page);
    s.check('e: with a seat that is not ready BẮT ĐẦU asks first and sends nothing; answered yes, it sends one cmd 5 and hides the button all the same',
      asked === NOT_ALL_READY && beforeYes === 0 && starts(from).length === 1 && !t.buttons.start, { popup: asked, sent: sent(world, from).map((w) => w.frame), buttons: t.buttons });
    seq = await s.seq(page);
    world.toSeat(me, [5, { cmd: 1, mgs: BUSY }]);
    world.toSeat(me, [5, { cmd: 5, uid: G.uid }]);
    const backE = await s.waitTable(page, (tt) => tt.buttons.start, null, 5_000);
    await sleep(SETTLE_MS);
    t = await s.table(page);
    s.check('e: refused with cmd 1 and the mark of the one ready seat: BẮT ĐẦU is back; K is still not ready',
      backE && t.buttons.start && other(t, G.uid)?.ready === true && other(t, K.uid)?.ready === false && (await s.tookSince(page, seq)).join() === '1,5',
      { buttons: t.buttons, took: await s.tookSince(page, seq) });
    from = world.front.wire.length;
    await s.tap(page, 'start');
    await s.waitFor(page, () => window.__p6.look().popup !== null, null, 5_000);
    s.check('e: tapped again it asks again (K is still not ready) and sends nothing', (await s.look(page)).popup === NOT_ALL_READY && sent(world, from).length === 0,
      { popup: (await s.look(page)).popup, sent: sent(world, from).map((w) => w.frame) });
    await s.tap(page, 'popup-cancel');
    await s.waitFor(page, () => window.__p6.look().popup === null, null, 5_000);
    await sleep(500);

    // ---- c: as the server sends it — one burst, two marks — and the table goes on ----------------------------------------------
    world.setReady(K.uid);
    await s.waitTable(page, (tt, uid) => tt.others.some((o) => o.uid === uid && o.ready), K.uid);
    got = await tapStart(page);
    s.check('c: everybody ready: BẮT ĐẦU sends its cmd 5 with no question and hides itself', got.sent.length === 1 && !got.table.buttons.start && (await s.look(page)).popup === null,
      { sent: got.sent.map((w) => w.frame), buttons: got.table.buttons });
    seq = await s.seq(page);
    const sentAt = Date.now();
    world.toSeat(me, [5, { cmd: 1, mgs: BUSY }]);
    world.toSeat(me, [5, { cmd: 5, uid: G.uid }]);
    world.toSeat(me, [5, { cmd: 5, uid: K.uid }]);
    const backC = await s.waitTable(page, (tt) => tt.buttons.start, null, 5_000);
    const backAt = Date.now();
    const toastC = await toastIs(page, BUSY);
    await sleep(SETTLE_MS);
    t = await s.table(page);
    s.measure('S11.c BẮT ĐẦU back after the burst was sent, ms (polled every 50 ms)', backC ? backAt - sentAt : null);
    s.check('c: the burst cmd 1, cmd 5 {G}, cmd 5 {K} is taken in that order; the toast shows the words; BẮT ĐẦU is back; both guests are marked ready',
      backC && toastC && t.buttons.start && !t.buttons.ready && other(t, G.uid)?.ready === true && other(t, K.uid)?.ready === true && (await s.tookSince(page, seq)).join() === '1,5,5',
      { toast: toastC, buttons: t.buttons, took: await s.tookSince(page, seq) });
    await s.shot(page, 'c-burst');
    got = await tapStart(page);
    const dealt = await s.deal(page, player, { first: me });
    await s.waitTable(page, (tt) => tt.state === 'PLAYING' && tt.hand.length === 13, null, 10_000);
    t = await s.table(page);
    s.check('c: the next BẮT ĐẦU sends its cmd 5 and the deal that answers it is a round like any other: PLAYING, 13 cards, no BẮT ĐẦU',
      got.sent.length === 1 && dealt.takenAt >= dealt.sentAt && t.state === 'PLAYING' && t.hand.length === 13 && !t.buttons.start && !t.buttons.ready,
      { sent: got.sent.map((w) => w.frame), state: t.state, cards: t.hand.length, buttons: t.buttons });

    // ---- d: a table of two seats -------------------------------------------------------------------------------------------------
    await s.seatAgain(page, player, null, { seats: 2 });
    world.join(G);
    world.setReady(G.uid);
    await s.waitTable(page, (tt) => tt.buttons.start);
    got = await tapStart(page);
    world.toSeat(me, [5, { cmd: 1, mgs: GAME_CLOSED }]);
    world.toSeat(me, [5, { cmd: 5, uid: G.uid }]);
    const backD = await s.waitTable(page, (tt) => tt.buttons.start, null, 5_000);
    await sleep(SETTLE_MS);
    t = await s.table(page);
    s.check('d (a table of two): refused with cmd 1 and the guest\'s mark, BẮT ĐẦU is back there too',
      got.sent.length === 1 && !got.table.buttons.start && backD && t.buttons.start && t.seats === 2 && other(t, G.uid)?.ready === true,
      { sent: got.sent.map((w) => w.frame), seats: t.seats, buttons: t.buttons });
    await s.shot(page, 'd-two-seats');

    // ---- g: an owner's page, "Tự Động Sẵn Sàng" on, the tab hidden ------------------------------------------------------------
    await s.tap(page, 'menu');
    await sleep(600);
    await s.tap(page, 'auto-ready');
    await sleep(600);
    await s.tap(page, 'menu-close');
    await sleep(600);
    t = await s.table(page);
    from = world.front.wire.length;
    const hidden = await s.hideTab(page);
    await sleep(1_000);
    seq = await s.seq(page);
    world.snapshotTo(world.table.seat(me));          // a 202 naming this page the owner (C), and G's mark after it
    await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 202, 5_000);
    await sleep(STAYS_MS);
    const asOwner = sent(world, from, { pings: true }).map((w) => w.frame);
    s.check('g: the owner\'s page, "Tự Động Sẵn Sàng" on and the tab hidden, takes a 202 and sends NOTHING: an owner never says cmd 5 by itself',
      t.autoReady && hidden.paused && asOwner.length === 0 && (await s.tookSince(page, seq)).includes(202), { autoReady: t.autoReady, paused: hidden.paused, sent: asOwner, took: await s.tookSince(page, seq) });
    from = world.front.wire.length;
    seq = await s.seq(page);
    world.changeOwner(G.uid);                        // 203 {G}, a new 202: this page is a guest now, still hidden
    await s.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 202, 5_000);
    await sleep(STAYS_MS);
    const asGuest = sent(world, from, { pings: true }).map((w) => w.frame);
    s.check('g: the SAME page, a guest now and still hidden, answers the 202 after the 203 with one cmd 5 of its own',
      asGuest.length === 1 && asGuest[0][0] === 5 && asGuest[0][3]?.cmd === 5 && (await s.tookSince(page, seq)).slice(0, 2).join() === '203,202',
      { sent: asGuest, took: await s.tookSince(page, seq) });
  },
};
