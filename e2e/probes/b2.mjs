// B2 (docs/HOP-DONG-MAU-BINH.md §5.5): the result. Does the client play the 602 the way the contract reads it — the
// three rows, then "So Sập Hầm", "So Sập Làng", "So Binh" as hsh / hsl / hb say, the "Kết Quả", the money — and does the
// result last what the contract's formula says (the server's result phase is built on it)?
// Round 1: three seats compared, the real client scoops both others (the shape measured on Go88's wire: tp 24 / −13 / −11).
// Round 2: the client compared alone, G a Mậu Binh (rr 10), K fouled (rr 1): no rows, only "So Binh".
import { hand } from './b-hands.mjs';

const G = { uid: 'g2', dn: 'khach002' };
const K = { uid: 'k3', dn: 'khach003' };
const STAKE = 100;

// The rows of docs/THIET-KE-MAU-BINH.md §3's round (Games.MauBinh.Tests.SettlementTests): A scoops B and C.
const A = hand('As Ks Qs Js 9s | Ac Ad Kc Kd 2c | Qh Qd 4s');
const B = hand('Ts Tc 5d 5h 6s | Jc Jd 3c 4c 7d | Kh 9h 2d');
const C = hand('8s 8c 8d 2h 3h | 7s 7c 6d 6h 4h | Jh Th 5c');

// What the contract says the client waits from the 602 to handlePendingPlayers (BV:948-1085).
const resultSeconds = ({ compared, hsc, hsh, hsl, hb }) => {
  const ni = 0.8 * (compared - 1) + 2;
  return (hsc ? 3 * (ni + 3) : 0) + (hsh ? 3 : 0) + (hsl ? 3 : 0) + (hb ? 3 : 0) + 4;
};

const cells = (me, others, chi) => others.map(([uid, sc]) => ({ sc: sc[chi], uid })).filter((c) => c.uid !== me);

export default {
  id: 'B2',
  title: 'the 602 plays row by row, then scoops, then So Binh, then the money — and lasts what the formula says',
  async run(s) {
    const world = s.world;
    const { page, player } = await s.playerAtTable({ stake: STAKE });
    const me = player.uid;
    world.join(G);
    world.join(K);
    const gold = world.table.seat(me).gold;

    // ---- round 1 ----
    world.table.seat(me).ready = true;
    world.setReady(G.uid);
    world.setReady(K.uid);
    let seq = await s.seq(page);
    world.deal({ hands: { [me]: A } });
    await s.call(page, 'Binh.startGame', seq, () => true, 5000);
    await s.waitBinh(page, (x) => x.layer, null, 10_000);

    const row = (uid, cs, gr, psh, psl, tp, mX) => ({ uid, cs, gr, psh, psl, rp: 0, tp, mX, m: world.table.seat(uid).gold + mX });
    const one = {
      hb: false, hsc: true, hsh: true, hsl: true,
      ps: [
        row(me, A, [0, 1, 2].map((c) => cells(me, [[G.uid, [1, 1, 1]], [K.uid, [1, 1, 1]]], c)), 6, 12, 24, 2352),
        row(G.uid, B, [0, 1, 2].map((c) => cells(G.uid, [[me, [-1, -1, -1]], [K.uid, [-1, -1, 1]]], c)), -3, -6, -13, -1300),
        row(K.uid, C, [0, 1, 2].map((c) => cells(K.uid, [[me, [-1, -1, -1]], [G.uid, [1, 1, -1]]], c)), -3, -6, -11, -1100),
      ],
    };
    seq = await s.seq(page);
    const expected1 = resultSeconds({ compared: 3, ...one });
    world.finish(one, expected1 * 1000);
    const took = await s.call(page, 'Binh.handleMessage', seq, (c) => c.cmd === 602, 5000);
    const over = await s.call(page, 'Binh.handlePendingPlayers', seq, () => true, (expected1 + 10) * 1000);
    const calls = await s.calls(page, seq);
    const chis = calls.filter((c) => c.fn === 'Binh.showResultForChi').map((c) => c.chi);
    const stages = calls.filter((c) => c.fn === 'Binh.showResult').map((c) => c.stage);
    s.check('rows shown "Chi 1" (gr[0]) first, then Chi 2, then Chi 3; then Sập Hầm, Sập Làng, Kết Quả (BV:951-1085)',
      JSON.stringify(chis) === '[3,2,1]' && JSON.stringify(stages) === '[2,3,1]', { chis, stages });
    const lasted1 = over && took ? (over.at - took.at) / 1000 : null;
    s.measure('round 1: seconds from the 602 to the end of the result', lasted1);
    s.check(`the result lasts what the formula says: ${expected1} s for three compared seats with sập hầm and sập làng`,
      lasted1 !== null && Math.abs(lasted1 - expected1) < 1.0, { lasted: lasted1, expected: expected1 });
    let t = await s.binh(page);
    s.check('after the result: WAITING, and the money under my name is the 602\'s m (BV:2042)', t.state === 'WAITING' && t.me.money === gold + 2352,
      { state: t.state, money: t.me.money, expected: gold + 2352 });
    await s.shot(page, 'round-1-over');

    // ---- round 2: no rows, So Binh ----
    for (const uid of [me, G.uid, K.uid]) world.table.seat(uid).gold += { [me]: 2352, [G.uid]: -1300, [K.uid]: -1100 }[uid];
    world.endRound();
    world.table.seat(me).ready = true;
    world.setReady(G.uid);
    world.setReady(K.uid);
    seq = await s.seq(page);
    world.deal({ hands: { [me]: A } });
    await s.call(page, 'Binh.startGame', seq, () => true, 5000);
    await s.waitBinh(page, (x) => x.layer, null, 10_000);
    const zero = (uid) => [0, 1, 2].map(() => [me, G.uid, K.uid].filter((u) => u !== uid).map((u) => ({ sc: 0, uid: u })));
    const two = {
      hb: true, hsc: false, hsh: false, hsl: false,
      ps: [
        { uid: me, cs: A, gr: zero(me), psh: 0, psl: 0, rp: -44, tp: -44, mX: -4400, m: world.table.seat(me).gold - 4400 },
        { uid: G.uid, cs: B, gr: zero(G.uid), psh: 0, psl: 0, rp: 100, tp: 100, rr: 10, mX: 9800, m: world.table.seat(G.uid).gold + 9800 },
        { uid: K.uid, cs: C, gr: zero(K.uid), psh: 0, psl: 0, rp: -56, tp: -56, rr: 1, mX: -5600, m: world.table.seat(K.uid).gold - 5600 },
      ],
    };
    seq = await s.seq(page);
    const expected2 = resultSeconds({ compared: 1, ...two });
    world.finish(two, expected2 * 1000);
    const took2 = await s.call(page, 'Binh.handleMessage', seq, (c) => c.cmd === 602, 5000);
    await page.waitForTimeout(150);
    t = await s.binh(page);
    s.check('rr 10 marks a Mậu Binh, rr 1 a Binh Lủng; neither is compared (BV:926-930)',
      t.players.find((p) => p.uid === G.uid)?.natural === true && t.players.find((p) => p.uid === K.uid)?.fouled === true && t.players.find((p) => p.uid === me)?.natural === false,
      t.players);
    const over2 = await s.call(page, 'Binh.handlePendingPlayers', seq, () => true, (expected2 + 10) * 1000);
    const calls2 = await s.calls(page, seq);
    const stages2 = calls2.filter((c) => c.fn === 'Binh.showResult').map((c) => c.stage);
    s.check('without hsc no row is played; hb plays "So Binh" (stage 4), then Kết Quả', JSON.stringify(stages2) === '[4,1]'
      && !calls2.some((c) => c.fn === 'Binh.showResultForChi'), { stages: stages2 });
    const lasted2 = over2 && took2 ? (over2.at - took2.at) / 1000 : null;
    s.measure('round 2: seconds from the 602 to the end of the result', lasted2);
    s.check(`the result lasts what the formula says: ${expected2} s for So Binh alone`, lasted2 !== null && Math.abs(lasted2 - expected2) < 1.0,
      { lasted: lasted2, expected: expected2 });
    t = await s.binh(page);
    s.check('the money under my name after So Binh is the 602\'s m', t.me.money === two.ps[0].m, { money: t.me.money, expected: two.ps[0].m });
    await s.shot(page, 'round-2-over');
  },
};
