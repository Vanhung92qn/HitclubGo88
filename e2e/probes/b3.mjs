// B3 (docs/HOP-DONG-MAU-BINH.md §2, §6): coming back. The server closes the client's socket; the client logs in again,
// cmd 100 names its room (lr), it sends JoinRoom, and the Binh 202 rebuilds the round — gS 4 with re:true, its own cs
// and pS, its rr when it declared; in the result phase gS 5 with fi, the result played on from where rmT says.
import { hand } from './b-hands.mjs';

const G = { uid: 'g2', dn: 'khach002' };
const STAKE = 1000;
const MINE = hand('As Ac 7d 7h 2s | Ks Kd 9c 8h 3s | Qs Jd 4c');
const DRAGON = hand('As 2c 3d 4h 5s | 6s 7c 8d 9h Ts | Jc Qd Kh');
const OTHER = hand('Ts Tc 5d 5h 6s | Qc Qd 2c 3c 4d | Ad Kc 9s');
const BACK_MS = 30_000;

export default {
  id: 'B3',
  title: 'a dropped socket: the 202 of a running round (re, cs, pS, rr) and of the result phase (fi, rmT) rebuild it',
  async run(s) {
    const world = s.world;
    const { page, player } = await s.playerAtTable({ stake: STAKE });
    const me = player.uid;
    world.join(G);

    const newRound = async (cards) => {
      world.endRound();
      world.snapshotTo(world.table.seat(me));
      await s.waitBinh(page, (x) => x.state === 'WAITING', null, 5000);
      world.table.seat(me).ready = true;
      world.setReady(G.uid);
      const at = await s.seq(page);
      world.deal({ hands: { [me]: cards } });
      await s.call(page, 'Binh.startGame', at, () => true, 5000);
      await s.waitBinh(page, (x) => x.layer, null, 10_000);
    };
    // The socket closed by the server; resolves when the client is back at the table with the 202 taken.
    const dropAndComeBack = async () => {
      const seq = await s.seq(page);
      const from = world.front.wire.length;
      world.table.seat(me).bound.close(1012);
      await world.until((w) => w.direction === 'out' && w.frame?.[1]?.cmd === 202, BACK_MS, 'the 202 after the client came back', from);
      const taken = await s.call(page, 'Binh.handleMessage', seq, (c) => c.cmd === 202, BACK_MS);
      await page.waitForTimeout(800);
      return taken;
    };

    // ---- (a) arranging, "Xếp Xong" said ----
    await newRound(MINE);
    let from = world.roomLog.length;
    if (!(await s.tapBinh(page, 'done'))) throw new Error('Xếp Xong takes no tap');
    const done = await s.waitSent(603, from, 'cmd 603', 5000);
    await s.waitBinh(page, (x) => x.buttons.again, null, 5000);
    let seq = await s.seq(page);
    await dropAndComeBack();
    let rebuilt = await s.call(page, 'Binh.reconnectLastGame', seq, () => true, 5000);
    let t = await s.binh(page);
    s.check('back mid-round after Xếp Xong: reconnectLastGame with my 13 cards, PLAYING, my rows as I sent them, Xếp Lại up (BV:368-403)',
      rebuilt?.cards === 13 && t.state === 'PLAYING' && JSON.stringify(t.wire) === JSON.stringify(done.body.cs) && t.buttons.again && !t.layer,
      { rebuilt, state: t.state, wire: t.wire, sent: done.body.cs, buttons: t.buttons, layer: t.layer });
    const left = world.table.arrangeEndsAt - Date.now();
    s.check('the arranging clock goes on from rmT, not from 60 (BM:102)', Math.abs(t.remaining - left / 1000) < 3, { remaining: t.remaining, left: left / 1000 });
    await s.shot(page, 'back-arranging');

    // ---- (b) a declared Mậu Binh: rr in my row ----
    await newRound(DRAGON);
    world.declareAs = 10;
    from = world.roomLog.length;
    if (!(await s.tapBinh(page, 'declare'))) throw new Error('Báo Binh takes no tap');
    await s.waitSent(605, from, 'cmd 605', 5000);
    await s.waitBinh(page, (x) => !x.layer, null, 5000);
    seq = await s.seq(page);
    await dropAndComeBack();
    rebuilt = await s.call(page, 'Binh.reconnectLastGame', seq, () => true, 5000);
    const said = await s.call(page, 'Binh.soBaiResponse', seq, (c) => c.uid === me, 5000);
    t = await s.binh(page);
    s.check('back after Báo Binh: rr 10 in my row ⇒ the declaration stands, Xếp Lại hidden (BM:87-98; BV:399)',
      rebuilt?.rr === 10 && said?.r === 10 && !t.buttons.again && !t.buttons.done, { rebuilt, said, buttons: t.buttons });

    // ---- (c) the result phase: fi ----
    const gr = (opponent, sc) => [0, 1, 2].map(() => [{ sc, uid: opponent }]);
    const result = {
      hb: false, hsc: true, hsh: true, hsl: false,
      ps: [
        { uid: me, cs: MINE, gr: gr(G.uid, 1), psh: 3, psl: 0, rp: 0, tp: 6, mX: 5880, m: world.table.seat(me).gold + 5880 },
        { uid: G.uid, cs: OTHER, gr: gr(me, -1), psh: -3, psl: 0, rp: 0, tp: -6, mX: -6000, m: world.table.seat(G.uid).gold - 6000 },
      ],
    };
    await newRound(MINE);
    const total = 3 * (2 + 3) + 3 + 4;   // two compared: ni = 2; three rows, sập hầm, Kết Quả and the table
    seq = await s.seq(page);
    world.finish(result, total * 1000);
    await s.call(page, 'Binh.handleMessage', seq, (c) => c.cmd === 602, 5000);
    await page.waitForTimeout(6000);
    seq = await s.seq(page);
    await dropAndComeBack();
    const replayed = await s.call(page, 'Binh.finishThisGameBinh', seq, (c) => c.resumed === true, 5000);
    const expectedLeft = (world.table.resultEndsAt - (replayed?.at ?? Date.now())) / 1000;
    s.check('back in the result phase: the 202 carries fi and the client plays the result on from rmT (BM:102; BV:952-1018)',
      replayed !== null && replayed.seats === 2 && Math.abs(replayed.remaining - expectedLeft) < 3, { replayed, expectedLeft });
    const over = await s.call(page, 'Binh.handlePendingPlayers', seq, () => true, (total + 10) * 1000);
    t = await s.binh(page);
    s.check('the replayed result ends with the money of the 602 under my name', over !== null && t.me.money === result.ps[0].m,
      { over: over !== null, money: t.me.money, expected: result.ps[0].m });
    await s.shot(page, 'back-result');
  },
};
