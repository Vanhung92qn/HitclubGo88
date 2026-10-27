// L1 (docs/HOP-DONG-LIENG.md §2.2–§2.3, §3.1, §6): the way to a Liêng table. The table list shows a real table's row and a
// "create" row of the client's own for the same stake; the row is booked with 315 on the TABLE SERVER's socket (the client
// switches to it first); the 315's answer opens the buy-in popup — a slider from mMBI to MMBI in steps of the stake —;
// VÀO BÀN sends JoinRoom; at the 202 that seats it with no chips the client sends 699 {m} by itself, m the popup's choice;
// 699's answer is the seat's chips. Control: a 202 that seats it WITH chips — no 699.
import { frames } from '../stub/lieng-world.mjs';
import { sent, sleep } from './lib.mjs';

const OTHER = { uid: 'b2', dn: 'banchoi02', chips: 40_000 };
const QUIET_MS = 2_500;

export default {
  id: 'L1',
  title: 'row → 315 on the table server → buy-in popup → JoinRoom → the client buys in by itself (699)',
  async run(s) {
    const world = s.world;
    const table = world.table;
    world.join(OTHER);
    const { page, player } = await s.playerAtList();

    // The list: one row of the table, one "create" row of the client's own (TLV:321-345), the labels as TIV:121 writes them.
    const rows = await page.evaluate(() => window.__p6.components('TableItemView').map((item) => ({ roomID: item.roomID, bet: item.bet,
      minmax: item.line_lbl_minmax ? item.line_lbl_minmax.string : null, users: item.line_lbl_user ? item.line_lbl_user.string : null, buyIn: item.moneyBuyIn })));
    const real = rows.find((r) => String(r.roomID) === String(table.rid));
    const create = rows.find((r) => !r.roomID && r.bet === table.stake);
    s.check('the list shows the table\'s row and a "create" row of the same stake', Boolean(real && create), { rows });
    s.check('a row reads "mMBI/MMBI" and "uC/Mu"', real?.minmax === '10K/100K' && real?.users === `1/${table.seats}`, { real });

    // The row: 315 {rid} — on the table server's socket, after the client switched to it (GPM:44-92).
    const from = world.front.wire.length;
    if (!(await s.tap(page, 'row', table.rid))) throw new Error('the row takes no tap');
    const book = await world.until((w) => w.direction === 'in' && w.frame?.[0] === 6 && w.frame[3]?.cmd === 315, 30_000, 'cmd 315', from);
    s.check('315 {rid} goes on the table server\'s socket', book.path === s.socketPath(table.slot) && book.frame[3].rid === table.rid,
      { path: book.path, body: book.frame[3] });
    const logIn = world.front.wire.slice(from).find((w) => w.direction === 'in' && w.frame?.[0] === 1 && w.path === s.socketPath(table.slot));
    s.check('…once it logged in there', Boolean(logIn) && logIn.atMs <= book.atMs);

    // The popup: the slider from mMBI to MMBI, in steps of the stake (BRV:112-118, BIS init).
    const opened = await s.waitFor(page, () => { const b = window.__p6.bookRoom(); return Boolean(b && b.open); });
    const popup = await s.bookRoom(page);
    s.check('315\'s answer opens the buy-in popup: mMBI to MMBI in steps of the stake, the wallet shown',
      opened && popup.min === table.minBuyIn && popup.max === table.maxBuyIn && popup.step === table.stake
        && popup.list[0] === table.minBuyIn && popup.list.at(-1) === table.maxBuyIn && popup.list.length === (table.maxBuyIn - table.minBuyIn) / table.stake + 1
        && popup.money === '10,000,000', { popup: { ...popup, list: popup?.list?.length } });
    await s.shot(page, 'buy-in-popup');

    // VÀO BÀN: JoinRoom, a 202 with no chips for this seat — and the client's own 699 {m}.
    const beforeJoin = world.front.wire.length;
    await sleep(600);
    const choice = (await s.bookRoom(page)).choice;
    if (!(await s.tap(page, 'book-ok'))) throw new Error('VÀO BÀN takes no tap');
    const join = await world.until((w) => w.direction === 'in' && w.frame?.[0] === 3, 15_000, 'JoinRoom', beforeJoin);
    s.check('VÀO BÀN sends a JoinRoom of four elements [3,"Simms",rid,pwd]', join.frame.length === 4 && join.frame[2] === table.rid, { frame: join.frame });
    const buy = await world.sentRoom(699, 15_000, beforeJoin).catch(() => null);
    if (!s.check('at the 202 the client sends 699 {m} by itself, m = the popup\'s choice', buy?.frame[3].m === choice && choice >= table.minBuyIn && choice <= table.maxBuyIn,
      { body: buy?.frame[3] ?? null, choice })) throw new Error('no buy-in: nothing more to look at');
    const seated = await s.waitTable(page, (t, chips) => t.me && t.me.money === chips, table.seat(player.uid).chips);
    const t = await s.table(page);
    s.check('699\'s answer {uid, m} is the seat\'s chips', seated, { me: t.me });
    s.check('the 202 told the client the buy-in\'s bounds and the stake', t.minBuyIn === table.minBuyIn && t.maxBuyIn === table.maxBuyIn && t.bet === table.stake,
      { minBuyIn: t.minBuyIn, maxBuyIn: t.maxBuyIn, bet: t.bet });
    await s.shot(page, 'bought-in');

    // Control: a 202 that seats it with chips already — the client buys in no more.
    const beforeSnapshot = world.front.wire.length;
    world.toSeat(player.uid, table.snapshot(player.uid));
    await sleep(QUIET_MS);
    s.check('control: a 202 with chips on the seat — no 699', !sent(world, beforeSnapshot).some((w) => w.frame[0] === 5 && w.frame[3]?.cmd === 699),
      { sent: sent(world, beforeSnapshot).map((w) => w.frame) });

    // 310 does not move the chips (LMM:73-75 sets the wallet alone).
    world.toSeat(player.uid, frames.money(player));
    await sleep(500);
    s.check('a 310 leaves the seat\'s chips as they are', (await s.table(page)).me.money === table.seat(player.uid).chips);
  },
};
