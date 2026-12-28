#!/usr/bin/env node
// Drives the cc30 slot family's admin page on the local gen B stack (e2e/genb-local.mjs with E2E_PHASES=cc30slot-admin: the portal's
// hosts and its admin host, nobody playing). One page draws every version of the family from its gid, and so does this flow: pick
// the version with E2E_CC30_GAME (default 620) and everything that differs between them - the name, the orders, the pop, how many
// pools - comes from VERSIONS below or from the books themselves. A new version is one entry there
// (docs/cong/go88/THEM-SLOT-KTEK.md §6):
//   1. 620's switch opened by the worker, as the operator opens it; the admin signs in with its password and its TOTP code;
//      "Chỉnh cầu → The Witcher (Hitclub/Go88)" opens the page;
//   2. the page says the game is open and draws every pool game.cc30_slot_pool holds for it, each at its seed, and the figure at
//      the top is what they come to;
//   3. the order picker offers exactly the orders the version takes (ICc30Slot.Orders), in its own order;
//   4. "Nổ hũ GRAND" ordered for the player the runner made: one row waits in game.cc30_slot_force with that kind and tier, by this
//      admin, and the page's table shows it waiting;
//   5. "Huỷ lệnh" leaves none waiting, and the row is cancelled (status 3) rather than deleted;
//   6. the page carries NO auto-lose control (the owner's rule: it lives on the Auto thua page alone) - it only says where to change it;
//   7. "Auto thua" lists The Witcher (#620); 5% saved, the page's own figure follows it, then 0% put back (game.cc30_slot_lever);
//   8. a version with a jackpot: its virtual jackpot history is on, and its switch turns it off and on again (game.slot_virtual_board);
//   9. the last sessions are drawn with the game's own symbols: every cell the page draws is the cell the server sent for that
//      session (GET /api/admin/cc30-slots/<gid>/grids, V963), every picture of them loads, and a row opened shows the free spins
//      too. Those rows only exist when somebody has played: run the version's own flow in the same stack first
//      (E2E_PHASES=witcher-flow,cc30slot-admin, ankhe-flow,cc30slot-admin or sontinhthuytinh-flow,cc30slot-admin), and the step
//      says so when empty;
//  10. the page at 390 px no wider than the screen; no page error, no 5xx.
// Nothing here moves money: the runner reconciles the books once the phase is over.
//
// Environment (set by e2e/genb-local.mjs): as plinko-admin.mjs's, plus E2E_CC30_GAME (default 620).
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const GAME = Number(process.env.E2E_CC30_GAME ?? 620);
// Each version as the panel names it (Platform.Admin/web/src/cc30Slots.ts) and what it takes, in the order its rules declare
// (ICc30Slot.Orders) - the picker is drawn from that list, so the order here is the order on screen. `pop` is the order this flow
// lays and cancels: a jackpot of the dearest tier for a version that has one, and the free round for a version that has no
// jackpot at all (Khủng Long 633).
const VERSIONS = {
  620: {
    name: 'The Witcher (Hitclub/Go88)',
    orders: ['Nổ hũ GRAND', 'Vòng quay miễn phí (8 lượt)', 'Không trúng gì'],
    pop: { kind: 1, tier: 4, label: 'Nổ hũ GRAND' },
    // V960 laid five pools down and V961 took four away: ONE GRAND, played for from every bet level.
    poolsSay: 'ONE, the GRAND of bet level 1',
  },
  621: {
    name: 'Hắc Thoại Ngộ Không (Hitclub/Go88)',
    orders: ['Nổ hũ GRAND (diệt đủ sáu Yêu Vương)', 'Vòng quay miễn phí', 'Không trúng gì'],
    pop: { kind: 1, tier: 4, label: 'Nổ hũ GRAND (diệt đủ sáu Yêu Vương)' },
    // V1001: ONE tier, but a pool a bet level - the seed is 20,000 coins OF THAT LEVEL, 400 spins at every one of the eleven,
    // so the return does not move along the ladder (docs/cong/go88/HOP-DONG-NGO-KHONG.md §7).
    poolsSay: 'eleven, the GRAND of each of the eleven bet levels',
  },
  622: {
    name: 'Sắc Xuân Chợ Tết (Hitclub/Go88)',
    orders: [
      'Nổ hũ GRAND (mở vòng miễn phí, lượt đầu của vòng có 3 ký hiệu hũ)',
      'Vòng quay miễn phí (10 lượt)', 'Không trúng gì',
    ],
    pop: { kind: 1, tier: 4, label: 'Nổ hũ GRAND (mở vòng miễn phí, lượt đầu của vòng có 3 ký hiệu hũ)' },
    // V1015: one tier, the GRAND, but a pool of its own at every one of the seven bet levels - the key names the level
    // (9906_7_GRAND), and the seed is 20,000 coins OF THAT LEVEL, so the return does not move along the ladder.
    poolsSay: 'seven, the GRAND of each of the seven bet levels',
  },
  623: {
    name: 'Linh Châu Ất Tỵ (Hitclub/Go88)',
    orders: ['Nổ hũ GRAND (ba Cây Phát Tài)', 'Vòng quay miễn phí (8 lượt)', 'Không trúng gì'],
    pop: { kind: 1, tier: 4, label: 'Nổ hũ GRAND (ba Cây Phát Tài)' },
    // V1020: one tier, the GRAND, and a pool of its own at every one of the ten bet levels - the key names the level
    // (9848_7_GRAND), and the seed is 10.000 coins OF THAT level, 500 spins at every one of them.
    poolsSay: 'ten, the GRAND of each of the ten bet levels',
  },
  624: {
    name: 'Ăn Khế Trả Vàng (Hitclub/Go88)',
    orders: [
      'Chim Thần Nhả Ngọc — nổ hũ GRAND', 'Chim Thần Nhả Ngọc — nổ hũ MAJOR',
      'Chim Thần Nhả Ngọc — nổ hũ MINOR', 'Chim Thần Nhả Ngọc — nổ hũ MINI',
      'Đảo Vàng — mở vòng quay miễn phí (người chơi chọn chim)',
      'Chim Thần Nhả Ngọc — bàn xu không can thiệp', 'Không trúng gì',
    ],
    pop: { kind: 1, tier: 4, label: 'Chim Thần Nhả Ngọc — nổ hũ GRAND' },
    // V1025: its key names the spin's coin, not its bet level, so each of the five bets plays for four pools of its own.
    poolsSay: 'twenty, four tiers at each of five bet levels',
  },
  627: {
    name: 'Ngũ Long (Hitclub/Go88)',
    orders: [
      'Nổ hũ KIM TÀI (GRAND)', 'Nổ hũ NGÂN LỘC (MAJOR)',
      'Vòng quay miễn phí (người chơi chọn rồng)', 'Không trúng gì',
    ],
    pop: { kind: 1, tier: 4, label: 'Nổ hũ KIM TÀI (GRAND)' },
    // V1035: its key names the EXTRA bet level, not the bet level, so the five extra levels hold two pools each
    // (docs/cong/go88/HOP-DONG-NGU-LONG.md §7).
    poolsSay: 'ten, two tiers at each of five extra bet levels',
  },
  625: {
    name: 'Sơn Tinh Thuỷ Tinh (Hitclub/Go88)',
    orders: ['Nổ hũ GRAND', 'Vòng quay miễn phí', 'Mini game 15 rương', 'Không trúng gì'],
    pop: { kind: 1, tier: 4, label: 'Nổ hũ GRAND' },
    // V1030: one GRAND at every bet level - its key names the level's coin (STTT_JACKPOT_<coin>), so the six bets never share one.
    poolsSay: 'six, the GRAND of each of six bet levels',
  },
  629: {
    name: 'Cung Hỷ Phát Tài (Hitclub/Go88)',
    orders: [
      'Nổ hũ GRAND (đi qua vòng quay miễn phí)', 'Nổ hũ MAJOR (đi qua vòng quay miễn phí)',
      'Nổ hũ MINOR (đi qua vòng quay miễn phí)', 'Nổ hũ MINI (đi qua vòng quay miễn phí)',
      'Vòng quay miễn phí (10 lượt)', 'Thu xu lớn nhất trên thanh thưởng', 'Không trúng gì',
    ],
    pop: { kind: 1, tier: 4, label: 'Nổ hũ GRAND (đi qua vòng quay miễn phí)' },
    // V1050: four tiers at every one of the six bet levels, the key naming the level (FTGONG_JP_5_GRAND) - the dearest ladder of
    // the family so far (docs/cong/go88/HOP-DONG-CUNG-HY-PHAT-TAI.md §7).
    poolsSay: 'twenty-four, four tiers at each of six bet levels',
  },
  630: {
    name: 'Bí Mật Cleopatra (Hitclub/Go88)',
    orders: [
      'Nổ hũ GRAND (mở vòng miễn phí rồi Wild phủ cả 5 cuộn)',
      'Vòng quay miễn phí (10 lượt, hệ số nhân 1→10)',
      'Vòng bonus giữ-và-quay (5 con Bọ)', 'Không trúng gì',
    ],
    pop: { kind: 1, tier: 4, label: 'Nổ hũ GRAND (mở vòng miễn phí rồi Wild phủ cả 5 cuộn)' },
    // V1056: one tier, the GRAND, and a pool of its own at every one of the five bet levels - the key names the level
    // (AICAP_JP_3_GRAND), so the seed of 10,000 coins costs the same share of every bet.
    poolsSay: 'five, the GRAND of each of the five bet levels',
  },
  631: {
    name: 'Nhịp Điệu Sân Cỏ (Hitclub/Go88)',
    orders: [
      'Nổ hũ GRAND (mở vòng miễn phí rồi nổ ở lượt thứ hai)',
      'Vòng quay miễn phí (7 lượt)', 'Không trúng gì',
    ],
    pop: { kind: 1, tier: 4, label: 'Nổ hũ GRAND (mở vòng miễn phí rồi nổ ở lượt thứ hai)' },
    // V1060: one tier, the GRAND, but a pool of its own at every one of the ten bet levels - the key names the level (9710_7_GRAND).
    poolsSay: 'ten, the GRAND of each of the ten bet levels',
  },
  628: {
    name: 'Kho Báu Tứ Linh (Hitclub/Go88)',
    orders: [
      'Bát vàng nổ hũ GRAND (chỉ mở khoá từ bậc mua 3)',
      'Bát vàng nổ hũ MAJOR (chỉ mở khoá từ bậc mua 3)',
      'Bát vàng nổ hũ MINOR', 'Bát vàng nổ hũ MINI',
      'Mở lựa chọn vòng miễn phí (FREE GAME 8 lượt hoặc TOP UP 6 lượt)',
      'Không trúng gì',
    ],
    pop: { kind: 1, tier: 4, label: 'Bát vàng nổ hũ GRAND (chỉ mở khoá từ bậc mua 3)' },
    // V1045: the client's panel keys the pools by the BET level (TL_JP_<bet>_<tier>), and it draws all four tiers, so every one of
    // the eight bet levels holds four (docs/cong/go88/HOP-DONG-KHO-BAU-TU-LINH.md §7).
    poolsSay: 'thirty-two, four tiers at each of eight bet levels',
  },
  632: {
    name: 'Thỏ Ngố (Hitclub/Go88)',
    orders: [
      'Nổ hũ GRAND (mở vòng miễn phí rồi ném bánh vào Hộp May Mắn tới khi nổ, có thể nổ nhiều lần)',
      'Vòng quay miễn phí (6 lượt)', 'Không trúng gì',
    ],
    pop: { kind: 1, tier: 4, label: 'Nổ hũ GRAND (mở vòng miễn phí rồi ném bánh vào Hộp May Mắn tới khi nổ, có thể nổ nhiều lần)' },
    // V1065: one tier, the GRAND, and a pool of its own at each of the ten bet levels - the key names the level (9697_7_GRAND).
    poolsSay: 'ten, the GRAND of each of the ten bet levels',
  },
  633: {
    name: 'Khủng Long (Hitclub/Go88)',
    orders: ['Vòng quay miễn phí (5 lượt) — chỉ lượt thường', 'Không trúng gì — chỉ lượt thường (lượt mua: dùng Auto thua)'],
    // 🔴 The family's first version with NO JACKPOT, so the order laid here is its free round and carries no tier at all
    // (ICc30Slot.Orders of KhungLongGame). Everything else the page does, it does the same as the others'.
    pop: { kind: 1, tier: null, label: 'Vòng quay miễn phí (5 lượt) — chỉ lượt thường' },
    // V1070 writes no game.cc30_slot_pool row on purpose: the bundle has no jackpot class and the lobby tile names no pool
    // (docs/cong/go88/THIET-KE-SLOT-KHUNG-LONG.md §6). The page says so in one line instead of drawing a table.
    poolsSay: null,
  },
  634: {
    name: 'Sư Tử Hộ Vệ (Hitclub/Go88)',
    orders: [
      'Nổ hũ GRAND (mở vòng miễn phí rồi góp đủ 20 Scatter)',
      'Vòng quay miễn phí (ít nhất 5 Scatter; số lượt bằng số Scatter sư tử gom được)',
      'Không trúng gì',
    ],
    pop: { kind: 1, tier: 4, label: 'Nổ hũ GRAND (mở vòng miễn phí rồi góp đủ 20 Scatter)' },
    // V1081: one tier, the GRAND, and a pool of its own at each of the THIRTEEN bet levels, which run "1".."9", "a".."d" - the
    // key names the level (9775_4_GRAND, as the recording holds it).
    poolsSay: 'thirteen, the GRAND of each of the thirteen bet levels',
  },
  635: {
    name: 'Kho Báu Aztec (Hitclub/Go88)',
    orders: [
      'Vòng quay miễn phí (10 lượt) — chỉ lượt thường',
      'Vòng miễn phí, thắng từ 50× cược (SUPER MEGA WIN) — chỉ lượt thường',
      'Vòng miễn phí, thắng từ 35× cược (MEGA WIN) — chỉ lượt thường',
      'Vòng miễn phí, thắng từ 10× cược (BIG WIN) — chỉ lượt thường',
      'Không trúng gì — chỉ lượt thường (lượt mua: dùng Auto thua)',
    ],
    // 🔴 No jackpot here either (as 633), so the order laid is one of the game's own: the richest big win, which carries no
    // tier - the three big wins are three KINDS, the client's own banners, not a ladder of pools (AztecOrders).
    pop: { kind: 5, tier: null, label: 'Vòng miễn phí, thắng từ 50× cược (SUPER MEGA WIN) — chỉ lượt thường' },
    // V1105 writes no game.cc30_slot_pool row: the lobby tile gp-slot-aztec names no pool at either portal and the client
    // carries no jackpot class (docs/cong/go88/THIET-KE-SLOT-AZTEC.md §6).
    poolsSay: null,
  },
};
const V = VERSIONS[GAME];
if (!V) throw new Error(`cc30slot-admin: game ${GAME} is not in VERSIONS - add it beside the entry of 620`);
const NAME = V.name;
const ORDERS = V.orders;
const POP = V.pop;
// A tier as the books spell it: game.cc30_slot_force.tier is null for an order that pops nothing, and the read below gives '' for it.
const POP_TIER = POP.tier === null ? '' : String(POP.tier);
// Whether this version keeps jackpot pools at all. Khủng Long 633 keeps none, and the page draws one line instead of a table.
const HAS_POOLS = V.poolsSay !== null;
// The page's own words for a pool's row (Cc30SlotPage.tsx: TIER_NAMES, money, the contribution as a percentage with a comma).
const TIER_NAMES = { 1: 'MINI', 2: 'MINOR', 3: 'MAJOR', 4: 'GRAND' };
const NUMBER = new Intl.NumberFormat('vi-VN');
const WAIT_MS = 60_000;
const STEP_MS = 30_000;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

const steps = [];
const pageErrors = [];
const httpErrors = [];
let boardBody = '';
function step(name, ok, detail) {
  steps.push({ name, ok: Boolean(ok), detail });
  console.log(`${ok ? 'ok  ' : 'FAIL'} cc30slot-admin: ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 600)}`}`);
  return Boolean(ok);
}

function psql(sql) {
  const run = spawnSync(process.env.E2E_PSQL ?? 'psql', [process.env.E2E_PG, '-Atc', sql], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}

function worker(args) {
  const dll = process.env.E2E_WORKER_DLL;
  const run = spawnSync('dotnet', [dll, ...args], {
    encoding: 'utf8',
    cwd: path.dirname(dll),
    env: { ...process.env, ConnectionStrings__Platform: process.env.E2E_APP_CONNECTION, Platform__Portal: process.env.E2E_PORTAL, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh' },
  });
  if (run.status !== 0) throw new Error(`worker ${args[0]} (${run.status}): ${run.stdout} ${run.stderr}`);
  return run.stdout.trim();
}

async function until(test, timeoutMs, everyMs = 250) {
  const end = Date.now() + timeoutMs;
  while (Date.now() < end) {
    const value = await test();
    if (value) return value;
    await sleep(everyMs);
  }
  return null;
}

// RFC 6238 with the otpauth URI's own parameters (SHA1, 6 digits, 30 s unless it says otherwise).
function totp(uri, at = Date.now()) {
  const query = new URL(uri).searchParams;
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = '';
  for (const c of query.get('secret').replace(/=+$/, '').toUpperCase()) bits += alphabet.indexOf(c).toString(2).padStart(5, '0');
  const key = Buffer.from(bits.match(/.{8}/g).map((byte) => parseInt(byte, 2)));
  const period = Number(query.get('period') ?? 30);
  const digits = Number(query.get('digits') ?? 6);
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(at / 1000 / period)));
  const mac = crypto.createHmac((query.get('algorithm') ?? 'SHA1').toLowerCase(), key).update(counter).digest();
  const offset = mac[mac.length - 1] & 15;
  return String((mac.readUInt32BE(offset) & 0x7fffffff) % 10 ** digits).padStart(digits, '0');
}

const playerId = () => psql(`SELECT id FROM identity.player WHERE username = '${process.env.E2E_USERNAME}'`);
const waiting = () => psql(`SELECT count(*) FROM game.cc30_slot_force WHERE game_id = ${GAME} AND status = 1`);
const autoLose = () => psql(`SELECT coalesce((SELECT auto_lose_bp::text FROM game.cc30_slot_lever WHERE game_id = ${GAME}), 'none')`);
// The game's newest order: its status, what it orders, whose it is and who laid it.
const newestOrder = () => {
  const row = psql(`SELECT id || '|' || status || '|' || kind || '|' || coalesce(tier::text, '') || '|' || player_id || '|' || created_by
                      FROM game.cc30_slot_force WHERE game_id = ${GAME} ORDER BY id DESC LIMIT 1`);
  if (!row) return null;
  const [id, status, kind, tier, player, by] = row.split('|');
  return { id: Number(id), status: Number(status), kind: Number(kind), tier, player, by };
};

async function openPage(page) {
  // "Chỉnh cầu" is a .nav-item of its own that folds the games' pages open (App.tsx): open it, then press this game's.
  const item = page.locator('.nav-item', { hasText: NAME }).first();
  if (!(await item.isVisible().catch(() => false))) {
    await page.locator('.nav-item', { hasText: 'Chỉnh cầu' }).first().click().catch(() => {});
  }
  await item.click({ timeout: STEP_MS });
}

// The page's own state, read out of the drawing (Cc30SlotPage.tsx).
const pageState = (page) => page.evaluate(() => {
  const card = (heading) => [...document.querySelectorAll('.sl .sl-card')].find((c) => (c.querySelector('h2')?.textContent ?? '').includes(heading));
  const kpis = {};
  for (const kpi of document.querySelectorAll('.sl .sl-kpi')) kpis[kpi.querySelector('.sl-kicker')?.textContent ?? ''] = kpi.querySelector('b')?.textContent ?? '';
  const orderCard = card('Lệnh cho lượt quay kế tiếp');
  return {
    title: document.querySelector('.sl .sl-hero h1')?.textContent ?? '',
    kpis,
    pools: [...(card('Hũ')?.querySelectorAll('tbody tr') ?? [])].map((r) => [...r.querySelectorAll('td')].map((td) => td.textContent).join('|')),
    kinds: [...(orderCard?.querySelectorAll('select option') ?? [])].map((o) => o.textContent ?? ''),
    waiting: [...(orderCard?.querySelectorAll('tbody tr') ?? [])].filter((r) => (r.textContent ?? '').includes('Đang chờ lượt')).map((r) => r.textContent ?? ''),
    // Every writable control of the page: the order form's two fields and its two buttons, and nothing else.
    controls: [...document.querySelectorAll('.sl input, .sl select, .sl button')].map((c) => c.getAttribute('placeholder') ?? c.getAttribute('aria-label') ?? c.textContent ?? ''),
    words: (document.querySelector('.sl')?.textContent ?? ''),
    // The last sessions and the grid each one draws: the cells in the order the page lays them (by reel, row 0 at the top), a
    // reel drawn tall standing for its whole reel, and whether every picture of them loaded.
    sessions: [...document.querySelectorAll('.cc-sessions tbody tr.cc-row')].map((row) => {
      const codes = [];
      for (const reel of row.querySelectorAll('.cc-grid .cc-reel')) {
        if (reel.classList.contains('tall')) {
          for (let row0 = 0; row0 < Number(reel.dataset.rows ?? 0); row0++) codes.push(Number(reel.dataset.code));
        } else {
          for (const cell of reel.querySelectorAll('.cc-cell')) codes.push(Number(cell.dataset.code));
        }
      }

      const pictures = [...row.querySelectorAll('.cc-grid img')];
      return {
        id: Number(row.dataset.session),
        // A gamble round is a session with no spin in it (Cc30SlotPage.tsx marks the row): the server sends no grid for it and
        // the page draws a dash. Versions without a gamble never carry the mark.
        gamble: row.dataset.gamble === '1',
        codes,
        lit: row.querySelectorAll('.cc-grid .on').length,
        // A marked cell wears the version's sub-symbol (the Witcher's swords) OR is framed as a tall box (Kho Báu Aztec),
        // and a box the game has turned gold is framed a second way: both are marks, counted here as the server counts them.
        marks: row.querySelectorAll('.cc-grid .cc-mark, .cc-grid .cc-cell.boxed').length,
        gilt: row.querySelectorAll('.cc-grid .cc-cell.boxed.gold').length,
        broken: pictures.filter((img) => !img.complete || img.naturalWidth === 0).map((img) => img.getAttribute('src')),
      };
    }),
  };
});

// The steps of a session as the page's own endpoint gives them (V963), read from the page so the session's cookie goes with it.
const gridsOf = (page, ids, steps) => page.evaluate(async ([game, list, many]) => {
  const res = await fetch(`/api/admin/cc30-slots/${game}/grids?ids=${list.join(',')}&steps=${many}`, { headers: { Accept: 'application/json' } });
  return res.ok ? await res.json() : { status: res.status };
}, [GAME, ids, steps]);

async function run(page, dir) {
  const uri = process.env.E2E_ADMIN_OTPAUTH;

  // 1. The switch, the sign-in, the page.
  const switched = JSON.parse(worker(['game-switch', String(GAME), 'open', '--by', 'e2e-cc30slot', '--note', 'cc30slot-admin']));
  if (!step(`${GAME}'s switch opened by the worker`, Boolean(switched), switched)) return;
  await page.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await page.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(uri) });
  if (!step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return;
  await page.reload({ waitUntil: 'load' });
  await openPage(page);

  // 2. The page, its switch and its one pool.
  // The board and the list of versions arrive on two reads of their own: wait for both, not for the "Đang tải…" row the card
  // starts with - a page caught half-drawn reads as a closed game with no pool and no order to offer.
  const drawn = (s) => s.title.includes(NAME) && s.kinds.length > 0 && s.pools.length > 0 && !s.pools[0].includes('Đang tải');
  const mine = await until(() => pageState(page).then((s) => (drawn(s) ? s : null)), STEP_MS);
  if (!mine) {
    await page.screenshot({ path: path.join(dir, `cc30slot-admin-${GAME}-nopage.png`), fullPage: true }).catch(() => {});
    const seen = await page.evaluate(() => ({
      url: location.href,
      nav: [...document.querySelectorAll('.nav-item')].map((n) => n.textContent?.trim() ?? '').slice(0, 40),
      text: (document.body.innerText ?? '').slice(0, 400),
    }));
    step('the page opens with the game\'s pools', false, { state: await pageState(page), seen, errors: pageErrors.slice(0, 6), board: boardBody.slice(0, 1200) });
    return;
  }
  // What the books hold, turned into the rows the page would draw for them: every version is read the same way, and a pool added
  // or a seed changed moves both sides at once. "Đang giữ" is left loose - it runs up to its value (Running) and a game that has
  // been played holds more than its seed - but every other field is the book's own.
  const books = psql(`SELECT string_agg(bet_level || ':' || tier || ':' || seed || ':' || contribution_bp, ',' ORDER BY bet_level, tier) FROM game.cc30_slot_pool WHERE game_id = ${GAME}`);
  const wanted = (books ? books.split(',') : []).map((row) => {
    const [level, tier, seed, bp] = row.split(':');
    return new RegExp(`^mức ${level}\\|${TIER_NAMES[Number(tier)]}\\|[\\d.]+\\|${NUMBER.format(Number(seed)).replace(/\./g, '\\.')}\\|${(Number(bp) / 100).toFixed(2).replace('.', ',')}%$`);
  });
  const sorted = [...mine.pools].sort();
  const asWanted = [...wanted].sort((a, b) => (a.source < b.source ? -1 : 1));
  if (HAS_POOLS) {
    step(`the pools drawn are the rows in the books: ${V.poolsSay}, each at its seed`,
      wanted.length > 0 && sorted.length === wanted.length && asWanted.every((want, i) => want.test(sorted[i])),
      { books, shown: mine.pools });
  } else {
    // A version with no jackpot: no row in the books, and the page says so in its own words rather than drawing an empty table
    // (Cc30SlotPage.tsx: "Game này không có hũ."). Both halves, so neither a pool creeping in nor the line going missing passes.
    step('the books hold no pool for this version, and the page says so in one line',
      wanted.length === 0 && mine.pools.length === 1 && mine.pools[0].includes('Game này không có hũ'),
      { books, shown: mine.pools });
  }

  // The pool figure runs up to its value instead of jumping (Running in Cc30SlotPage.tsx), so read it once it has arrived: a read
  // taken mid-run gives a number the books never held. The game is not being played here, so the pool stands still.
  // The figure at the top is what every pool comes to (Cc30SlotPage.tsx: held = the sum), which is the one pool itself on a
  // version that has only one.
  const summed = (s) => NUMBER.format(s.pools.reduce((sum, row) => sum + Number((row.split('|')[2] ?? '0').replace(/\D/g, '')), 0));
  const settled = await until(() => pageState(page).then((s) => {
    const held = summed(s);
    // With no pool the sum is 0 and stays 0: there is nothing to run up to, and 0 is the true figure, not a half-drawn one.
    return (HAS_POOLS ? held !== '0' : held === '0') && s.kpis['Hũ đang giữ'] === held ? s : null;
  }), STEP_MS, 250);
  step(HAS_POOLS
    ? 'the page says the game is open and holds what its pools come to'
    : 'the page says the game is open and holds nothing, because it has no pool',
    Boolean(settled) && settled.kpis['Công tắc game'] === 'Đang mở',
    { kpis: settled?.kpis ?? mine.kpis, summed: summed(settled ?? mine) });

  // 3. What the version takes, as its rules declare it.
  step('the picker offers exactly the orders the version takes, in its own order', mine.kinds.join(' / ') === ORDERS.join(' / '), mine.kinds);
  await page.screenshot({ path: path.join(dir, `cc30slot-admin-${GAME}-board.png`), fullPage: true });

  // 4. An order for that player.
  const before = newestOrder();
  const order = page.locator('.sl-card', { hasText: 'Lệnh cho lượt quay kế tiếp' }).first();
  await order.locator('input.input').fill(process.env.E2E_USERNAME);
  await order.locator('select').selectOption({ label: POP.label });
  await order.locator('button', { hasText: 'Đặt lệnh' }).click();
  const laid = await until(() => {
    const row = newestOrder();
    return row && row.id !== (before?.id ?? 0) ? row : null;
  }, WAIT_MS, 500);
  step('the order waits in the books, for that player, by this admin, with its kind and its tier',
    laid && laid.status === 1 && laid.kind === POP.kind && laid.tier === POP_TIER
    && laid.player === playerId() && laid.by === `admin:${process.env.E2E_ADMIN_USER}`,
    { laid, want: POP });
  const shown = await until(() => pageState(page).then((s) => (s.waiting.length === 1 ? s : null)), STEP_MS, 500);
  step('the page shows it waiting, named as the operator reads it',
    shown !== null && shown.waiting[0].includes(POP.label) && shown.waiting[0].includes(process.env.E2E_USERNAME) && shown.kpis['Lệnh đang chờ'] === '1',
    shown?.waiting ?? (await pageState(page)).waiting);
  await page.screenshot({ path: path.join(dir, `cc30slot-admin-${GAME}-order.png`), fullPage: true });

  // 5. Cancelled from the page: the row is cancelled, not swept away.
  await order.locator('button', { hasText: 'Huỷ lệnh' }).click();
  const none = await until(() => (waiting() === '0' ? '0' : null), WAIT_MS, 500);
  step('"Huỷ lệnh" leaves none waiting, and the order is cancelled rather than deleted',
    none === '0' && newestOrder()?.id === laid?.id && newestOrder()?.status === 3,
    { waiting: waiting(), newest: newestOrder() });

  // 6. The owner's rule: no auto-lose control here.
  const quiet = await pageState(page);
  const writable = quiet.controls.filter((c) => /thua|%|Lưu/i.test(c));
  step('the page carries no auto-lose control, and says where to change it',
    writable.length === 0 && quiet.words.includes('đổi ở mục Auto thua'),
    { writable, controls: quiet.controls });

  // 7. Auto-lose for this game, from the auto-lose page, and the figure the game's page shows.
  await page.locator('.nav-item', { hasText: 'Auto thua' }).first().click();
  const row = page.locator('.tbl tbody tr', { hasText: `#${GAME}` }).first();
  const rowShown = await row.waitFor({ timeout: STEP_MS }).then(() => true, () => false);
  const rowText = rowShown ? await row.textContent() : '';
  if (!step(`the auto-lose page lists the game (#${GAME}) with its own note`, rowShown && rowText.includes(NAME) && rowText.includes('Slot cc30'), rowText)) return;
  for (const [percent, figure] of [[5, '5,00%'], [0, '0,00%']]) {
    await row.locator('input.input').fill(String(percent));
    await row.locator('button', { hasText: 'Lưu' }).click();
    const want = percent > 0 ? `Đang ép ${percent}%` : 'Tắt (0%)';
    const pill = await until(() => row.locator('.pill').textContent().then((t) => (t === want ? t : null)), STEP_MS);
    const stored = await until(() => (autoLose() === String(percent * 100) ? autoLose() : null), WAIT_MS, 500);
    step(`auto-lose ${percent}% saved for ${GAME}`, pill === want && stored === String(percent * 100), { pill, stored });
    await openPage(page);
    const followed = await until(() => pageState(page).then((s) => (s.kpis['Auto thua'] === figure ? s : null)), STEP_MS, 500);
    step(`the game's page says auto thua stands at ${figure}`, followed !== null, (await pageState(page)).kpis);
    if (percent > 0) await page.locator('.nav-item', { hasText: 'Auto thua' }).first().click();
  }
  step('the dial is this admin\'s in the books', psql(`SELECT changed_by FROM game.cc30_slot_lever WHERE game_id = ${GAME}`) === `admin:${process.env.E2E_ADMIN_USER}`, null);

  // 8. The virtual jackpot history (V1129), for a version with a jackpot: on from the migration, then off and on again by this admin.
  const virtualBoard = () => psql(`SELECT enabled::text || '|' || changed_by FROM game.slot_virtual_board WHERE game_id = ${GAME}`);
  const dial = page.locator('.sl .sl-switch');
  if (HAS_POOLS) {
    const first = await until(() => dial.getAttribute('aria-checked').then((on) => (on === 'true' ? on : null)), STEP_MS, 500);
    step('the page says the virtual jackpot history is on, as the migration left it', first === 'true' && virtualBoard() === 'true|V1129', { page: first, books: virtualBoard() });
    await dial.scrollIntoViewIfNeeded();
    await page.screenshot({ path: path.join(dir, `cc30slot-admin-${GAME}-virtual.png`) });
    for (const on of ['false', 'true']) {
      await dial.click();
      const stored = await until(() => (virtualBoard() === `${on}|admin:${process.env.E2E_ADMIN_USER}` ? virtualBoard() : null), WAIT_MS, 500);
      const says = await until(() => dial.getAttribute('aria-checked').then((v) => (v === on ? v : null)), STEP_MS, 500);
      step(`the virtual jackpot history switched ${on === 'true' ? 'on' : 'off'} from the page, by this admin in the books`, stored !== null && says === on, { page: says, books: virtualBoard() });
    }
  } else {
    step('a version with no jackpot has no virtual jackpot history to switch', (await dial.count()) === 0 && virtualBoard() === '', { books: virtualBoard() });
  }

  // 9. The grids of the last sessions: what the page draws against what the server sent.
  // The grids come on a read of their own, after the board that named the sessions: wait for them before reading the rows. The cells
  // are drawn before their pictures have loaded, so the loading is waited for too - otherwise the first read that sees the cells
  // calls every picture broken (it did, 631 on Go88 2026-12-27). A picture that never loads still fails the step below.
  const played = (await until(() => pageState(page).then((st) => (st.sessions.length > 0
    && st.sessions.every((row) => row.gamble || (row.codes.length > 0 && row.broken.length === 0)) ? st : null)), STEP_MS, 500))
    ?? await pageState(page);
  if (played.sessions.length === 0) {
    step(`nobody has played ${GAME} in the span, so no grid is drawn (run the version's own flow in the same stack to see them)`, true, null);
  } else {
    const served = await gridsOf(page, played.sessions.map((s) => s.id), 1);
    const byId = new Map((Array.isArray(served) ? served : []).map((s) => [s.id, s.steps?.[0]?.grid ?? null]));
    const wrong = played.sessions.filter((drawnSession) => {
      const grid = byId.get(drawnSession.id) ?? null;
      // A gamble round spins nothing, so the server sends no grid and the page has to draw none rather than an empty frame.
      if (drawnSession.gamble) return grid !== null || drawnSession.codes.length > 0 || drawnSession.broken.length > 0;
      // The shape is the grid's own, whatever this version spins (a free game can be taller than the paid spin), and a cell the
      // reel does not have comes as code 0 (Cc30SlotGrid.NoCell), which the page draws as nothing: those are left out of both.
      return !grid || grid.cells.length !== grid.reels * grid.rows
        || grid.cells.filter((code) => code !== 0).join(',') !== drawnSession.codes.join(',')
        || grid.marks.length !== drawnSession.marks
        || (grid.gilt ?? []).length !== drawnSession.gilt
        || drawnSession.broken.length > 0;
    });
    const gambles = played.sessions.filter((s) => s.gamble).length;
    step(`every one of the ${played.sessions.length} sessions draws the grid the server sent, and its pictures load`,
      wrong.length === 0, { wrong: wrong.slice(0, 3), served: Array.isArray(served) ? served.length : served, gambles });

    // A row opened: the paid spin and then the free spins of that session, in order. A gamble round has no spin to open.
    const first = played.sessions.find((s) => !s.gamble) ?? played.sessions[0];
    await page.locator(`.cc-sessions tr[data-session="${first.id}"]`).first().click();
    const opened = await until(() => page.evaluate(() => {
      const steps = [...document.querySelectorAll('.cc-open .cc-step')];
      return steps.length === 0 ? null : steps.map((s) => ({ head: s.querySelector('.sl-kicker')?.textContent ?? '', cells: s.querySelectorAll('.cc-cell, .cc-reel.tall').length }));
    }), STEP_MS, 500);
    const whole = await gridsOf(page, [first.id], 16);
    // A step of a version is drawn with the grid the server sent FOR THAT STEP, and some steps have none: a pick of a mini game
    // spins no reels, so ICc30Slot.ReadGrid gives null for it and the page draws the step with no cell at all (Sơn Tinh Thuỷ
    // Tinh's chests, 27/12). So the check is step by step against what came, not "every step has cells".
    const servedSteps = whole[0]?.steps ?? [];
    step('the row opened shows every step of the session, the paid spin first, each with the grid the server sent for it',
      opened !== null && servedSteps.length > 0 && opened.length === servedSteps.length
      && opened[0].head.includes('Lượt tính tiền')
      && opened.every((s, at) => (servedSteps[at]?.grid ? s.cells > 0 : s.cells === 0)),
      { opened, served: servedSteps.map((s) => (s?.grid ? 'grid' : 'no grid')) });
    await page.screenshot({ path: path.join(dir, `cc30slot-admin-${GAME}-grids.png`), fullPage: true });

    // The same drawing on the dark surface: the grids are the game's own pictures on the version's own frame, and they have to
    // read on both themes (App.tsx sets data-theme on <html>).
    await page.evaluate(() => document.documentElement.setAttribute('data-theme', 'dark'));
    await page.screenshot({ path: path.join(dir, `cc30slot-admin-${GAME}-grids-dark.png`), fullPage: true });
    await page.evaluate(() => document.documentElement.setAttribute('data-theme', 'light'));
  }

  // 10. On a phone.
  await page.setViewportSize({ width: 390, height: 844 });
  // 🔴 A version with no jackpot draws ONE line where the others draw a row a pool ("Game này không có hũ."), so the count to
  // wait for is the books' rows for a version that has pools and that one line for a version that has none - waiting for 0 rows
  // on a version with no pools would never arrive.
  const poolLines = HAS_POOLS ? wanted.length : 1;
  const back = await until(() => pageState(page).then((s) => (drawn(s) && s.pools.length === poolLines ? s : null)), STEP_MS, 500);
  step('back on the page at 390 px, it reads its pools again', Boolean(back), null);
  const narrow = await page.evaluate(() => ({ page: document.documentElement.scrollWidth, screen: window.innerWidth }));
  step('at 390 px the page is no wider than the screen', narrow.page <= narrow.screen, narrow);
  await page.screenshot({ path: path.join(dir, `cc30slot-admin-${GAME}-phone.png`), fullPage: true });

  step('no page error', pageErrors.length === 0, pageErrors.slice(0, 6));
  step('no 5xx', httpErrors.length === 0, httpErrors.slice(0, 6));
}

async function main() {
  const dir = process.env.E2E_ARTIFACTS_DIR;
  await fs.mkdir(dir, { recursive: true });
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
  });
  let failed = false;
  try {
    const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, ignoreHTTPSErrors: true });
    const page = await context.newPage();
    page.on('pageerror', (e) => pageErrors.push(`${e.name}: ${e.message} | ${(e.stack ?? '').split('\n').slice(0, 3).join(' <- ')}`.slice(0, 700)));
    page.on('response', (r) => { if (r.url().includes('/board?')) void r.text().then((b) => { boardBody = `${r.status()} ${b}`; }).catch(() => {}); });
    page.on('console', (m) => { if (m.type() === 'error' && !m.text().includes('Failed to load resource')) pageErrors.push(`console: ${m.text()}`.slice(0, 400)); });
    page.on('response', (r) => { if (r.status() >= 500) httpErrors.push(`${r.status()} ${r.url()}`); });
    await run(page, dir);
  } catch (error) {
    step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    failed = steps.some((s) => !s.ok) || steps.length === 0;
    await fs.writeFile(path.join(dir, 'cc30slot-admin-steps.json'), JSON.stringify(steps, null, 1)).catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} cc30slot-admin ${steps.filter((s) => s.ok).length}/${steps.length}`);
  process.exit(failed ? 1 : 0);
}

await main();
