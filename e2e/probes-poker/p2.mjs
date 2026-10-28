// P2 (docs/HOP-DONG-POKER.md §5): readiness and the start, as the BaseBettingGame family does them — Liêng's way, with the
// countdown on 754 (not 708). 204 asks the seated: the table's owner answers cmd 5 by itself, a guest gets SẴN SÀNG
// (auto-ready off) and sends cmd 5 when it is tapped; cmd 5 {uid} of a guest gives the owner BẮT ĐẦU; 754 {T} starts the
// table's countdown of T ms; the owner's BẮT ĐẦU sends 698 — never cmd 5. Two real clients: the owner (sat first) and a
// guest; a third seat the probe plays.
import { sent, sleep } from './lib.mjs';

const OTHER = { uid: 'b3', dn: 'banchoi03', chips: 100_000 };
const QUIET_MS = 2_500;
const COUNTDOWN_MS = 15_000;

export default {
  id: 'P2',
  title: '204 → the owner readies itself, a guest taps SẴN SÀNG; 754 starts the countdown; BẮT ĐẦU sends 698',
  async run(s) {
    const world = s.world;
    const { page: ownerPage, player: owner } = await s.playerAtList();
    await s.sitDown(ownerPage);
    world.join(OTHER);
    const { page: guestPage, player: guest } = await s.playerAtList();
    await s.sitDown(guestPage);
    let t = await s.table(ownerPage);
    s.check('the first to sit owns the table (C in its 202 row)', t.host === true && (await s.table(guestPage)).host === false, { owner: t.host });

    // 204: the owner's client sends cmd 5 by itself; the guest's shows SẴN SÀNG and sends nothing.
    const before = world.front.wire.length;
    world.askReady();
    const ownerReady = await world.sentRoom(5, 10_000, before).catch(() => null);
    s.check('204: the owner\'s client answers cmd 5 by itself (PMM:194-199)', Boolean(ownerReady) && ownerReady.socket === world.table.seat(owner.uid).bound.id,
      { frame: ownerReady?.frame });
    const guestButton = await s.waitTable(guestPage, (tt) => tt.buttons.ready);
    await sleep(QUIET_MS);
    const guestSent = sent(world, before).filter((w) => w.socket === world.table.seat(guest.uid).bound.id && w.frame[0] === 5);
    s.check('204: the guest gets SẴN SÀNG and sends nothing by itself', guestButton && guestSent.length === 0, { guestSent: guestSent.map((w) => w.frame) });

    // SẴN SÀNG: cmd 5; its echo lights the guest's icon and gives the owner BẮT ĐẦU.
    const beforeTap = world.front.wire.length;
    if (!(await s.tap(guestPage, 'ready'))) throw new Error('SẴN SÀNG takes no tap');
    const tapped = await world.sentRoom(5, 10_000, beforeTap);
    s.check('SẴN SÀNG sends cmd 5', tapped.frame[3].cmd === 5 && Object.keys(tapped.frame[3]).length === 1, { frame: tapped.frame });
    const lit = await s.waitTable(guestPage, (tt) => tt.me.ready && !tt.buttons.ready);
    s.check('its echo {uid} lights the guest\'s ready icon and hides SẴN SÀNG', lit);
    const start = await s.waitTable(ownerPage, (tt) => tt.buttons.start);
    s.check('a guest ready gives the owner BẮT ĐẦU', start);

    // 754 {T}: the table's countdown of T ms on both pages; BẮT ĐẦU for the owner alone.
    world.setReady(OTHER.uid);
    const seqOwner = await s.seq(ownerPage);
    const seqGuest = await s.seq(guestPage);
    world.countdown(COUNTDOWN_MS);
    const clockOwner = await s.call(ownerPage, 'AlonePokerTable.startCountDown', seqOwner);
    const clockGuest = await s.call(guestPage, 'AlonePokerTable.startCountDown', seqGuest);
    s.check('754 {T} starts the table\'s countdown of T ms, in seconds (PMM:194 → BBG:677-689)', clockOwner?.seconds === COUNTDOWN_MS / 1000 && clockGuest?.seconds === COUNTDOWN_MS / 1000,
      { owner: clockOwner?.seconds, guest: clockGuest?.seconds });
    t = await s.table(ownerPage);
    s.check('…BẮT ĐẦU stays up for the owner, never for a guest', t.buttons.start && !(await s.table(guestPage)).buttons.start);
    await s.shot(ownerPage, 'countdown-owner');

    // BẮT ĐẦU: 698, not cmd 5 (BBG:1951: _autoReady is on for every game but Phỏm).
    const beforeStart = world.front.wire.length;
    if (!(await s.tap(ownerPage, 'start'))) throw new Error('BẮT ĐẦU takes no tap');
    const started = await world.until((w) => w.direction === 'in' && w.frame?.[0] === 5 && [5, 698].includes(w.frame[3]?.cmd), 10_000, 'the start', beforeStart);
    s.check('BẮT ĐẦU sends 698', started.frame[3].cmd === 698 && started.socket === world.table.seat(owner.uid).bound.id, { frame: started.frame });
    await sleep(500);
    s.check('…and hides itself', !(await s.table(ownerPage)).buttons.start);
  },
};
