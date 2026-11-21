import { Fragment, useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import Cc30SlotPanel from './Cc30SlotPanel'
import './minislot.css'

// The mini slots' page (docs/THIET-KE-MINI-SLOT.md §8, §12), as the owner asked for it (2026-11-05): "admin đừng rối quá ... theo
// dõi được người chơi, ai đang chơi đang quay ăn thua sao ... tổng trò đó lãi lỗ trong ngày tuần tháng". Two views:
//   * Theo dõi (watch): what the house kept over a span of days, day by day; who is spinning now and how their day stands;
//     who won and lost the most. The people only, never a bot (V174).
//   * Chỉnh cầu (control, one game only, below the money): its jackpots, its bots, an order for an account's next spin. The
//     auto-lose is the Auto thua page's (AutoLose.tsx), with every other game's.
// One page, no tabs (owner, 2026-11-05: "không cần chia ra Theo Dõi và chỉnh cầu").
// Thần Tài (204), the first big slot (docs/THIET-KE-SLOT-LON.md §9, Q13), is a game of the page too: free spins, a bonus round and
// X2 with its X2 lose lever, its symbols a word on a colour (its client draws them as Spine skeletons, with no image of their own).
// Thủy Cung (205, §16 TC10) too: free spins and "Kho báu", no X2, its symbols the client's own images. Avenger (218, §17 AV14) too:
// free spins and the six stones, no X2, the client's images; each reel offers only the symbols it holds, and a Wild laid on reel 2
// or 4 covers its reel whole, as the server does. Every one has its bots since the second batch (§19, BS4).
// Hải Tặc (217, §18 HT14) too: free spins in a chain of their own, "Tìm Báu Vật" and X2 (its lose lever), the client's images
// of the room of 1,000; a Wild laid on reel 2, 3 or 4 covers its reel whole. Its chains take no lever (HT15): an order is the player's
// next PAID spin, so the grid is the paid spins' set; the panel counts the chains, those at ×2 and what their spins paid.
// Colours follow the house: blue, the house kept money; red, it lost money — a player who wins shows red.
//
// Symbols are the server's codes. A grid is row by row as a spin's sbs, row 0 at the BOTTOM of the screen (the client lays a
// reel's first symbol lowest: KimCuong_SlotMachineCmp.ts:74, DragonBall_SlotMachineCmp.ts:58), so rows are drawn 2, 1, 0.
// A Mini Poker card is 4 × rank + suit (rank 0 = A … 12 = K; suit 0 ♠ · 1 ♣ · 2 ♦ · 3 ♥), as the client's decodeCard(BINH).

export type GameKey = 'minipoker' | 'kimcuong' | 'dragonball' | 'thantai' | 'thuycung' | 'avenger' | 'haitac'

export interface Game {
  id: number
  key: GameKey
  name: string
  count: number
  reels: number
  // Empty: the name is the logo.
  logo: string
  cropLogo: boolean
  // The art of a pool's stake chip and of an order's pop.
  chip: string
  popArt: string
  // A big slot: free spins, a bonus round; no bot.
  big: boolean
  // X2 and its lever (Thần Tài).
  x2: boolean
  // What the page calls its bonus round.
  bonusName: string
}

export const GAMES: readonly Game[] = [
  {
    id: 199, key: 'minipoker', name: 'Mini Poker', count: 5, reels: 5, logo: '/minislot/minipoker/title.png', cropLogo: false,
    chip: '/minislot/minipoker/stake-active.png', popArt: '/minislot/minipoker/jackpot-nohu.png', big: false, x2: false, bonusName: '',
  },
  {
    id: 202, key: 'kimcuong', name: 'Kim Cương', count: 9, reels: 3, logo: '/minislot/kimcuong/title.png', cropLogo: false,
    chip: '/minislot/kimcuong/stake-active.png', popArt: '/minislot/kimcuong/jackpot-nohu.png', big: false, x2: false, bonusName: '',
  },
  {
    id: 204, key: 'thantai', name: 'Thần Tài', count: 15, reels: 5, logo: '', cropLogo: false,
    chip: '/minislot/kimcuong/stake-active.png', popArt: '/minislot/kimcuong/jackpot-nohu.png', big: true, x2: true, bonusName: 'Vòng thưởng',
  },
  {
    id: 205, key: 'thuycung', name: 'Thủy Cung', count: 15, reels: 5, logo: '', cropLogo: false,
    chip: '/minislot/kimcuong/stake-active.png', popArt: '/minislot/kimcuong/jackpot-nohu.png', big: true, x2: false, bonusName: 'Kho báu',
  },
  {
    id: 217, key: 'haitac', name: 'Hải Tặc', count: 15, reels: 5, logo: '', cropLogo: false,
    chip: '/minislot/kimcuong/stake-active.png', popArt: '/minislot/kimcuong/jackpot-nohu.png', big: true, x2: true, bonusName: 'Tìm Báu Vật',
  },
  {
    id: 218, key: 'avenger', name: 'Avenger', count: 15, reels: 5, logo: '', cropLogo: false,
    chip: '/minislot/kimcuong/stake-active.png', popArt: '/minislot/kimcuong/jackpot-nohu.png', big: true, x2: false, bonusName: 'Sáu viên đá',
  },
  {
    id: 219, key: 'dragonball', name: 'Dragon Ball', count: 15, reels: 5, logo: '/minislot/dragonball/frame-with-logo.png', cropLogo: true,
    chip: '/minislot/kimcuong/stake-active.png', popArt: '/minislot/kimcuong/jackpot-nohu.png', big: false, x2: false, bonusName: '',
  },
]

interface Symbol {
  code: number
  name: string
  file: string
}

const KIM_CUONG: readonly Symbol[] = [
  { code: 0, name: 'Wild', file: 'symbol-0-wild.png' },
  { code: 1, name: 'Xanh dương', file: 'symbol-1-blue.png' },
  { code: 2, name: 'Đỏ', file: 'symbol-2-red.png' },
  { code: 3, name: 'Cam', file: 'symbol-3-orange.png' },
  { code: 4, name: 'Xanh lá', file: 'symbol-4-green.png' },
  { code: 5, name: 'Tím', file: 'symbol-5-purple.png' },
]

const DRAGON_BALL: readonly Symbol[] = [
  { code: 0, name: 'Goku', file: 'symbol-0-goku.png' },
  { code: 1, name: 'Vegeta', file: 'symbol-1-vegeta.png' },
  { code: 2, name: 'Piccolo', file: 'symbol-2-piccolo.png' },
  { code: 3, name: 'Gohan', file: 'symbol-3-gohan.png' },
  { code: 4, name: '×3', file: 'symbol-4-x3.png' },
  { code: 5, name: '×5', file: 'symbol-5-x5.png' },
  { code: 6, name: '×10', file: 'symbol-6-x10.png' },
  { code: 7, name: 'Wild', file: 'symbol-7-wild.png' },
  { code: 8, name: 'Frieza', file: 'symbol-8-frieza.png' },
]

// Thủy Cung's symbols by the server's code (docs/HOP-DONG-SLOT-LON.md §11.2): the client's images at the stake of 100; the mascot
// (code 2) changes its picture with the stake, nothing else (public/minislot/SOURCES.md §7).
const THUY_CUNG: readonly Symbol[] = [
  { code: 0, name: 'Bonus (chai — Kho báu)', file: 'symbol-0-bottle.png' },
  { code: 1, name: 'Jackpot (đinh ba)', file: 'symbol-1-trident.png' },
  { code: 2, name: 'Linh vật của mức', file: 'symbol-2-mascot.png' },
  { code: 3, name: 'Cá răng nhọn', file: 'symbol-3-anglerfish.png' },
  { code: 4, name: 'Cá cam', file: 'symbol-4-orangefish.png' },
  { code: 5, name: 'Sò hồng', file: 'symbol-5-shell.png' },
  { code: 6, name: 'Free (sò ngậm ngọc — lượt miễn phí)', file: 'symbol-6-clam.png' },
]

// Avenger's symbols by the server's code (docs/HOP-DONG-SLOT-LON.md §13.2): the client's images, one set at every stake
// (public/minislot/SOURCES.md §8).
const AVENGER: readonly Symbol[] = [
  { code: 0, name: 'Wild Captain Marvel (chỉ cuộn 2, phủ cả cuộn)', file: 'symbol-0-wild-marvel.png' },
  { code: 1, name: 'Wild Iron Man (chỉ cuộn 4, phủ cả cuộn)', file: 'symbol-1-wild-ironman.png' },
  { code: 2, name: 'Jackpot (chỉ cuộn 1, 3, 5)', file: 'symbol-2-jackpot.png' },
  { code: 3, name: 'Spider-Man', file: 'symbol-3-spiderman.png' },
  { code: 4, name: 'Black Widow', file: 'symbol-4-blackwidow.png' },
  { code: 5, name: 'Rocket', file: 'symbol-5-rocket.png' },
  { code: 6, name: 'Groot', file: 'symbol-6-groot.png' },
  { code: 7, name: 'Ant-Man', file: 'symbol-7-antman.png' },
  { code: 8, name: 'Búa Thor', file: 'symbol-8-hammer.png' },
  { code: 9, name: 'Khiên', file: 'symbol-9-shield.png' },
  { code: 10, name: 'Mắt Agamotto', file: 'symbol-10-eye.png' },
  { code: 11, name: 'Tinh thể đen', file: 'symbol-11-crystal.png' },
  { code: 12, name: 'Hulk', file: 'symbol-12-hulk.png' },
  { code: 13, name: 'Bonus (găng vô cực — sáu viên đá)', file: 'symbol-13-gauntlet.png' },
  { code: 14, name: 'Free (Iron Man — lượt miễn phí)', file: 'symbol-14-free.png' },
]

// Avenger's reels (AvengerMachine.Reels): the Jackpot on reels 1, 3, 5 alone, each Wild on its own reel, the rest everywhere.
const AV_WILD_OF_REEL: Record<number, number> = { 1: 0, 3: 1 }
const AV_EVERYWHERE = [3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14]
// What a Wild reel's other cells become when an operator lays something else on it: no reel is ever half a Wild (AV2).
const AV_UNCOVERED = 12

// Hải Tặc's symbols by the server's code (docs/HOP-DONG-SLOT-LON.md §12.2): the client's images of the room of 1,000; the other two
// rooms draw A to 8 in pictures of their own, the same codes (public/minislot/SOURCES.md §9).
const HAI_TAC: readonly Symbol[] = [
  { code: 0, name: 'Wild (chỉ cuộn 2, 3, 4, phủ cả cuộn)', file: 'symbol-0-wild.png' },
  { code: 1, name: 'Jackpot (5 trên một dòng: nổ hũ)', file: 'symbol-1-jackpot.png' },
  { code: 2, name: 'A', file: 'symbol-2-ace.png' },
  { code: 3, name: 'K', file: 'symbol-3-king.png' },
  { code: 4, name: 'Q', file: 'symbol-4-queen.png' },
  { code: 5, name: 'J', file: 'symbol-5-jack.png' },
  { code: 6, name: '10', file: 'symbol-6-ten.png' },
  { code: 7, name: '9', file: 'symbol-7-nine.png' },
  { code: 8, name: '8', file: 'symbol-8-eight.png' },
  { code: 9, name: 'Free (4: 8 lượt miễn phí · 5: 8 lượt ×2)', file: 'symbol-9-free.png' },
  { code: 10, name: 'Bonus (3 trở lên: Tìm Báu Vật)', file: 'symbol-10-bonus.png' },
]

// Hải Tặc's reels (HaiTacMachine.Reels): the Wild on reels 2, 3, 4 alone, the rest everywhere; a covered reel laid with something else
// is uncovered, its other cells 8 (HT3).
const HT_WILD_REELS = [1, 2, 3]
const HT_EVERYWHERE = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]
const HT_UNCOVERED = 8
// A chain of free spins is always eight (HT6).
const HT_CHAIN_SPINS = 8

// Thần Tài's symbols by the server's code (docs/HOP-DONG-SLOT-LON.md §10): a word on a colour (minislot.css, .ms-tt).
interface Tile {
  code: number
  name: string
  short: string
}

const THAN_TAI: readonly Tile[] = [
  { code: 0, name: 'Wild (Thần Tài)', short: 'WILD' },
  { code: 1, name: 'Jackpot', short: 'HŨ' },
  { code: 2, name: 'Cóc vàng', short: 'CÓC' },
  { code: 3, name: 'Tiền xu', short: 'XU' },
  { code: 4, name: 'Pháo', short: 'PHÁO' },
  { code: 5, name: 'A', short: 'A' },
  { code: 6, name: 'K', short: 'K' },
  { code: 7, name: 'Q', short: 'Q' },
  { code: 8, name: 'J', short: 'J' },
  { code: 9, name: 'Scatter (lượt miễn phí)', short: 'SCAT' },
  { code: 10, name: 'Mèo (vòng thưởng)', short: 'MÈO' },
]

// Dragon Ball's reels 1–3 pay; reels 4–5 hold only the multipliers and Frieza (DragonBall_SlotMachineItemView.ts:56).
const DB_PAY = [0, 1, 2, 3, 7, 8]
const DB_MULTIPLIER = [4, 5, 6, 8]

const RANKS = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K']
const SUITS = ['♠', '♣', '♦', '♥']

// Hands an operator reaches for most (Mini Poker's paytable, highest first). A straight flush with a J pops the jackpot.
const POKER_PRESETS: ReadonlyArray<{ name: string; cards: number[] }> = [
  { name: 'Nổ hũ (TPS có J)', cards: [33, 37, 41, 45, 49] },
  { name: 'Thùng phá sảnh', cards: [7, 11, 15, 19, 23] },
  { name: 'Tứ quý', cards: [32, 33, 34, 35, 48] },
  { name: 'Cù lũ', cards: [44, 45, 46, 24, 27] },
  { name: 'Thùng', cards: [6, 18, 30, 42, 50] },
  { name: 'Sảnh', cards: [12, 17, 22, 27, 28] },
  { name: 'Sám', cards: [28, 29, 30, 51, 5] },
  { name: 'Thú', cards: [40, 42, 13, 15, 32] },
  { name: 'Đôi J+', cards: [0, 3, 9, 26, 36] },
  { name: 'Mậu thầu', cards: [4, 23, 34, 41, 48] },
]

const GRID_PRESETS: Record<'kimcuong' | 'dragonball' | 'thantai' | 'thuycung' | 'avenger' | 'haitac', ReadonlyArray<{ name: string; grid: number[] }>> = {
  kimcuong: [
    { name: 'Không trúng', grid: [2, 2, 2, 2, 2, 2, 2, 2, 2] },
    { name: '3 xanh dương hàng giữa (×85)', grid: [2, 2, 2, 1, 1, 1, 2, 2, 2] },
    { name: '3 cam hàng giữa (×20)', grid: [2, 2, 2, 3, 3, 3, 2, 2, 2] },
  ],
  dragonball: [
    { name: 'Không trúng', grid: [8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8] },
    { name: '3 Vegeta hàng giữa ×10×10', grid: [8, 8, 8, 8, 8, 1, 1, 1, 6, 6, 8, 8, 8, 8, 8] },
    { name: '3 Gohan hàng giữa ×5', grid: [8, 8, 8, 8, 8, 3, 3, 3, 5, 8, 8, 8, 8, 8, 8] },
  ],
  // The grids the server's tests read to the coin (BigSlotSpinStoreTests): at stake 100, five aces pay 15,000.
  thantai: [
    { name: 'Không trúng', grid: [7, 6, 8, 8, 8, 7, 6, 8, 8, 8, 7, 6, 8, 8, 8] },
    { name: '5 A hàng giữa (×150)', grid: [7, 6, 8, 8, 8, 5, 5, 5, 5, 5, 7, 6, 8, 8, 8] },
    { name: '3 Scatter (3 lượt miễn phí)', grid: [7, 6, 8, 9, 8, 7, 6, 8, 8, 8, 7, 6, 9, 8, 9] },
    { name: '3 Mèo (vòng thưởng)', grid: [7, 6, 8, 10, 8, 7, 6, 8, 8, 8, 7, 6, 10, 8, 10] },
  ],
  // The grids the server's tests read (ThuyCungSpinStoreTests, BigSlotEndpointContractTests): at stake 100, four mascots pay 2,000.
  thuycung: [
    { name: 'Không trúng', grid: [2, 3, 4, 2, 3, 4, 2, 3, 4, 2, 2, 3, 4, 2, 3] },
    { name: '4 linh vật hàng giữa (×20)', grid: [3, 4, 5, 3, 4, 2, 2, 2, 2, 3, 3, 4, 5, 3, 4] },
    { name: '3 Bonus hàng giữa (×1 + Kho báu)', grid: [2, 3, 4, 2, 3, 0, 0, 0, 4, 2, 2, 3, 4, 2, 3] },
    { name: '3 Free hàng giữa (1 lượt miễn phí)', grid: [2, 3, 4, 2, 3, 6, 6, 6, 4, 2, 2, 3, 4, 2, 3] },
    { name: '4 Free hàng giữa (5 lượt miễn phí)', grid: [2, 3, 4, 2, 3, 6, 6, 6, 6, 2, 2, 3, 4, 2, 3] },
  ],
  // The grids the server's tests read to the coin (AvengerSpinStoreTests, SocketGatewayTests.Avenger): at stake 100, five shields
  // across Captain Marvel's reel pay 15,000 on line 1 (the top row) and 500 on lines 8 and 16.
  avenger: [
    { name: 'Không trúng', grid: [6, 7, 8, 6, 7, 6, 7, 8, 6, 7, 6, 7, 8, 6, 7] },
    { name: 'Nổ hũ J·W·J·W·J (dòng 1, hàng trên)', grid: [6, 0, 8, 1, 7, 6, 0, 8, 1, 7, 2, 0, 2, 1, 2] },
    { name: 'Wild phủ cuộn 2: 5 Khiên dòng 1 (×150)', grid: [6, 0, 8, 6, 7, 6, 0, 8, 6, 7, 9, 0, 9, 9, 9] },
    { name: '4 Bonus (sáu viên đá ×1)', grid: [13, 7, 8, 6, 7, 6, 7, 13, 6, 7, 6, 13, 8, 6, 13] },
    { name: '5 Bonus (sáu viên đá ×2)', grid: [13, 7, 8, 13, 7, 6, 7, 13, 6, 7, 6, 13, 8, 6, 13] },
    { name: '3 Free (5 lượt miễn phí)', grid: [14, 7, 8, 6, 7, 6, 7, 14, 6, 7, 6, 7, 8, 6, 14] },
  ],
  // The grids the server's tests read to the coin (HaiTacSpinStoreTests, SocketGatewayTests.HaiTac): at stake 1,000 on 25 lines, five
  // aces pay 204,000 (line 1 the middle row, and A · A on lines 16, 17); nines and tens run on no line.
  haitac: [
    { name: 'Không trúng', grid: [7, 6, 7, 6, 7, 6, 8, 7, 8, 6, 7, 6, 7, 6, 7] },
    { name: 'Nổ hũ: 5 Jackpot hàng giữa (dòng 1)', grid: [7, 6, 7, 6, 7, 1, 1, 1, 1, 1, 7, 6, 7, 6, 7] },
    { name: '5 A hàng giữa (×200)', grid: [7, 6, 7, 6, 7, 2, 2, 2, 2, 2, 7, 6, 7, 6, 7] },
    { name: '3 Bonus (Tìm Báu Vật, cửa ×1-2-3)', grid: [10, 6, 10, 6, 10, 6, 8, 7, 8, 6, 7, 6, 7, 6, 7] },
    { name: '4 Bonus (cửa ×2-3-4)', grid: [10, 6, 10, 6, 10, 6, 8, 7, 8, 6, 10, 6, 7, 6, 7] },
    { name: '5 Bonus (cửa ×3-4-5)', grid: [10, 6, 10, 6, 10, 6, 8, 7, 8, 6, 10, 6, 7, 6, 10] },
    { name: '4 Free (8 lượt miễn phí)', grid: [9, 6, 9, 6, 9, 6, 8, 7, 8, 6, 9, 6, 7, 6, 7] },
    { name: '5 Free (8 lượt miễn phí ×2)', grid: [9, 6, 9, 6, 9, 6, 8, 7, 8, 6, 9, 6, 7, 6, 9] },
  ],
}

const SOURCE: Record<number, string> = { 2: 'Lệnh ép', 3: 'Auto thua' }
const ORDER_STATUS: Record<number, { text: string; pill: string }> = {
  1: { text: 'Chờ áp', pill: 'wait' },
  2: { text: 'Đã áp', pill: 'ok' },
  3: { text: 'Đã huỷ', pill: 'fail' },
}
const ERRORS: Record<string, string> = {
  disabled: 'Cần gạt chỉ chạy khi đăng ký công khai đang đóng (chế độ lab).',
  no_such_player: 'Không có tài khoản người chơi này (bot không nhận lệnh).',
  bad_request: 'Lệnh không hợp lệ cho game này.',
  forbidden: 'Chỉ superadmin được đổi cần gạt.',
  csrf: 'Phiên bảo vệ đã cũ, tải lại trang rồi thử lại.',
  not_found: 'Không có lệnh chờ của tài khoản này.',
  unauthenticated: 'Phiên đăng nhập đã hết.',
}

// One read of each per tick, inside the admin's 60 requests a minute: the watch every 5 s, and one game's board every 5 s.
const POLL_MS = 5000

type Scope = number | 'all'
// A name for the order box, asked from a live card.
type Prefill = { gameId: number; username: string; nonce: number }
type PeriodKind = 'today' | 'yesterday' | 'week' | 'month' | 'custom'

const PERIODS: ReadonlyArray<{ kind: Exclude<PeriodKind, 'custom'>; name: string }> = [
  { kind: 'today', name: 'Hôm nay' },
  { kind: 'yesterday', name: 'Hôm qua' },
  { kind: 'week', name: 'Tuần này' },
  { kind: 'month', name: 'Tháng này' },
]

const fmt = (n: number): string => n.toLocaleString('vi-VN')
const stakeLabel = (stake: number): string => (stake >= 1000 ? `${stake / 1000}K` : String(stake))
const words = (code: string): string => ERRORS[code] ?? `Lỗi: ${code}`
const gameName = (id: number): string => GAMES.find((g) => g.id === id)?.name ?? String(id)
// A money number in the house's colour: blue it kept money, red it lost money.
const tone = (houseNet: number): string => (houseNet > 0 ? 'pos' : houseNet < 0 ? 'neg' : '')
const playerWord = (net: number): string => (net > 0 ? `Ăn ${fmt(net)}` : net < 0 ? `Thua ${fmt(-net)}` : 'Hoà')
const houseWord = (net: number): string => (net > 0 ? 'Lãi' : net < 0 ? 'Lỗ' : 'Hoà')
const clock = (iso: string): string => new Date(iso).toLocaleTimeString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit' })
const at = (iso: string): string =>
  new Date(iso).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', second: '2-digit', day: '2-digit', month: '2-digit' })

function compact(n: number): string {
  const a = Math.abs(n)
  const sign = n < 0 ? '−' : ''
  if (a >= 1e9) return `${sign}${(a / 1e9).toFixed(a >= 1e10 ? 0 : 1).replace('.', ',')} tỷ`
  if (a >= 1e6) return `${sign}${(a / 1e6).toFixed(a >= 1e7 ? 0 : 1).replace('.', ',')} tr`
  if (a >= 1e3) return `${sign}${Math.round(a / 1e3)} k`
  return `${sign}${a}`
}

// Business days in Vietnam, "yyyy-MM-dd", for the span asked: the server turns them into instants itself (BusinessCalendar).
function vietnamToday(): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date())
  const part = (type: string): string => parts.find((p) => p.type === type)?.value ?? ''
  return `${part('year')}-${part('month')}-${part('day')}`
}

function addDays(day: string, days: number): string {
  const d = new Date(`${day}T00:00:00Z`)
  d.setUTCDate(d.getUTCDate() + days)
  return d.toISOString().slice(0, 10)
}

function spanOf(kind: PeriodKind, today: string, custom: { from: string; to: string }): { from: string; to: string } {
  switch (kind) {
    case 'today':
      return { from: today, to: today }
    case 'yesterday':
      return { from: addDays(today, -1), to: addDays(today, -1) }
    case 'week':
      // From Monday.
      return { from: addDays(today, -((new Date(`${today}T00:00:00Z`).getUTCDay() + 6) % 7)), to: today }
    case 'month':
      return { from: `${today.slice(0, 8)}01`, to: today }
    default:
      return custom
  }
}

const WEEKDAYS = ['CN', 'T2', 'T3', 'T4', 'T5', 'T6', 'T7']
const dayLabel = (day: string): string => `${day.slice(8, 10)}/${day.slice(5, 7)}`
const weekday = (day: string): string => WEEKDAYS[new Date(`${day}T00:00:00Z`).getUTCDay()]

function ago(iso: string, now: string): string {
  const seconds = Math.max(0, Math.round((Date.parse(now) - Date.parse(iso)) / 1000))
  return seconds < 60 ? `${seconds} giây trước` : `${Math.floor(seconds / 60)} phút trước`
}

function gambleWord(gamble: api.SlotGambleLine): string {
  if (gamble.status === 2) return `X2 đang giữ ${fmt(gamble.credit)}`
  return gamble.status === 3 ? `X2 nhận ${fmt(gamble.credit)} sau ${gamble.picks} lần` : `X2 thua ${fmt(gamble.base)}`
}

// A spin in words: a big slot's says too whether it was free, its bonus round, the free spins it won and its X2.
function spinWord(spin: api.SlotLiveSpin): string {
  const bonus = spin.bonusWon ?? 0
  const words = [spin.jackpotWon > 0 ? `Nổ hũ ${fmt(spin.won + bonus + spin.jackpotWon)}` : spin.won + bonus > 0 ? `Thắng ${fmt(spin.won + bonus)}` : 'Không trúng']
  if (spin.free) words.unshift((spin.multiplier ?? 1) > 1 ? `Miễn phí ×${spin.multiplier}` : 'Miễn phí')
  if (bonus > 0) words.push(`vòng thưởng ${fmt(bonus)}`)
  if ((spin.freeSpinsWon ?? 0) > 0) words.push(`+${spin.freeSpinsWon} lượt miễn phí`)
  if (spin.gamble) words.push(gambleWord(spin.gamble))
  return words.join(' · ')
}

function cardName(code: number): string {
  return `${RANKS[Math.floor(code / 4)]}${SUITS[code % 4]}`
}

function symbolOf(game: GameKey, code: number): { src: string; name: string } {
  if (game === 'minipoker') {
    return { src: `/minislot/minipoker/cards/${code}.png`, name: cardName(code) }
  }

  if (game === 'thantai') {
    return { src: '', name: THAN_TAI.find((s) => s.code === code)?.name ?? String(code) }
  }

  const table = game === 'kimcuong' ? KIM_CUONG : game === 'thuycung' ? THUY_CUNG : game === 'avenger' ? AVENGER : game === 'haitac' ? HAI_TAC : DRAGON_BALL
  const symbol = table.find((s) => s.code === code)
  return symbol ? { src: `/minislot/${game}/${symbol.file}`, name: symbol.name } : { src: '', name: String(code) }
}

// The symbols an order can lay, in the palette's order.
const paletteOf = (game: GameKey): ReadonlyArray<{ code: number; name: string }> =>
  game === 'kimcuong' ? KIM_CUONG : game === 'thantai' ? THAN_TAI : game === 'thuycung' ? THUY_CUNG : game === 'avenger' ? AVENGER : game === 'haitac' ? HAI_TAC : DRAGON_BALL

// A symbol as the page draws it: the client's image, or Thần Tài's word on a colour.
function Glyph({ game, code }: { game: GameKey; code: number }): ReactNode {
  if (game === 'thantai') {
    const tile = THAN_TAI.find((s) => s.code === code)
    return (
      <span className={`ms-tt s${code}`} title={tile?.name ?? String(code)} data-code={code}>
        {tile?.short ?? '?'}
      </span>
    )
  }

  const s = symbolOf(game, code)
  return <img src={s.src} alt={s.name} title={s.name} data-code={code} />
}

// Cell indices row by row from the top of the screen: rows 2, 1, 0.
function screenOrder(reels: number): number[] {
  const cells: number[] = []
  for (const row of [2, 1, 0]) {
    for (let reel = 0; reel < reels; reel++) {
      cells.push(row * reels + reel)
    }
  }
  return cells
}

function allowedAt(game: GameKey, cell: number, reels: number): number[] {
  if (game === 'dragonball') {
    return cell % reels >= 3 ? DB_MULTIPLIER : DB_PAY
  }

  if (game === 'avenger') {
    const wild = AV_WILD_OF_REEL[cell % reels]
    return wild === undefined ? [2, ...AV_EVERYWHERE] : [wild, ...AV_EVERYWHERE]
  }

  if (game === 'haitac') {
    return HT_WILD_REELS.includes(cell % reels) ? [0, ...HT_EVERYWHERE] : HT_EVERYWHERE
  }

  // Every symbol of Thần Tài and of Thủy Cung is on every reel.
  return paletteOf(game).map((s) => s.code)
}

export function Symbols({ game, symbols, reels }: { game: GameKey; symbols: number[]; reels: number }): ReactNode {
  if (game === 'minipoker') {
    return (
      <div className="ms-mini cards">
        {symbols.map((code, i) => {
          const s = symbolOf(game, code)
          return <img key={i} src={s.src} alt={s.name} title={s.name} data-code={code} />
        })}
      </div>
    )
  }

  return (
    <div className={`ms-mini-grid r${reels}`}>
      {screenOrder(reels).map((cell) => (
        <Glyph key={cell} game={game} code={symbols[cell]} />
      ))}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------
// A game's badge: its colours and one clear symbol of its own (no lettering: the lobby icons' text blurs when small).
// ---------------------------------------------------------------------------------------------------------------------------
const BADGE_ART: Record<GameKey, readonly string[]> = {
  // K♥ and A♠ fanned (a card is 4 × rank + suit).
  minipoker: ['/minislot/minipoker/cards/51.png', '/minislot/minipoker/cards/0.png'],
  kimcuong: ['/minislot/kimcuong/symbol-1-blue.png'],
  dragonball: ['/minislot/dragonball/symbol-0-goku.png'],
  thantai: ['/minislot/lobby/top-jackpot-204-thantai.png'],
  thuycung: ['/minislot/lobby/top-jackpot-205-thuycung.png'],
  avenger: ['/minislot/lobby/top-jackpot-218-avenger.png'],
  haitac: ['/minislot/lobby/top-jackpot-217-haitac.png'],
}

export function GameBadge({ game, size = 'md' }: { game?: Game; size?: 'sm' | 'md' }): ReactNode {
  if (!game) {
    return (
      <span className={`ms-badge all ${size}`} aria-hidden="true">
        <svg viewBox="0 0 24 24">
          <rect x="3" y="3" width="8" height="8" rx="2" />
          <rect x="13" y="3" width="8" height="8" rx="2" />
          <rect x="3" y="13" width="8" height="8" rx="2" />
          <rect x="13" y="13" width="8" height="8" rx="2" />
        </svg>
      </span>
    )
  }

  return (
    <span className={`ms-badge ${game.key} ${size}`} title={game.name} aria-hidden="true">
      {BADGE_ART[game.key].map((src, i) => (
        <img key={src} className={`a${i}`} src={src} alt="" />
      ))}
    </span>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------
// The scope: every mini slot, or one — each with what the house kept today and how many are spinning now.
// ---------------------------------------------------------------------------------------------------------------------------
function ScopeTabs({ scope, watch, onPick }: { scope: Scope; watch: api.SlotWatch | null; onPick: (scope: Scope) => void }): ReactNode {
  const today = watch?.todayByGame ?? []
  const playing = (id?: number): number => (watch?.live.players ?? []).filter((p) => id === undefined || p.gameId === id).length
  const all = today.reduce((s, g) => s + g.houseNet, 0)
  return (
    <div className="ms-scope" role="tablist" aria-label="Game">
      <button type="button" role="tab" aria-selected={scope === 'all'} className={`ms-scope-tab all${scope === 'all' ? ' on' : ''}`} onClick={() => onPick('all')}>
        <GameBadge />
        <span className="ms-scope-text">
          <b>Cả {GAMES.length} game</b>
          <small>
            Hôm nay <em className={tone(all)}>{watch ? `${houseWord(all)} ${fmt(Math.abs(all))}` : '…'}</em>
          </small>
          <small>{watch ? `${playing()} người đang chơi` : ' '}</small>
        </span>
      </button>
      {GAMES.map((g) => {
        const net = today.find((x) => x.gameId === g.id)?.houseNet ?? 0
        const tile = watch?.games.find((x) => x.gameId === g.id)
        return (
          <button key={g.id} type="button" role="tab" aria-selected={scope === g.id} className={`ms-scope-tab ${g.key}${scope === g.id ? ' on' : ''}`} onClick={() => onPick(g.id)}>
            <GameBadge game={g} />
            <span className="ms-scope-text">
              <b>
                {g.name}
                {tile && !tile.open && <span className="ms-flag closed">Đóng</span>}
                {tile?.botsOn && <span className="ms-flag bot">Bot</span>}
              </b>
              <small>
                Hôm nay <em className={tone(net)}>{watch ? `${houseWord(net)} ${fmt(Math.abs(net))}` : '…'}</em>
              </small>
              <small>{watch ? `${playing(g.id)} người đang chơi` : ' '}</small>
            </span>
          </button>
        )
      })}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------
// What the house kept, day by day: one bar a day from a zero line, up blue it kept money, down red it lost money.
// ---------------------------------------------------------------------------------------------------------------------------
const CHART_H = 168
const CHART_PAD = 10

// A bar with its far end rounded (4 px) and its end on the zero line square.
function barPath(x: number, y: number, w: number, h: number, up: boolean): string {
  const r = Math.min(4, w / 2, h)
  if (up) {
    return `M${x},${y + h}V${y + r}Q${x},${y} ${x + r},${y}H${x + w - r}Q${x + w},${y} ${x + w},${y + r}V${y + h}Z`
  }

  return `M${x},${y}H${x + w}V${y + h - r}Q${x + w},${y + h} ${x + w - r},${y + h}H${x + r}Q${x},${y + h} ${x},${y + h - r}Z`
}

function DayChart({ days }: { days: api.SlotPeriodDay[] }): ReactNode {
  const box = useRef<HTMLDivElement>(null)
  const [width, setWidth] = useState(640)
  const [hover, setHover] = useState<number | null>(null)

  useLayoutEffect(() => {
    const element = box.current
    if (!element) return undefined
    setWidth(Math.max(240, Math.floor(element.getBoundingClientRect().width)))
    const observer = new ResizeObserver(([entry]) => setWidth(Math.max(240, Math.floor(entry.contentRect.width))))
    observer.observe(element)
    return () => observer.disconnect()
  }, [])

  const values = days.map((d) => d.houseNet)
  const top = Math.max(0, ...values)
  const bottom = Math.min(0, ...values)
  const span = top - bottom || 1
  const plot = CHART_H - 2 * CHART_PAD
  const zero = CHART_PAD + (top / span) * plot
  const band = width / days.length
  const barWidth = Math.max(2, Math.min(28, band - 2))
  const every = Math.ceil(days.length / 8)
  const shown = hover === null ? null : days[hover]

  return (
    <div className="ms-chart" ref={box}>
      <svg width={width} height={CHART_H} role="img" aria-label="Lãi lỗ của nhà cái từng ngày">
        <line className="ms-chart-zero" x1={0} x2={width} y1={zero} y2={zero} />
        {days.map((d, i) => {
          const h = (Math.abs(d.houseNet) / span) * plot
          const x = i * band + (band - barWidth) / 2
          const up = d.houseNet >= 0
          return (
            <g key={d.day} className={hover !== null && hover !== i ? 'dim' : ''}>
              {h > 0.5 && <path className={up ? 'pos' : 'neg'} d={barPath(x, up ? zero - h : zero, barWidth, h, up)} />}
              <rect
                className="ms-chart-hit"
                x={i * band}
                y={0}
                width={band}
                height={CHART_H}
                tabIndex={0}
                aria-label={`${dayLabel(d.day)}: ${houseWord(d.houseNet)} ${fmt(Math.abs(d.houseNet))}`}
                onMouseEnter={() => setHover(i)}
                onMouseLeave={() => setHover(null)}
                onFocus={() => setHover(i)}
                onBlur={() => setHover(null)}
              />
            </g>
          )
        })}
      </svg>
      <span className="ms-chart-y top">{top > 0 ? compact(top) : ''}</span>
      <span className="ms-chart-y bottom">{bottom < 0 ? compact(bottom) : ''}</span>
      <div className="ms-chart-x">
        {days.map((d, i) =>
          i % every === 0 || i === days.length - 1 ? (
            <span key={d.day} style={{ left: `${(i + 0.5) * band}px` }}>
              {days.length <= 8 ? `${weekday(d.day)} ${dayLabel(d.day)}` : dayLabel(d.day)}
            </span>
          ) : null,
        )}
      </div>
      {shown && hover !== null && (
        <div className="ms-tip" style={{ left: `${Math.min(Math.max((hover + 0.5) * band, 90), width - 90)}px` }}>
          <b>
            {weekday(shown.day)} {dayLabel(shown.day)}
          </b>
          <span className={tone(shown.houseNet)}>
            Nhà cái {houseWord(shown.houseNet).toLowerCase()} {fmt(Math.abs(shown.houseNet))}
          </span>
          <span>
            {fmt(shown.spins)} lượt · {fmt(shown.players)} người
          </span>
          {shown.rolled ? <span className="muted">Ngày đã nén: không còn tổng cược</span> : <span>Cược {fmt(shown.bet ?? 0)} · Trả {fmt(shown.paid ?? 0)}</span>}
        </div>
      )}
    </div>
  )
}

function DayTable({ days }: { days: api.SlotPeriodDay[] }): ReactNode {
  return (
    <div className="table-wrap">
      <table className="tbl compact ms-tbl">
        <thead>
          <tr>
            <th>Ngày</th>
            <th className="num">Lượt</th>
            <th className="num">Người</th>
            <th className="num">Cược</th>
            <th className="num">Trả thưởng</th>
            <th className="num">Nhà cái</th>
          </tr>
        </thead>
        <tbody>
          {[...days].reverse().map((d) => (
            <tr key={d.day}>
              <td>
                {weekday(d.day)} {dayLabel(d.day)}
              </td>
              <td className="num">{fmt(d.spins)}</td>
              <td className="num">{fmt(d.players)}</td>
              <td className="num">{d.bet === null ? '—' : fmt(d.bet)}</td>
              <td className="num">{d.paid === null ? '—' : fmt(d.paid)}</td>
              <td className={`num ${tone(d.houseNet)}`}>
                {houseWord(d.houseNet)} {fmt(Math.abs(d.houseNet))}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------
// Who is spinning now: a card each with the last spin in sight, opened to their spins of the day.
// ---------------------------------------------------------------------------------------------------------------------------
// A person whose last spin is this recent is spinning: one spin of the client and a breath.
const SPINNING_S = 20

function initials(name: string): string {
  const parts = name.trim().split(/[\s._-]+/).filter(Boolean)
  if (parts.length === 0) return '?'
  return (parts.length > 1 ? parts[0][0] + parts[parts.length - 1][0] : parts[0].slice(0, 2)).toUpperCase()
}

function LivePlayers({ players, now, onlyGame, onOrder }: {
  players: api.SlotLivePlayer[]
  now: string
  onlyGame?: number
  onOrder: (player: api.SlotLivePlayer) => void
}): ReactNode {
  const [open, setOpen] = useState<Set<string>>(new Set())
  const rows = onlyGame === undefined ? players : players.filter((p) => p.gameId === onlyGame)
  const toggle = (key: string): void =>
    setOpen((set) => {
      const next = new Set(set)
      if (next.has(key)) next.delete(key)
      else next.add(key)
      return next
    })

  if (rows.length === 0) {
    return <div className="ms-empty">Không ai quay trong 5 phút qua.</div>
  }

  return (
    <div className="ms-players">
      {rows.map((p) => {
        const key = `${p.playerId}:${p.gameId}`
        const isOpen = open.has(key)
        const game = GAMES.find((g) => g.id === p.gameId) ?? GAMES[0]
        const last = p.recent[0]
        const spinning = (Date.parse(now) - Date.parse(p.lastAt)) / 1000 < SPINNING_S
        const name = p.displayName || p.username
        return (
          <div key={key} className={`ms-player${isOpen ? ' open' : ''}${spinning ? ' spinning' : ''}`}>
            <div className="ms-player-head">
            <button type="button" className="ms-player-main" aria-expanded={isOpen} onClick={() => toggle(key)}>
              <span className="ms-player-who">
                <span className="ms-avatar">
                  {initials(name)}
                  <i className="ms-dot" />
                </span>
                <span className="ms-name">
                  <b>
                    {name}
                    {p.test && <span className="tag test">TEST</span>}
                  </b>
                  <small>{p.username}</small>
                </span>
              </span>
              <span className="ms-player-game">
                <GameBadge game={game} />
                <span className="ms-name">
                  <b>{game.name}</b>
                  <small>{last ? `mức ${stakeLabel(last.stake)}` : ''}</small>
                </span>
              </span>
              <span className="ms-player-stats">
                <span>
                  <small>Lượt</small>
                  <b>{fmt(p.spins)}</b>
                </span>
                <span>
                  <small>Cược</small>
                  <b>{fmt(p.bet)}</b>
                </span>
                <span>
                  <small>Trả</small>
                  <b>{fmt(p.paid)}</b>
                </span>
              </span>
              <span className={`ms-player-net ${tone(-p.net)}`}>
                <small>Hôm nay</small>
                <b>{playerWord(p.net)}</b>
              </span>
              <span className="ms-player-last">
                {last && <Symbols game={game.key} symbols={last.symbols} reels={game.reels} />}
                <small>
                  <em className={spinning ? 'live' : ''}>{spinning ? 'Đang quay' : ago(p.lastAt, now)}</em>
                  {last && ` · ${spinWord(last)}`}
                </small>
              </span>
              <span className="ms-caret" aria-hidden="true">
                ▸
              </span>
            </button>
            <button type="button" className="ms-player-act" onClick={() => onOrder(p)} title={`Đặt lệnh cho lượt kế tiếp của ${p.username}`}>
              🎯<span>Đặt lệnh</span>
            </button>
            </div>
            {isOpen && (
              <div className="ms-spins">
                {p.recent.map((s) => (
                  <div key={s.id} className={`ms-spin${s.jackpotWon > 0 ? ' pop' : ''}${s.free ? ' free' : ''}`}>
                    <span className="ms-spin-at">{clock(s.at)}</span>
                    <span className="ms-spin-stake">mức {stakeLabel(s.stake)}</span>
                    <Symbols game={game.key} symbols={s.symbols} reels={game.reels} />
                    <span className={`ms-spin-result ${s.won + (s.bonusWon ?? 0) + s.jackpotWon > 0 ? 'won' : ''}`}>
                      {spinWord(s)}
                      {SOURCE[s.source] && <span className={`ms-src s${s.source}`}>{SOURCE[s.source]}</span>}
                    </span>
                  </div>
                ))}
                {p.spins > p.recent.length && <div className="ms-spins-more">… và {fmt(p.spins - p.recent.length)} lượt trước đó hôm nay</div>}
              </div>
            )}
          </div>
        )
      })}
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------
// Everyone who spun in the span: searched by name, sorted by what they won, lost or spun.
// ---------------------------------------------------------------------------------------------------------------------------
type PeopleSort = 'won' | 'lost' | 'spins'

const PEOPLE_SORTS: ReadonlyArray<{ sort: PeopleSort; name: string }> = [
  { sort: 'won', name: 'Ăn nhiều nhất' },
  { sort: 'lost', name: 'Thua nhiều nhất' },
  { sort: 'spins', name: 'Quay nhiều nhất' },
]

const PEOPLE_SHOWN = 20

function PeriodPlayers({ players, span }: { players: api.SlotPeriodPlayer[]; span: string }): ReactNode {
  const [sort, setSort] = useState<PeopleSort>('won')
  const [search, setSearch] = useState('')
  const [everyone, setEveryone] = useState(false)
  const q = search.trim().toLowerCase()
  const rows = players
    .filter((p) => q === '' || p.username.toLowerCase().includes(q) || (p.displayName ?? '').toLowerCase().includes(q))
    .sort((a, b) => (sort === 'won' ? b.net - a.net : sort === 'lost' ? a.net - b.net : b.spins - a.spins) || a.playerId - b.playerId)
  const shown = everyone ? rows : rows.slice(0, PEOPLE_SHOWN)

  return (
    <section className="ms-card">
      <div className="ms-card-head">
        <h2>Người chơi trong kỳ</h2>
        <small>
          {span} · {fmt(players.length)} người
        </small>
        <span className="ms-tools push">
          <input className="input" type="search" value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Tìm tên…" aria-label="Tìm người chơi" />
          <span className="ms-modes" role="tablist" aria-label="Xếp theo">
            {PEOPLE_SORTS.map((x) => (
              <button key={x.sort} type="button" role="tab" aria-selected={sort === x.sort} className={sort === x.sort ? 'on' : ''} onClick={() => setSort(x.sort)}>
                {x.name}
              </button>
            ))}
          </span>
        </span>
      </div>
      {rows.length === 0 ? (
        <div className="ms-empty">{players.length === 0 ? 'Chưa ai quay trong kỳ.' : 'Không thấy ai có tên này.'}</div>
      ) : (
        <div className="table-wrap">
          <table className="tbl ms-tbl ms-people-tbl">
            <thead>
              <tr>
                <th>#</th>
                <th>Người chơi</th>
                <th>Game</th>
                <th className="num">Lượt</th>
                <th className="num">Cược</th>
                <th className="num">Trả</th>
                <th className="num">Ăn / thua</th>
                <th>Lần quay cuối</th>
              </tr>
            </thead>
            <tbody>
              {shown.map((p, i) => (
                <tr key={p.playerId}>
                  <td className="ms-rank">{i + 1}</td>
                  <td>
                    <span className="ms-name">
                      <b>
                        {p.displayName || p.username}
                        {p.test && <span className="tag test">TEST</span>}
                      </b>
                      <small>{p.username}</small>
                    </span>
                  </td>
                  <td>
                    <span className="ms-icons">
                      {p.games.map((g) => (
                        <GameBadge key={g} game={GAMES.find((x) => x.id === g)} size="sm" />
                      ))}
                    </span>
                  </td>
                  <td className="num">{fmt(p.spins)}</td>
                  <td className="num">{p.bet === null ? '—' : fmt(p.bet)}</td>
                  <td className="num">{p.paid === null ? '—' : fmt(p.paid)}</td>
                  <td className={`num ms-net ${tone(-p.net)}`}>{playerWord(p.net)}</td>
                  <td className="muted-sm">{p.lastAt ? at(p.lastAt) : '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {rows.length > PEOPLE_SHOWN && (
        <button type="button" className="btn sm ghost ms-more" onClick={() => setEveryone((x) => !x)}>
          {everyone ? 'Thu gọn' : `Xem cả ${fmt(rows.length)} người`}
        </button>
      )}
    </section>
  )
}

function WatchView({
  watch,
  scope,
  onPick,
  period,
  onPeriod,
  draft,
  onDraft,
  onCustom,
  onOrder,
  control,
}: {
  watch: api.SlotWatch | null
  scope: Scope
  onPick: (scope: Scope) => void
  period: PeriodKind
  onPeriod: (kind: PeriodKind) => void
  draft: { from: string; to: string }
  onDraft: (draft: { from: string; to: string }) => void
  onCustom: () => void
  onOrder: (player: api.SlotLivePlayer) => void
  control: ReactNode
}): ReactNode {
  const [asTable, setAsTable] = useState(false)
  const p = watch?.period
  const totals = p?.totals
  const rolled = p?.days.some((d) => d.rolled) ?? false
  const bots = !watch ? 0 : scope === 'all' ? watch.live.botsActive : (watch.live.botsByGame[String(scope)] ?? 0)
  const playing = !watch ? 0 : watch.live.players.filter((x) => scope === 'all' || x.gameId === scope).length
  const span =
    period === 'custom' && p && p.days.length > 0
      ? `${dayLabel(p.days[0].day)} – ${dayLabel(p.days[p.days.length - 1].day)}`
      : (PERIODS.find((x) => x.kind === period)?.name ?? '')

  return (
    <>
      <section className="ms-card ms-now">
        <div className="ms-card-head">
          <h2>
            <span className={`ms-pulse${playing > 0 ? ' on' : ''}`} aria-hidden="true" />
            Đang chơi
            <span className="ms-count">{playing}</span>
          </h2>
          <small>quay trong 5 phút qua · cập nhật mỗi 5 giây · bấm vào một người để xem từng lượt</small>
          {bots > 0 && <span className="ms-flag bot push">{bots} bot đang quay</span>}
        </div>
        {watch ? (
          <LivePlayers players={watch.live.players} now={watch.now} onlyGame={scope === 'all' ? undefined : scope} onOrder={onOrder} />
        ) : (
          <div className="ms-empty">Đang đọc…</div>
        )}
      </section>

      <section className="ms-card">
        <div className="ms-card-head">
          <h2>Lãi lỗ của nhà cái</h2>
          <small>chỉ tính người chơi · số xanh: nhà cái lãi · số đỏ: nhà cái mất tiền</small>
        </div>
        <div className="ms-period">
          <span className="ms-modes" role="tablist" aria-label="Kỳ">
            {PERIODS.map((x) => (
              <button key={x.kind} type="button" role="tab" aria-selected={period === x.kind} className={period === x.kind ? 'on' : ''} onClick={() => onPeriod(x.kind)}>
                {x.name}
              </button>
            ))}
          </span>
          <form
            className="ms-custom"
            onSubmit={(e) => {
              e.preventDefault()
              onCustom()
            }}
          >
            <input className="input" type="date" value={draft.from} max={draft.to} onChange={(e) => onDraft({ ...draft, from: e.target.value })} aria-label="Từ ngày" />
            <span aria-hidden="true">→</span>
            <input className="input" type="date" value={draft.to} min={draft.from} onChange={(e) => onDraft({ ...draft, to: e.target.value })} aria-label="Đến ngày" />
            <button type="submit" className={`btn sm${period === 'custom' ? ' primary' : ''}`}>
              Xem
            </button>
          </form>
        </div>

        <div className="ms-kpis">
          <div className="ms-kpi hero">
            <span>Nhà cái lãi / lỗ · {span}</span>
            <b>
              {totals ? fmt(Math.abs(totals.houseNet)) : '…'}
              {totals && <em className={`ms-tone ${tone(totals.houseNet)}`}>{houseWord(totals.houseNet)}</em>}
            </b>
          </div>
          <div className="ms-kpi">
            <span>Tổng cược{rolled ? ' *' : ''}</span>
            <b>{totals ? fmt(totals.bet) : '…'}</b>
          </div>
          <div className="ms-kpi">
            <span>Trả thưởng{rolled ? ' *' : ''}</span>
            <b>{totals ? fmt(totals.paid) : '…'}</b>
            <small>gồm tiền nổ hũ</small>
          </div>
          <div className="ms-kpi">
            <span>Người chơi</span>
            <b>{totals ? fmt(totals.players) : '…'}</b>
          </div>
          <div className="ms-kpi">
            <span>Lượt quay</span>
            <b>{totals ? fmt(totals.spins) : '…'}</b>
          </div>
        </div>
        {rolled && p?.rolledUpDay && (
          <p className="ms-note after">* Các ngày tới {dayLabel(p.rolledUpDay)} đã nén: còn lãi lỗ và số lượt, không còn tổng cược và trả thưởng.</p>
        )}

        {p && p.days.length > 1 && (
          <div className="ms-days">
            <div className="ms-card-head">
              <h3>Từng ngày</h3>
              <span className="ms-legend">
                <i className="pos" /> Lãi <i className="neg" /> Lỗ
              </span>
              <button type="button" className="btn sm ghost push" onClick={() => setAsTable((x) => !x)}>
                {asTable ? 'Xem biểu đồ' : 'Xem dạng bảng'}
              </button>
            </div>
            {asTable ? <DayTable days={p.days} /> : <DayChart days={p.days} />}
          </div>
        )}

        {scope === 'all' && p && (
          <div className="table-wrap ms-gap">
            <table className="tbl compact ms-tbl ms-by-game">
              <thead>
                <tr>
                  <th>Game</th>
                  <th className="num">Lượt</th>
                  <th className="num">Người</th>
                  <th className="num">Cược</th>
                  <th className="num">Trả thưởng</th>
                  <th className="num">Nhà cái</th>
                </tr>
              </thead>
              <tbody>
                {p.games.map((g) => (
                  <tr key={g.gameId} onClick={() => onPick(g.gameId)} title="Xem riêng game này">
                    <td>
                      <span className="ms-game-cell">
                        <GameBadge game={GAMES.find((x) => x.id === g.gameId)} size="sm" />
                        {gameName(g.gameId)}
                      </span>
                    </td>
                    <td className="num">{fmt(g.spins)}</td>
                    <td className="num">{fmt(g.players)}</td>
                    <td className="num">{fmt(g.bet)}</td>
                    <td className="num">{fmt(g.paid)}</td>
                    <td className={`num ${tone(g.houseNet)}`}>
                      {houseWord(g.houseNet)} {fmt(Math.abs(g.houseNet))}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {control}

      {p && <PeriodPlayers players={p.players} span={span} />}
    </>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------
// Control: one game's jackpots, its bots, an order for an account's next spin (auto-lose: its own page, AutoLose.tsx).
// ---------------------------------------------------------------------------------------------------------------------------
function Pools({ board, game, popped }: { board: api.SlotBoard; game: Game; popped: Set<number> }): ReactNode {
  return (
    <div className="ms-pools">
      {board.pools.map((pool) => {
        const grown = pool.amount - pool.seed
        // The bar fills at a fifth over the seed: some week of the bots' 3% a day.
        const fill = Math.max(0, Math.min(100, (100 * grown) / (pool.seed * 0.2)))
        return (
          <div key={pool.stake} className={`ms-pool${popped.has(pool.stake) ? ' popped' : ''}`}>
            <div className="ms-pool-stake">
              <span className="ms-chip">
                <img src={game.chip} alt="" />
                <b>{stakeLabel(pool.stake)}</b>
              </span>
              HŨ MỨC {stakeLabel(pool.stake)}
            </div>
            <div className="ms-pool-amount">{fmt(pool.amount)}</div>
            <div className="ms-bar" aria-hidden="true">
              <i style={{ width: `${fill}%` }} />
            </div>
            <div className="ms-pool-foot">
              <span>
                Mầm <b>{fmt(pool.seed)}</b>
              </span>
              <span className={grown > 0 ? 'up' : ''}>{grown > 0 ? `+${fmt(grown)}` : fmt(grown)}</span>
            </div>
            <div className="ms-pool-foot">
              <span>
                Góp hôm nay <b>{fmt(pool.contributed)}</b>
              </span>
              <span>
                Nổ <b>{pool.pops}</b> lần
              </span>
            </div>
          </div>
        )
      })}
    </div>
  )
}

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }

// A game's jackpot bots (docs/THIET-KE-MINI-SLOT.md §12, docs/THIET-KE-SLOT-LON.md §19 BS4): its switch and what they did today.
function BotsPanel({ game, board, busy, write }: {
  game: Game
  board: api.SlotBoard | null
  busy: boolean
  write: (done: Promise<api.Result<null>>, ok: string) => Promise<void>
}): ReactNode {
  const bots = (board?.bySource ?? []).filter((r) => r.bot)
  const sum = (pick: (r: api.SlotSourceRow) => number): number => bots.reduce((s, r) => s + pick(r), 0)

  return (
    <section className="ms-panel bots">
      <div className="ms-panel-head">
        <h2>🤖 Bot quay hũ</h2>
        <small>hũ tăng khoảng 3% mầm mỗi ngày</small>
        <span className="push ms-row">
          <span className="ms-switch-label">{board?.botsOn ? 'Bật' : 'Tắt'}</span>
          <button
            type="button"
            role="switch"
            className="ms-switch"
            aria-checked={board?.botsOn ?? false}
            aria-label="Bật hoặc tắt bot quay hũ"
            disabled={busy || !board}
            onClick={() => board && void write(api.setSlotBots(game.id, !board.botsOn), board.botsOn ? 'Đã tắt bot.' : 'Đã bật bot: hũ sẽ nhích dần.')}
          />
        </span>
      </div>
      <div className="ms-kpis small">
        <div className="ms-kpi">
          <span>Lượt bot hôm nay</span>
          <b>{fmt(sum((r) => r.spins))}</b>
        </div>
        <div className="ms-kpi">
          <span>Góp vào hũ (nhà cái bù)</span>
          <b>{fmt(sum((r) => r.contributed))}</b>
        </div>
      </div>
      <p className="ms-note after">Bot không bao giờ nổ hũ, chỉ góp vào hũ cho hũ tăng. Muốn nổ thì đặt lệnh cho người đang chơi. Lượt của bot không tính vào lãi lỗ ở trên.</p>
    </section>
  )
}

// A game's virtual jackpot history and top (docs/THIET-KE-SLOT-LON.md §19, VH1, VT1, VH3): display only, beside the real ones.
function VirtualPanel({ game, board, busy, write }: {
  game: Game
  board: api.SlotBoard | null
  busy: boolean
  write: (done: Promise<api.Result<null>>, ok: string) => Promise<void>
}): ReactNode {
  return (
    <section className="ms-panel bots">
      <div className="ms-panel-head">
        <h2>🏆 Lịch sử hũ &amp; vinh danh ảo</h2>
        <small>chỉ hiển thị, không tiền</small>
        <span className="push ms-row">
          <span className="ms-switch-label">{board?.virtualOn ? 'Bật' : 'Tắt'}</span>
          <button
            type="button"
            role="switch"
            className="ms-switch"
            aria-checked={board?.virtualOn ?? false}
            aria-label="Bật hoặc tắt lịch sử hũ và vinh danh ảo"
            disabled={busy || !board}
            onClick={() => board && void write(api.setSlotVirtual(game.id, !board.virtualOn), board.virtualOn ? 'Đã tắt lịch sử & vinh danh ảo.' : 'Đã bật lịch sử & vinh danh ảo.')}
          />
        </span>
      </div>
      <p className="ms-note after">Lần nổ hũ và thắng lớn ảo hiện trong popup Lịch sử hũ và Vinh danh của game, cùng lượt thật. Không ghi DB, không trừ hũ thật; tắt thì biến mất sau khoảng 30 giây.</p>
    </section>
  )
}

// A big slot's own lever and numbers of the day (docs/THIET-KE-SLOT-LON.md §9): X2's lose lever where it has X2, and the people's
// free spins, bonus rounds and X2. Its bots have the panel every game has (BotsPanel, §19 BS4).
function BigSlotPanel({ game, board, busy, write }: {
  game: Game
  board: api.SlotBoard | null
  busy: boolean
  write: (done: Promise<api.Result<null>>, ok: string) => Promise<void>
}): ReactNode {
  const [draft, setDraft] = useState('')
  const people = (board?.bySource ?? []).filter((r) => !r.bot)
  const sum = (pick: (r: api.SlotSourceRow) => number): number => people.reduce((s, r) => s + pick(r), 0)
  const x2 = board?.gambles
  const percent = Number(draft.replace(',', '.'))
  const valid = draft.trim() !== '' && Number.isFinite(percent) && percent >= 0 && percent <= 100

  return (
    <section className="ms-panel bots">
      <div className="ms-panel-head">
        <h2>{game.x2 ? '🃏 X2 · lượt miễn phí · vòng thưởng' : `🎁 Lượt miễn phí · ${game.bonusName}`}</h2>
        <small>{!game.x2 ? 'không có X2' : board ? (board.gambleLoseBp > 0 ? `X2 thua ${board.gambleLoseBp / 100}%` : 'X2 không can thiệp') : '…'}</small>
      </div>
      {game.x2 && (
      <div className="ms-row">
        <input
          className="input"
          inputMode="decimal"
          value={draft}
          onChange={(e) => setDraft(e.target.value)}
          placeholder="X2 thua % (0–100)"
          aria-label="Phần trăm lần lật X2 bị ép thua"
        />
        <button
          type="button"
          className="btn primary"
          disabled={busy || !valid}
          onClick={() => void write(api.setSlotGambleLose(game.id, Math.round(percent * 100)), percent > 0 ? `Đã đặt X2 thua ${percent}%.` : 'Đã tắt X2 thua.')}
        >
          Đặt
        </button>
        <button type="button" className="btn" disabled={busy || !board || board.gambleLoseBp === 0} onClick={() => void write(api.setSlotGambleLose(game.id, 0), 'Đã tắt X2 thua.')}>
          Tắt
        </button>
      </div>
      )}
      <div className="ms-kpis small">
        <div className="ms-kpi">
          <span>Lượt miễn phí hôm nay</span>
          <b>{fmt(sum((r) => r.freeSpins ?? 0))}</b>
        </div>
        <div className="ms-kpi">
          <span>Lượt miễn phí trúng thêm</span>
          <b>{fmt(sum((r) => r.freeSpinsWon ?? 0))}</b>
        </div>
        <div className="ms-kpi">
          <span>{game.bonusName} · đã trả</span>
          <b>
            {fmt(sum((r) => r.bonusRounds ?? 0))} · {fmt(sum((r) => r.bonusWon ?? 0))}
          </b>
        </div>
        {game.key === 'haitac' && (
          <>
            <div className="ms-kpi">
              <span>Chuỗi bắt đầu quay · trong đó ×2</span>
              <b>
                {fmt(sum((r) => r.chainsStarted ?? 0))} · {fmt(sum((r) => r.chainsDoubled ?? 0))}
              </b>
            </div>
            <div className="ms-kpi">
              <span>Chuỗi trúng (mỗi chuỗi {HT_CHAIN_SPINS} lượt)</span>
              <b>{fmt(Math.floor(sum((r) => r.freeSpinsWon ?? 0) / HT_CHAIN_SPINS))}</b>
            </div>
            <div className="ms-kpi">
              <span>Tiền các lượt miễn phí</span>
              <b>{fmt(sum((r) => r.freeWon ?? 0))}</b>
            </div>
          </>
        )}
        {game.x2 && (
          <>
            <div className="ms-kpi">
              <span>X2 bắt đầu · nhận · thua</span>
              <b>{x2 ? `${fmt(x2.started)} · ${fmt(x2.collected)} · ${fmt(x2.lost)}` : '…'}</b>
            </div>
            <div className="ms-kpi">
              <span>X2 cược vào · trả ra</span>
              <b>{x2 ? `${fmt(x2.gambled)} · ${fmt(x2.paidBack)}` : '…'}</b>
            </div>
            <div className="ms-kpi">
              <span>Lần lật bị ép thua</span>
              <b>{x2 ? fmt(x2.steered) : '…'}</b>
            </div>
          </>
        )}
      </div>
      <p className="ms-note after">
        {game.x2 ? 'X2 thua % chỉ đổi lần lật đáng ra thắng, và ghi dấu lần lật đó. ' : ''}
        {game.key === 'haitac'
          ? 'Lệnh ép lượt và auto thua chỉ áp lượt trả tiền: chuỗi miễn phí luôn quay theo bộ ký hiệu riêng, cột Wild dính tới hết chuỗi. '
          : 'Lệnh ép lượt và auto thua áp cả lượt miễn phí. '}
        Slot lớn không có bot quay hũ.
      </p>
    </section>
  )
}

function ControlView({ game, board, playing, prefill, onPrefilled, busy, write, toast }: {
  game: Game
  board: api.SlotBoard | null
  playing: api.SlotLivePlayer[]
  prefill: Prefill | null
  onPrefilled: () => void
  busy: boolean
  write: (done: Promise<api.Result<null>>, ok: string) => Promise<void>
  toast: (kind: Toast['kind'], text: string) => void
}): ReactNode {
  const [username, setUsername] = useState('')
  const [mode, setMode] = useState<'pop' | 'symbols'>('pop')
  const [hand, setHand] = useState<number[]>([])
  const [grid, setGrid] = useState<number[]>(game.key === 'minipoker' ? [] : [...GRID_PRESETS[game.key][0].grid])
  const [paint, setPaint] = useState(1)
  const [popped, setPopped] = useState<Set<number>>(new Set())
  const lastPops = useRef<Record<number, number>>({})
  const orderBox = useRef<HTMLElement>(null)

  // An order asked from a live card: its name in the box, the box in sight.
  useEffect(() => {
    if (!prefill || prefill.gameId !== game.id) return
    setUsername(prefill.username)
    orderBox.current?.scrollIntoView({ behavior: 'smooth', block: 'start' })
    onPrefilled()
  }, [prefill, game.id, onPrefilled])

  // A pool whose pop count rose since the last read flashes.
  useEffect(() => {
    if (!board) return
    const flashed = new Set<number>()
    for (const pool of board.pools) {
      if (lastPops.current[pool.stake] !== undefined && pool.pops > lastPops.current[pool.stake]) flashed.add(pool.stake)
      lastPops.current[pool.stake] = pool.pops
    }
    if (flashed.size > 0) setPopped(flashed)
  }, [board])

  const symbols: number[] | null = mode === 'pop' ? null : game.key === 'minipoker' ? hand : grid
  const symbolsOk = symbols === null || (symbols.length === game.count && (game.key !== 'minipoker' || new Set(symbols).size === 5))
  const name = username.trim()
  // The bots spin only an open game (the driver reads both switches): on but closed says so.
  const botsWord = !board ? '…' : !board.botsOn ? 'Bot tắt' : board.open ? 'Bot đang quay' : 'Bot bật · game đóng'

  const pickCard = (code: number): void => {
    setHand((h) => (h.includes(code) ? h.filter((c) => c !== code) : h.length >= 5 ? h : [...h, code]))
  }
  const paintCell = (cell: number): void => {
    if (!allowedAt(game.key, cell, game.reels).includes(paint)) {
      toast(
        'info',
        game.key === 'dragonball'
          ? 'Cuộn 4–5 chỉ có ×3, ×5, ×10 và Frieza; cuộn 1–3 không có hệ số.'
          : game.key === 'avenger'
            ? 'Wild Captain Marvel chỉ ở cuộn 2, Wild Iron Man chỉ ở cuộn 4, Jackpot chỉ ở cuộn 1, 3, 5.'
            : game.key === 'haitac'
              ? 'Wild chỉ ở cuộn 2, 3, 4.'
              : 'Ký hiệu này không đặt được ở đây.',
      )
      return
    }

    // Avenger and Hải Tặc: a Wild covers its reel whole (AV2, HT3); anything else laid on a covered reel uncovers it, its other cells
    // Hulk (Avenger) or 8 (Hải Tặc).
    const reel = cell % game.reels
    const wild = game.key === 'avenger' ? AV_WILD_OF_REEL[reel] : game.key === 'haitac' && HT_WILD_REELS.includes(reel) ? 0 : undefined
    if (wild !== undefined) {
      const uncovered = game.key === 'haitac' ? HT_UNCOVERED : AV_UNCOVERED
      setGrid((g) => {
        const covered = g.every((v, i) => i % game.reels !== reel || v === wild)
        return g.map((v, i) => (i === cell ? paint : i % game.reels !== reel ? v : paint === wild ? wild : covered ? uncovered : v))
      })
      return
    }

    setGrid((g) => g.map((v, i) => (i === cell ? paint : v)))
  }

  return (
    <section className="ms-control">
      <div className="ms-section-title">
        <h2>🎛️ Chỉnh cầu · {game.name}</h2>
        <small>{game.x2 ? 'hũ, lệnh cho lượt kế tiếp, X2 thua % · auto thua ở mục Auto thua' : game.big ? 'hũ, lệnh cho lượt kế tiếp · auto thua ở mục Auto thua' : 'hũ, lệnh cho lượt kế tiếp, bot quay hũ · auto thua ở mục Auto thua'}</small>
      </div>
      <div className="ms-stage">
        <div className="ms-stage-top">
          {game.logo ? <img className={`ms-logo${game.cropLogo ? ' crop' : ''}`} src={game.logo} alt={game.name} /> : <span className="ms-logo-text">{game.name}</span>}
          <div className="ms-stage-flags">
            <span className={`ms-flag ${board?.open ? 'open' : 'closed'}`}>{board ? (board.open ? 'Game đang mở' : 'Game đang đóng') : '…'}</span>
            {game.x2 && (
              <span className={`ms-flag ${board && board.gambleLoseBp > 0 ? 'lose' : 'idle'}`}>
                {board ? (board.gambleLoseBp > 0 ? `X2 thua ${board.gambleLoseBp / 100}%` : 'X2 thua tắt') : '…'}
              </span>
            )}
            <span className={`ms-flag ${board?.botsOn && board.open ? 'bot' : 'idle'}`}>{botsWord}</span>
            {board && (
              <span className={`ms-flag ${board.autoLoseBp > 0 ? 'lose' : 'idle'}`} title="Đổi ở mục Auto thua">
                {board.autoLoseBp > 0 ? `Auto thua ${board.autoLoseBp / 100}%` : 'Auto thua tắt'}
              </span>
            )}
          </div>
        </div>
        {board ? <Pools board={board} game={game} popped={popped} /> : <div className="ms-empty">Đang đọc hũ…</div>}
      </div>

      <div className="ms-panels control">
        {game.big && <BigSlotPanel game={game} board={board} busy={busy} write={write} />}
        <BotsPanel game={game} board={board} busy={busy} write={write} />
        <VirtualPanel game={game} board={board} busy={busy} write={write} />

        <section className="ms-panel order" ref={orderBox}>
          <div className="ms-panel-head">
            <h2>🎰 Lệnh cho lượt kế tiếp</h2>
            <small>một tài khoản, một lượt</small>
          </div>
          <div className="ms-row">
            <input className="input" value={username} onChange={(e) => setUsername(e.target.value)} placeholder="Tên đăng nhập" aria-label="Tên đăng nhập" />
            <span className="ms-modes" role="tablist" aria-label="Loại lệnh">
              <button type="button" role="tab" aria-selected={mode === 'pop'} className={mode === 'pop' ? 'on' : ''} onClick={() => setMode('pop')}>
                Nổ hũ
              </button>
              <button type="button" role="tab" aria-selected={mode === 'symbols'} className={mode === 'symbols' ? 'on' : ''} onClick={() => setMode('symbols')}>
                Đặt ký hiệu
              </button>
            </span>
          </div>
          {playing.length > 0 && (
            <div className="ms-quick">
              <small>Đang chơi game này:</small>
              {playing.map((p) => (
                <button key={p.playerId} type="button" className={username === p.username ? 'on' : ''} onClick={() => setUsername(p.username)}>
                  {p.displayName || p.username}
                  <em className={tone(-p.net)}>{playerWord(p.net)}</em>
                </button>
              ))}
            </div>
          )}

          <div className="ms-editor">
            <div className="ms-editor-stage">
              {mode === 'pop' ? (
                <div className="ms-pop-hero">
                  <img src={game.popArt} alt="Nổ hũ" />
                  <p>Lượt kế tiếp của tài khoản nổ hũ đúng mức cược nó quay, trên một dòng nó chơi.</p>
                </div>
              ) : game.key === 'minipoker' ? (
                <>
                  <p className="ms-editor-hint">Chọn 5 lá khác nhau; bấm lá trên tay để bỏ.</p>
                  <div className="ms-hand">
                    {[0, 1, 2, 3, 4].map((i) =>
                      hand[i] !== undefined ? (
                        <button key={i} type="button" onClick={() => pickCard(hand[i])} aria-label={`Bỏ ${cardName(hand[i])}`}>
                          <img src={symbolOf('minipoker', hand[i]).src} alt={cardName(hand[i])} />
                        </button>
                      ) : (
                        <span key={i} className="slot empty">
                          ?
                        </span>
                      ),
                    )}
                  </div>
                  <div className="ms-presets">
                    {POKER_PRESETS.map((p) => (
                      <button key={p.name} type="button" onClick={() => setHand([...p.cards])}>
                        {p.name}
                      </button>
                    ))}
                  </div>
                  <div className="ms-deck">
                    {[0, 1, 2, 3].map((suit) =>
                      RANKS.map((_, rank) => {
                        const code = rank * 4 + suit
                        return (
                          <button key={code} type="button" className={hand.includes(code) ? 'used' : ''} onClick={() => pickCard(code)} aria-label={cardName(code)}>
                            <img src={symbolOf('minipoker', code).src} alt="" loading="lazy" />
                          </button>
                        )
                      }),
                    )}
                  </div>
                </>
              ) : (
                <>
                  <p className="ms-editor-hint">Chọn ký hiệu bên dưới rồi bấm vào ô. Hàng dưới cùng là hàng đầu của dây ký hiệu, như máy của client.</p>
                  <div className={`ms-grid r${game.reels}${game.key === 'thantai' ? ' tt' : ''}`}>
                    {screenOrder(game.reels).map((cell) => {
                      const s = symbolOf(game.key, grid[cell] ?? 0)
                      return (
                        <button
                          key={cell}
                          type="button"
                          className={`ms-cell${game.key === 'dragonball' && cell % game.reels >= 3 ? ' mul' : ''}`}
                          onClick={() => paintCell(cell)}
                          aria-label={`Ô ${cell}: ${s.name}`}
                        >
                          <Glyph game={game.key} code={grid[cell] ?? 0} />
                        </button>
                      )
                    })}
                  </div>
                  <div className="ms-palette">
                    {paletteOf(game.key).map((s, i, all) => (
                      <Fragment key={s.code}>
                        {game.key === 'dragonball' && i > 0 && all[i - 1].code === 3 && <span className="sep" />}
                        <button type="button" className={paint === s.code ? 'on' : ''} onClick={() => setPaint(s.code)} aria-label={s.name} title={s.name}>
                          <Glyph game={game.key} code={s.code} />
                        </button>
                      </Fragment>
                    ))}
                  </div>
                  <div className="ms-presets center">
                    {GRID_PRESETS[game.key].map((p) => (
                      <button key={p.name} type="button" onClick={() => setGrid([...p.grid])}>
                        {p.name}
                      </button>
                    ))}
                  </div>
                </>
              )}
            </div>
            <div className="ms-row">
              <button
                type="button"
                className="btn primary"
                disabled={busy || name === '' || !symbolsOk}
                onClick={() => void write(api.orderSlotSpin(game.id, name, symbols), symbols ? `Đã đặt ký hiệu cho lượt kế tiếp của ${name}.` : `Đã đặt nổ hũ cho lượt kế tiếp của ${name}.`)}
              >
                Đặt lệnh
              </button>
              <button type="button" className="btn" disabled={busy || name === ''} onClick={() => void write(api.cancelSlotOrder(game.id, name), `Đã huỷ lệnh chờ của ${name}.`)}>
                Huỷ lệnh chờ
              </button>
              {mode === 'symbols' && game.key === 'minipoker' && hand.length < 5 && <span className="muted-sm">Còn thiếu {5 - hand.length} lá.</span>}
            </div>
          </div>
        </section>

        <section className="ms-panel orders">
          <div className="ms-panel-head">
            <h2>📋 Lệnh đã đặt</h2>
            <small>lệnh chờ lên đầu</small>
          </div>
          {(board?.orders ?? []).length === 0 ? (
            <div className="ms-empty">Chưa có lệnh nào.</div>
          ) : (
            <div className="ms-list">
              {(board?.orders ?? []).map((order) => {
                const status = ORDER_STATUS[order.status] ?? { text: String(order.status), pill: 'wait' }
                return (
                  <div key={order.id} className={`ms-line${order.symbols ? '' : ' pop'}`}>
                    <span className="ms-line-id">#{order.id}</span>
                    <div className="ms-line-main">
                      <div className="ms-line-who">
                        {order.username}
                        <span className={`pill ${status.pill}`}>{status.text}</span>
                        <span className="meta">
                          {at(order.createdAt)} · {order.createdBy}
                          {order.appliedSpinId ? ` · lượt #${order.appliedSpinId}` : ''}
                        </span>
                      </div>
                      {order.symbols ? <Symbols game={game.key} symbols={order.symbols} reels={game.reels} /> : <span className="ms-src s2">💥 Nổ hũ</span>}
                    </div>
                    <span />
                  </div>
                )
              })}
            </div>
          )}
        </section>
      </div>
    </section>
  )
}

export default function MiniSlot({ onExpired }: { onExpired: () => void }): ReactNode {
  const [scope, setScope] = useState<Scope>('all')
  const [prefill, setPrefill] = useState<Prefill | null>(null)
  const [period, setPeriod] = useState<PeriodKind>('today')
  const [custom, setCustom] = useState(() => ({ from: vietnamToday(), to: vietnamToday() }))
  const [draft, setDraft] = useState(custom)
  const [watch, setWatch] = useState<{ key: string; value: api.SlotWatch } | null>(null)
  const [board, setBoard] = useState<{ game: number; value: api.SlotBoard } | null>(null)
  const [stale, setStale] = useState(false)
  const [busy, setBusy] = useState(false)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const watchSeq = useRef(0)
  const boardSeq = useRef(0)

  const game = GAMES.find((g) => g.id === scope)
  const span = spanOf(period, vietnamToday(), custom)
  const watchKey = `${scope}|${span.from}|${span.to}`

  const toast = useCallback((kind: Toast['kind'], text: string) => {
    const id = ++toastId.current
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3600)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 4000)
  }, [])

  // A read that fails says so until one succeeds, and no longer (a deploy restarts the admin host for a moment).
  const loadWatch = useCallback(async () => {
    const { from, to } = spanOf(period, vietnamToday(), custom)
    const key = `${scope}|${from}|${to}`
    const mine = ++watchSeq.current
    try {
      const result = await api.getSlotWatch(scope === 'all' ? undefined : scope, from, to)
      if (mine !== watchSeq.current) return
      if (!result.ok && result.status === 401) {
        onExpired()
        return
      }

      if (result.ok) setWatch({ key, value: result.value })
      setStale(!result.ok)
    } catch {
      if (mine === watchSeq.current) setStale(true)
    }
  }, [scope, period, custom, onExpired])

  const loadBoard = useCallback(async () => {
    if (scope === 'all') return
    const today = vietnamToday()
    const mine = ++boardSeq.current
    try {
      const result = await api.getSlotBoard(scope, today, today)
      if (mine !== boardSeq.current) return
      if (!result.ok && result.status === 401) {
        onExpired()
        return
      }

      if (result.ok) setBoard({ game: scope, value: result.value })
      setStale(!result.ok)
    } catch {
      if (mine === boardSeq.current) setStale(true)
    }
  }, [scope, onExpired])

  useEffect(() => {
    void loadWatch()
    const timer = window.setInterval(() => {
      if (!document.hidden) void loadWatch()
    }, POLL_MS)
    return () => window.clearInterval(timer)
  }, [loadWatch])

  useEffect(() => {
    if (scope === 'all') return undefined
    void loadBoard()
    const timer = window.setInterval(() => {
      if (!document.hidden) void loadBoard()
    }, POLL_MS)
    return () => window.clearInterval(timer)
  }, [loadBoard, scope])

  const onOrder = useCallback((player: api.SlotLivePlayer) => {
    setScope(player.gameId)
    setPrefill({ gameId: player.gameId, username: player.username, nonce: Date.now() })
  }, [])
  const onPrefilled = useCallback(() => setPrefill(null), [])

  const write = async (done: Promise<api.Result<null>>, ok: string): Promise<void> => {
    setBusy(true)
    try {
      const result = await done
      if (!result.ok && result.status === 401) {
        onExpired()
        return
      }

      if (result.ok) toast('ok', ok)
      else toast('err', words(result.error))
      await loadBoard()
    } catch {
      toast('err', 'Không gửi được, kiểm tra kết nối rồi thử lại.')
    } finally {
      setBusy(false)
    }
  }

  const shown = watch?.key === watchKey ? watch.value : null
  const tiles = watch?.value ?? null
  const controlled = game && board?.game === game.id ? board.value : null

  return (
    <div className={`ms ${game ? game.key : 'all'}`}>
      <div className="page-head">
        <div>
          <h1 className="page-title">Mini Slot</h1>
          <p className="page-sub">Ai đang chơi, nhà cái lãi lỗ ra sao, và chỉnh cầu từng game. Ngày theo giờ Việt Nam; số liệu chỉ tính người chơi, không tính bot.</p>
        </div>
        <span className={`ms-live${stale ? ' stale' : ''}`}>{stale ? 'Mất kết nối — đang thử lại' : 'Trực tiếp'}</span>
      </div>

      <ScopeTabs scope={scope} watch={tiles} onPick={setScope} />

      <div className={`ms-watch${shown ? '' : ' ms-loading'}`}>
        <WatchView
          watch={shown ?? tiles}
          scope={scope}
          onPick={setScope}
          period={period}
          onPeriod={setPeriod}
          draft={draft}
          onDraft={setDraft}
          onCustom={() => {
            if (draft.from && draft.to && draft.from <= draft.to) {
              setCustom({ ...draft })
              setPeriod('custom')
            } else {
              toast('info', 'Chọn ngày bắt đầu trước ngày kết thúc.')
            }
          }}
          onOrder={onOrder}
          control={
            game ? (
              <ControlView
                key={game.id}
                game={game}
                board={controlled}
                playing={(tiles?.live.players ?? []).filter((p) => p.gameId === game.id)}
                prefill={prefill}
                onPrefilled={onPrefilled}
                busy={busy}
                write={write}
                toast={toast}
              />
            ) : null
          }
        />
      </div>

      <Cc30SlotPanel onExpired={onExpired} />

      <div className="toasts">
        {toasts.map((t) => (
          <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>
            {t.text}
          </div>
        ))}
      </div>
    </div>
  )
}
