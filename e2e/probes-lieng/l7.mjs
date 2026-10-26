// L7 (docs/HOP-DONG-LIENG.md §4.3, §7.1): a seated player with chips who is NOT dealt in. How does the client learn that a
// round goes on without it? A 700 with no cards (cs []) makes it watch and buy nothing. A 202 of a running round (gS 4)
// WITHOUT re makes it call buyIn() (LMM:121) — and buyIn sends 699 {m} at once, m the amount of its last purchase
// (BBG:460-467, BMC:36-41): a buy-in nobody asked for. The money path must therefore never answer a seated player's watching
// with a 202 gS 4 (the way Tiến Lên's watchers are told), or must take no 699 from a seat with chips while a round runs.
import { card } from '../stub/lieng-world.mjs';
import { sent, sleep } from './lib.mjs';

const OWNER = { uid: 'b8', dn: 'banchoi08', chips: 40_000 };
const THIRD = { uid: 'b9', dn: 'banchoi09', chips: 40_000 };
const QUIET_MS = 2_500;

export default {
  id: 'L7',
  title: 'a seat with chips not dealt in: 700 cs [] — it watches; a 202 gS 4 without re — it buys in again by itself (699)',
  async run(s) {
    const world = s.world;
    const table = world.table;
    world.join(OWNER);
    world.join(THIRD);
    const { page, player } = await s.playerAtTable();
    const me = player.uid;
    await s.waitTable(page, (t) => t.me && t.me.money > 0);
    const chips = (await s.table(page)).me.money;
    const lastBuy = (await world.until((w) => w.direction === 'in' && w.frame?.[0] === 5 && w.frame[3]?.cmd === 699, 1_000, 'the buy-in', 0)).frame[3].m;

    // The owner and the third seat are dealt in; this seat was not ready: a 700 with no cards.
    world.setReady(THIRD.uid);
    let from = world.front.wire.length;
    const seq = await s.seq(page);
    world.deal({ hands: { [OWNER.uid]: [card(2, 0), card(3, 0), card(4, 0)] } });
    await s.call(page, 'AloneLiengFullScreenGameView.startGame', seq);
    await sleep(QUIET_MS);
    let t = await s.table(page);
    s.check('700 cs [] to a seat not dealt in: it watches (VIEWING), its chips untouched', t.state === 'VIEWING' && t.me.money === chips, { state: t.state, me: t.me });
    s.check('…and it buys nothing', !sent(world, from).some((w) => w.frame[0] === 5 && w.frame[3]?.cmd === 699), { sent: sent(world, from).map((w) => w.frame) });

    // The same seat told the running round by a 202 gS 4 without re — as Tiến Lên's frame tells a watcher.
    from = world.front.wire.length;
    world.toSeat(me, table.snapshot(me));
    const bought = await world.sentRoom(699, 10_000, from).catch(() => null);
    s.check('a 202 gS 4 without re to a seat with chips: the client sends 699 by itself, m = its last purchase', Boolean(bought) && bought.frame[3].m === lastBuy,
      { frame: bought?.frame ?? null, lastBuy });
    t = await s.table(page);
    s.check('…while the round is still running and the seat is not in it', t.state === 'VIEWING', { state: t.state });
  },
};
