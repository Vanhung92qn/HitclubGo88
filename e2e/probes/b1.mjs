// B1 (docs/HOP-DONG-MAU-BINH.md §1-§5): the way of a player to a dealt Mậu Binh round, and what the client sends on it.
// The lobby of gid 4 (one cell a stake, 313 with Mu 0), the Binh 202, the start of the BaseBettingGame family (204 ⇒ the
// owner's cmd 5 is READY, BẮT ĐẦU sends 698, 607 counts down), the deal (600), then arranging: a real drag sends 606, Xếp
// Xong 603, Xếp Lại 604 — each cs in wire order — and Báo Binh 605, refused (cmd 1 c 600) then accepted (603 with r).
// Two seats: the real client (it sits first: it owns the table) and G, played by the probe.
import { STAKES, card } from './b-hands.mjs';
import { frames } from '../stub/maubinh-world.mjs';

const G = { uid: 'g2', dn: 'khach002' };
const SETTLE_MS = 600;

// "Chi 1" a flush, middle a pair of queens, "Chi 3" high cards — sound, in wire order (HOP-DONG §5.1).
const SOUND = [card(2, 2), card(5, 2), card(9, 2), card(11, 2), card(13, 2), card(12, 0), card(12, 1), card(3, 3), card(7, 1), card(8, 0), card(1, 0), card(4, 1), card(6, 3)];
// A dragon: one card of every rank (the client shows BÁO BINH for it, BV:2472-2476, 2939-2953).
const DRAGON = [card(1, 0), card(2, 1), card(3, 2), card(4, 3), card(5, 0), card(6, 1), card(7, 2), card(8, 3), card(9, 0), card(10, 1), card(11, 2), card(12, 3), card(13, 0)];

export default {
  id: 'B1',
  title: 'lobby → seat → 204/5/698/607 → 600, and 606/603/604/605 as the contract says',
  async run(s) {
    const world = s.world;
    const { page, player, asked } = await s.playerAtTable({ stake: 1000 });
    const me = player.uid;
    s.check('313 of a Mậu Binh cell carries gid 4, the stake and Mu 0 (TIV:71-74, 148-156; GPM:161-173)',
      asked.gid === 4 && asked.b === 1000 && asked.Mu === 0, asked);

    let t = await s.binh(page);
    s.check('seated alone: WAITING, the owner, the table anonymous ("Giấu Mặt") until a deal',
      t.state === 'WAITING' && t.host === true && t.incognito === true && /Giấu Mặt/.test(t.table ?? ''), { state: t.state, host: t.host, table: t.table });
    await s.shot(page, 'seated');

    // ---- the start: 204 ⇒ the owner's cmd 5 ----
    world.join(G);
    let from = world.roomLog.length;
    world.promptReady();
    const fives = await s.waitSent(5, from, 'cmd 5 after 204', 5000);
    s.check('after 204 the owner sends cmd 5 by itself (BM:136-141) — a READY, not a start', fives.uid === me, fives);
    await s.waitBinh(page, (x) => x.me.ready, null, 3000);

    world.setReady(G.uid);
    const startUp = await s.waitBinh(page, (x) => x.buttons.start, null, 5000);
    s.check('a guest ready ⇒ the owner sees BẮT ĐẦU (PK:1690-1762)', startUp, (await s.binh(page)).buttons);
    from = world.roomLog.length;
    if (!(await s.tapBinh(page, 'start'))) throw new Error('BẮT ĐẦU takes no tap');
    const start = await s.waitSent(698, from, 'cmd 698 after BẮT ĐẦU', 5000);
    s.check('BẮT ĐẦU sends cmd 698, nothing else (PK:1943-1959: _autoReady for Binh)', start.body.cmd === 698 && Object.keys(start.body).length === 1
      && s.sentInRoom(from).every((e) => e.cmd === 698), s.sentInRoom(from).map((e) => e.cmd));

    let seq = await s.seq(page);
    world.countdown(7000);
    const counted = await s.call(page, 'Binh.startBetting', seq, () => true, 5000);
    s.check('607 {T:7000} starts the table countdown at 7 s (BM:136 → PK:677-689)', counted?.seconds === 7, counted);

    // ---- the deal ----
    seq = await s.seq(page);
    world.deal({ hands: { [me]: SOUND } });
    const dealt = await s.call(page, 'Binh.startGame', seq, () => true, 5000);
    const layerUp = await s.waitBinh(page, (x) => x.layer && x.buttons.done && x.state === 'PLAYING', null, 10_000);
    t = await s.binh(page);
    s.check('600 deals: the arranging layer and Xếp Xong come up, PLAYING, the table no longer anonymous', layerUp && dealt?.cards === 13 && !t.incognito,
      { dealt, state: t.state, layer: t.layer, buttons: t.buttons });
    s.check('the hand the client holds is the 600 in wire order, reversed into its own (BV:579-591)', JSON.stringify(t.wire) === JSON.stringify(SOUND), { wire: t.wire });
    s.check('the client labels each row itself: Chi 3 Mậu Thầu, Chi 2 Đôi, Chi 1 Thùng (BV:2900-2938)',
      t.labels.chi1 === 'Mậu Thầu' && t.labels.chi2 === 'Đôi' && t.labels.chi3 === 'Thùng' && !t.labels.fouled, t.labels);
    s.check('the arranging clock is the client\'s own 60 s (BV:690)', t.remaining > 55 && t.remaining <= 60, { remaining: t.remaining });
    await s.shot(page, 'dealt');

    // ---- 606: a real drag ----
    from = world.roomLog.length;
    const [a, b] = [SOUND[10], SOUND[5]];   // the three-card row's ace onto the middle's first queen
    if (!(await s.drag(page, a, b))) throw new Error('the cards take no drag');
    const moved = await s.waitSent(606, from, 'cmd 606 after a drag', 5000);
    const expected = [...SOUND];
    [expected[10], expected[5]] = [expected[5], expected[10]];
    s.check('a drag of one card onto another sends 606 with the two swapped, in wire order (BV:204-252, 2068-2084)',
      JSON.stringify(moved.body.cs) === JSON.stringify(expected), { sent: moved.body.cs, expected });

    // ---- 603 / 604 ----
    from = world.roomLog.length;
    if (!(await s.tapBinh(page, 'done'))) throw new Error('Xếp Xong takes no tap');
    const done = await s.waitSent(603, from, 'cmd 603 after Xếp Xong', 5000);
    const doneShown = await s.waitBinh(page, (x) => !x.layer && x.buttons.again, null, 5000);
    s.check('Xếp Xong sends 603 with the rows as laid out; the echo closes the layer and shows Xếp Lại (BV:2281-2298)',
      done.body.cs.length === 13 && new Set(done.body.cs).size === 13 && doneShown, { cs: done.body.cs, view: (await s.binh(page)).buttons });

    from = world.roomLog.length;
    if (!(await s.tapBinh(page, 'again'))) throw new Error('Xếp Lại takes no tap');
    const again = await s.waitSent(604, from, 'cmd 604 after Xếp Lại', 5000);
    const reopened = await s.waitBinh(page, (x) => x.layer && x.buttons.done, null, 5000);
    s.check('Xếp Lại sends 604 with no field; the echo 603 iar:false reopens the layer (BV:2300-2355)',
      Object.keys(again.body).length === 1 && reopened, again.body);

    world.toTable(frames.arranged(G.uid, true));
    const guestDone = await s.waitBinh(page, (x, uid) => x.players.some((p) => p.uid === uid && p.done), G.uid, 3000);
    s.check('603 of another seat marks it done, nothing else (BV:1198-1201)', guestDone, (await s.binh(page)).players);

    // ---- 605: a new round with a dragon, refused; another, accepted ----
    // A 600 while the client is PLAYING makes it reconnect (BM:134): a new 202 puts it back to WAITING first.
    const dragonRound = async () => {
      world.endRound();
      world.snapshotTo(world.table.seat(me));
      await s.waitBinh(page, (x) => x.state === 'WAITING', null, 5000);
      world.table.seat(me).ready = true;
      world.table.seat(G.uid).ready = true;
      const at = await s.seq(page);
      world.deal({ hands: { [me]: DRAGON } });
      await s.call(page, 'Binh.startGame', at, () => true, 5000);
      return s.waitBinh(page, (x) => x.layer && x.buttons.declare, null, 10_000);
    };
    // The same cards in the same rows, whatever order the client put them in within a row (it sorts them, sapXepBai BV:2093).
    const sameRows = (cs, hand) => [[0, 5], [5, 10], [10, 13]].every(([i, j]) => JSON.stringify([...cs.slice(i, j)].sort()) === JSON.stringify([...hand.slice(i, j)].sort()));

    const declarable = await dragonRound();
    t = await s.binh(page);
    s.check('a dragon dealt: BÁO BINH comes up and the client names it "Sảnh Rồng" over the middle row (BV:2939-2953)', declarable && t.labels.chi2 === 'Sảnh Rồng',
      { buttons: t.buttons, labels: t.labels });

    world.declareAs = null;
    from = world.roomLog.length;
    seq = await s.seq(page);
    if (!(await s.tapBinh(page, 'declare'))) throw new Error('Báo Binh takes no tap');
    const declared = await s.waitSent(605, from, 'cmd 605 after Báo Binh', 5000);
    const refusedShown = await s.call(page, 'Binh.showNotification', seq, (c) => c.text === 'Báo Binh không thành công!', 5000);
    await page.waitForTimeout(SETTLE_MS);
    t = await s.binh(page);
    s.check('Báo Binh sends 605 with the rows as laid out; {cmd:1,c:600} says "Báo Binh không thành công!" and gives Xếp Xong back (BM:142-144)',
      sameRows(declared.body.cs, DRAGON) && refusedShown !== null && t.buttons.done && !t.buttons.declare,
      { cs: declared.body.cs, refusedShown, buttons: t.buttons });

    const again2 = await dragonRound();
    world.declareAs = 10;
    from = world.roomLog.length;
    seq = await s.seq(page);
    if (!again2 || !(await s.tapBinh(page, 'declare'))) throw new Error('Báo Binh takes no tap in the next round');
    await s.waitSent(605, from, 'cmd 605', 5000);
    const answered = await s.call(page, 'Binh.soBaiResponse', seq, (c) => c.uid === me && c.r === 10, 5000);
    await s.waitBinh(page, (x) => !x.layer, null, 5000);
    await page.waitForTimeout(SETTLE_MS);
    t = await s.binh(page);
    s.check('603 {iar:true, r:10} to the declarer: the layer closes and Xếp Lại stays hidden — a declaration is final (BV:1127-1169, 2287)',
      answered !== null && !t.layer && !t.buttons.again && !t.buttons.done, { answered, buttons: t.buttons, layer: t.layer });
    await s.shot(page, 'declared');
  },
};

export { STAKES };
