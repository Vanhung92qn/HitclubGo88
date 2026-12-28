import type { ReactNode } from 'react'
import GameResultPage from './GameResult'
import TaiXiuMd5Page from './TaiXiuMd5'
import BauCuaPage from './BauCua'
import XocDiaPage from './XocDia'
import RongHoKtekPage from './RongHoKtek'
import TrenDuoiPage from './TrenDuoi'
import CardOverviewPage from './CardOverview'
import CardTablesPage from './CardTables'
import CardRoundsPage from './CardRounds'
import CardStatsPage from './CardStats'
import CardPlayersPage from './CardPlayers'
import CardOperationsPage from './CardOperations'
import CardBotsPage from './CardBots'
import CardDealPage from './CardDeal'
import SlotOverviewPage from './SlotOverview'
import SlotLivePage from './SlotLive'
import SlotHistoryPage from './SlotHistory'
import type { SlotJump } from './SlotHistory'
import SlotStatsPage from './SlotStats'
import SlotPlayersPage from './SlotPlayers'
import SlotJackpotsPage from './SlotJackpots'
import SlotOpsPage from './SlotOps'
import MiniSlotPage from './MiniSlot'
import BanCaOverviewPage from './BanCaOverview'
import BanCaDesksPage from './BanCaDesks'
import BanCaSessionsPage from './BanCaSessions'
import BanCaStatsPage from './BanCaStats'
import BanCaPlayersPage from './BanCaPlayers'
import BanCaPage from './BanCa'
import SicboPage from './Sicbo'
import XiDachPage from './XiDach'
import BaccaratPage from './Baccarat'
import KenoTwentyOfEightyPage from './KenoTwentyOfEighty'
import NumberGamePage from './NumberGame'
import BatMonPage from './BatMon'
import HacHongPage from './HacHong'
import LiveJackpotPage from './LiveJackpot'
import TamHoaPage from './TamHoa'
import DaoVangPage from './DaoVang'
import LongTuPage from './LongTu'
import RussianRoulettePage from './RussianRoulette'
import AviatorClassicPage from './AviatorClassic'
import LoDeClassicPage from './LoDeClassic'
import LoDeMd5Page from './LoDeMd5'
import PlinkoPage from './Plinko'
import Cc30SlotPage from './Cc30SlotPage'
import { CC30_SLOT_IDS, cc30SlotName } from './cc30Slots'

/* ---------------------------------------------------------------------------
   The games' pages of the admin panel, block by block (docs/KE-HOACH-TAI-CAU-TRUC.md §2.3 item 6, step B3): each game block says its
   pages, where each shows in the menu, and how the shell draws it. The shell (App.tsx) keeps its own pages — players, money, giftcodes,
   news and mail, banners, bots, maintenance, the server… — and takes the games' from here: "Chỉnh cầu" lists the blocks' control items
   in the blocks' order, and a block's section (Game bài, Slot, Bắn Cá) sits in the menu between "Quản lý" and "Hệ thống". The
   blocks are named as the admin host's blocks (Platform.Admin, IAdminModule). Auto-lose stays on its own page, AutoLose.tsx.
   --------------------------------------------------------------------------- */

/** What the shell gives a game's page. */
export interface PageContext {
  /** The session is gone: the shell shows the login. */
  onExpired: () => void
  /** Opens another view. */
  go: (view: string) => void
  /** What a page left for another page of its block (the Slot pages' jump into the history), kept by the shell while signed in. */
  carried: Readonly<Record<string, unknown>>
  carry: (key: string, value: unknown) => void
}

export interface GamePage {
  view: string
  /**
   * Its item under "Chỉnh cầu": the game's set-result / auto-lose / jackpot controls. portalGame: a game only some portals serve
   * (docs/cong/README.md §6) — its item shows only where /api/admin/portal-games names it.
   */
  control?: { label: string; icon: string; portalGame?: number }
  /** Its item in a section of the menu of the block's own. */
  section?: { group: string; label: string; icon: string }
  render: (page: PageContext) => ReactNode
}

export interface GameBlock {
  name: string
  pages: readonly GamePage[]
}

// Where a Slot page sends the history: a player, a game, a play to open.
const SLOT_JUMP = 'slotJump'

function slotJumpOf(page: PageContext): SlotJump | null {
  return (page.carried[SLOT_JUMP] as SlotJump | undefined) ?? null
}

function jumpToSlotHistory(page: PageContext): (jump: SlotJump) => void {
  return (jump) => {
    page.carry(SLOT_JUMP, jump)
    page.go('slothistory')
  }
}

export const GAME_BLOCKS: readonly GameBlock[] = [
  {
    name: 'TaiXiu',
    pages: [
      { view: 'result', control: { label: 'Tài Xỉu', icon: 'dice' }, render: (page) => <GameResultPage onExpired={page.onExpired} /> },
      {
        view: 'taixiumd5',
        control: { label: 'Tài Xỉu MD5', icon: 'dice', portalGame: 2100 },
        render: (page) => <TaiXiuMd5Page onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'BauCua',
    pages: [{ view: 'baucua', control: { label: 'Bầu Cua', icon: 'bug' }, render: (page) => <BauCuaPage onExpired={page.onExpired} /> }],
  },
  {
    name: 'XocDia',
    pages: [{ view: 'xocdia', control: { label: 'Xóc Đĩa', icon: 'disc' }, render: (page) => <XocDiaPage onExpired={page.onExpired} /> }],
  },
  {
    name: 'RongHo',
    pages: [
      // The gen-B portals' version, ktek_rng_3919 (docs/cong/go88/HOP-DONG-RONG-HO-3919.md), nineteen gates: only where
      // their hosts serve it. The Dual version (507) went with cleanup 2E; Live's Rong Ho (320) has no board of its own.
      {
        view: 'rongho2507',
        control: { label: 'Rồng Hổ (Hitclub/Go88)', icon: 'target', portalGame: 2507 },
        render: (page) => <RongHoKtekPage onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'TrenDuoi',
    pages: [
      { view: 'trenduoi', control: { label: 'Trên Dưới', icon: 'target' }, render: (page) => <TrenDuoiPage onExpired={page.onExpired} /> },
    ],
  },
  // The card games' own section (docs/THIET-KE-ADMIN-GAME-BAI.md): everything about the tables in one place.
  {
    name: 'CardTables',
    pages: [
      { view: 'cardoverview', section: { group: 'Game bài', label: 'Tổng quan', icon: 'grid' }, render: (page) => <CardOverviewPage onExpired={page.onExpired} /> },
      { view: 'cardtables', section: { group: 'Game bài', label: 'Bàn & ván dở', icon: 'play' }, render: (page) => <CardTablesPage onExpired={page.onExpired} /> },
      { view: 'cardrounds', section: { group: 'Game bài', label: 'Lịch sử ván', icon: 'search' }, render: (page) => <CardRoundsPage onExpired={page.onExpired} /> },
      { view: 'cardstats', section: { group: 'Game bài', label: 'Thống kê', icon: 'chart' }, render: (page) => <CardStatsPage onExpired={page.onExpired} /> },
      { view: 'cardplayers', section: { group: 'Game bài', label: 'Người chơi', icon: 'users' }, render: (page) => <CardPlayersPage onExpired={page.onExpired} /> },
      { view: 'cardops', section: { group: 'Game bài', label: 'Vận hành', icon: 'cog' }, render: (page) => <CardOperationsPage onExpired={page.onExpired} /> },
      { view: 'cardbots', section: { group: 'Game bài', label: 'Bot game bài', icon: 'bot' }, render: (page) => <CardBotsPage onExpired={page.onExpired} /> },
      { view: 'carddeal', section: { group: 'Game bài', label: 'Can thiệp game bài', icon: 'trophy' }, render: (page) => <CardDealPage onExpired={page.onExpired} /> },
    ],
  },
  // The slots' own section (docs/THIET-KE-ADMIN-SLOT.md): the slot games' day, plays, statistics, players, jackpots and levers.
  {
    name: 'Slots',
    pages: [
      { view: 'slotoverview', section: { group: 'Slot', label: 'Tổng quan', icon: 'grid' }, render: (page) => <SlotOverviewPage onExpired={page.onExpired} /> },
      {
        view: 'slotlive',
        section: { group: 'Slot', label: 'Đang chơi', icon: 'play' },
        render: (page) => <SlotLivePage onExpired={page.onExpired} onJump={jumpToSlotHistory(page)} />,
      },
      {
        view: 'slothistory',
        section: { group: 'Slot', label: 'Lịch sử lượt / phiên', icon: 'search' },
        render: (page) => <SlotHistoryPage key={JSON.stringify(slotJumpOf(page))} onExpired={page.onExpired} jump={slotJumpOf(page)} />,
      },
      { view: 'slotstats', section: { group: 'Slot', label: 'Thống kê', icon: 'chart' }, render: (page) => <SlotStatsPage onExpired={page.onExpired} /> },
      {
        view: 'slotplayers',
        section: { group: 'Slot', label: 'Người chơi', icon: 'users' },
        render: (page) => <SlotPlayersPage onExpired={page.onExpired} onJump={jumpToSlotHistory(page)} />,
      },
      { view: 'slotjackpots', section: { group: 'Slot', label: 'Hũ', icon: 'trophy' }, render: (page) => <SlotJackpotsPage onExpired={page.onExpired} /> },
      { view: 'slotops', section: { group: 'Slot', label: 'Vận hành', icon: 'cog' }, render: (page) => <SlotOpsPage onExpired={page.onExpired} /> },
      { view: 'minislot', section: { group: 'Slot', label: 'Chỉnh cầu & cài đặt', icon: 'trophy' }, render: (page) => <MiniSlotPage onExpired={page.onExpired} /> },
    ],
  },
  // Bắn Cá's own section (docs/THIET-KE-BAN-CA.md §11.2): its day, desks, sessions, statistics, players, and its jackpots and levers —
  // the same page "Chỉnh cầu → Bắn Cá" opens.
  {
    name: 'BanCa',
    pages: [
      { view: 'bancaoverview', section: { group: 'Bắn Cá', label: 'Tổng quan', icon: 'grid' }, render: (page) => <BanCaOverviewPage onExpired={page.onExpired} /> },
      { view: 'bancadesks', section: { group: 'Bắn Cá', label: 'Bàn đang chơi', icon: 'play' }, render: (page) => <BanCaDesksPage onExpired={page.onExpired} /> },
      { view: 'bancasessions', section: { group: 'Bắn Cá', label: 'Lịch sử phiên', icon: 'search' }, render: (page) => <BanCaSessionsPage onExpired={page.onExpired} /> },
      { view: 'bancastats', section: { group: 'Bắn Cá', label: 'Thống kê', icon: 'chart' }, render: (page) => <BanCaStatsPage onExpired={page.onExpired} /> },
      { view: 'bancaplayers', section: { group: 'Bắn Cá', label: 'Người chơi', icon: 'users' }, render: (page) => <BanCaPlayersPage onExpired={page.onExpired} /> },
      {
        view: 'banca',
        control: { label: 'Bắn Cá', icon: 'target' },
        section: { group: 'Bắn Cá', label: 'Hũ & cài đặt', icon: 'trophy' },
        render: (page) => <BanCaPage onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'Sicbo',
    pages: [
      { view: 'sicbo', control: { label: 'Sicbo', icon: 'cube' }, render: (page) => <SicboPage key={407} gameId={407} onExpired={page.onExpired} /> },
      // The gen-B portals' version, ktrng_3998 (docs/cong/go88/HOP-DONG-SICBO-DRAGON.md): only where their hosts serve it.
      {
        view: 'sicbo2407',
        control: { label: 'Sicbo Dragon (Hitclub/Go88)', icon: 'cube', portalGame: 2407 },
        render: (page) => <SicboPage key={2407} gameId={2407} onExpired={page.onExpired} />,
      },
      // The gen-B portals' other version, ktrng_3932 (docs/cong/go88/HOP-DONG-SICBO-SUPER.md): only where their hosts serve it.
      {
        view: 'sicbo3407',
        control: { label: 'Sicbo Super (Hitclub/Go88)', icon: 'cube', portalGame: 3407 },
        render: (page) => <SicboPage key={3407} gameId={3407} onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'XiDach',
    pages: [
      // The gen-B portals' version (AutoDrawTo21, docs/cong/go88/HOP-DONG-XI-DACH.md): only where their hosts serve it.
      {
        view: 'xidach2422',
        control: { label: 'Xì Dách (Hitclub/Go88)', icon: 'cube', portalGame: 2422 },
        render: (page) => <XiDachPage key={2422} gameId={2422} onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'Baccarat',
    pages: [
      { view: 'baccarat', control: { label: 'Baccarat Kim Tài', icon: 'cube' }, render: (page) => <BaccaratPage key={420} gameId={420} onExpired={page.onExpired} /> },
      // The gen-B portals' version, ktrng_3997 (docs/cong/go88/HOP-DONG-BACCARAT-3997.md): only where their hosts serve it.
      {
        view: 'baccarat2420',
        control: { label: 'Baccarat (Hitclub/Go88)', icon: 'cube', portalGame: 2420 },
        render: (page) => <BaccaratPage key={2420} gameId={2420} onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'Keno',
    pages: [
      {
        view: 'keno2415',
        control: { label: 'Keno 2415', icon: 'target', portalGame: 2415 },
        render: (page) => <KenoTwentyOfEightyPage onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'NumberGame',
    pages: [
      // The gen-B portals' three balls of 75 over six tables (docs/cong/go88/HOP-DONG-NUMBER-GAME.md): only where their hosts serve it.
      {
        view: 'numbergame609',
        control: { label: 'Number Game 609', icon: 'target', portalGame: 609 },
        render: (page) => <NumberGamePage onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'BatMon',
    pages: [
      // The gen-B portals' eight gates on four wheels (docs/cong/go88/HOP-DONG-BAT-MON.md): only where their hosts serve it.
      {
        view: 'batmon',
        control: { label: 'Bát Môn (Hitclub/Go88)', icon: 'target', portalGame: 601 },
        render: (page) => <BatMonPage onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'HacHong',
    pages: [
      // The gen-B portals' three cards on nine entries (docs/cong/go88/HOP-DONG-HAC-HONG.md): only where their hosts serve it.
      {
        view: 'hachong',
        control: { label: 'Hắc Hồng (Hitclub/Go88)', icon: 'panel', portalGame: 610 },
        render: (page) => <HacHongPage onExpired={page.onExpired} />,
      },
    ],
  },
  // The two gen-B live tables' own jackpots (docs/THIET-KE-HU.md §13.10): the result is the dealer's, the pop alone is asked here.
  {
    name: 'LiveJackpot',
    pages: [
      {
        view: 'livejackpot2305',
        control: { label: 'Hũ Tài Xỉu Live', icon: 'dice' },
        render: (page) => <LiveJackpotPage key={2305} gid={2305} onExpired={page.onExpired} />,
      },
      {
        view: 'livejackpot2306',
        control: { label: 'Hũ Xóc Đĩa Live', icon: 'disc' },
        render: (page) => <LiveJackpotPage key={2306} gid={2306} onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'TamHoa',
    pages: [
      // The gen-B portals' one wheel of three gates (docs/cong/go88/HOP-DONG-TAM-HOA.md): only where their hosts serve it.
      {
        view: 'tamhoa',
        control: { label: 'Tam Hoa (Hitclub/Go88)', icon: 'target', portalGame: 602 },
        render: (page) => <TamHoaPage onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'DaoVang',
    pages: [
      // The gen-B portals' board of twenty rocks (docs/cong/go88/HOP-DONG-DAO-VANG.md): only where their hosts serve it.
      {
        view: 'daovang',
        control: { label: 'Đào Vàng (Hitclub/Go88)', icon: 'coins', portalGame: 607 },
        render: (page) => <DaoVangPage onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'LongTu',
    pages: [
      // The gen-B portals' two sides of four cards (docs/cong/go88/HOP-DONG-LONG-TU.md): only where their hosts serve it. Its lever can
      // miss — only the last card of each side may be swapped — so the page is the one that says so.
      {
        view: 'longtu',
        control: { label: 'Long Tu (Hitclub/Go88)', icon: 'cube', portalGame: 612 },
        render: (page) => <LongTuPage onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'RussianRoulette',
    pages: [
      // The gen-B portals' six-chamber cylinder (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md): only where their hosts serve it.
      {
        view: 'russianroulette',
        control: { label: 'Cò Quay Nga (Hitclub/Go88)', icon: 'target', portalGame: 611 },
        render: (page) => <RussianRoulettePage onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'Aviator',
    pages: [
      // Classic (2506), the Hitclub and Go88 clients' own: its engine runs on every host, as 2012's and 2009's.
      {
        view: 'aviatorclassic',
        control: { label: 'Aviator (Hitclub/Go88)', icon: 'bolt' },
        render: (page) => <AviatorClassicPage onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'Plinko',
    pages: [
      // The gen-B portals' bins, wheel and mini game (docs/cong/go88/HOP-DONG-PLINKO.md): only where their hosts serve it.
      {
        view: 'plinko',
        control: { label: 'Plinko (Hitclub/Go88)', icon: 'target', portalGame: 608 },
        render: (page) => <PlinkoPage onExpired={page.onExpired} />,
      },
    ],
  },
  {
    name: 'LoDe',
    pages: [
      { view: 'lode', control: { label: 'Lô Đề', icon: 'chart' }, render: (page) => <LoDeClassicPage onExpired={page.onExpired} /> },
      {
        view: 'lodemd5',
        control: { label: 'Lô Đề Siêu Tốc MD5', icon: 'chart', portalGame: 2303 },
        render: (page) => <LoDeMd5Page onExpired={page.onExpired} />,
      },
    ],
  },
  // The cc30 slot family (Ktek), one page a version, all drawn by the same component from its gid alone: a version joins the panel
  // with its one entry in cc30Slots.ts and nothing here (docs/cong/go88/THEM-SLOT-KTEK.md §6). Only the portals whose hosts serve
  // a version see its item, as the gen-B games' do.
  {
    name: 'Cc30Slots',
    pages: CC30_SLOT_IDS.map((gid) => ({
      view: `cc30slot${gid}`,
      control: { label: cc30SlotName(gid), icon: 'trophy', portalGame: gid },
      render: (page: PageContext) => <Cc30SlotPage key={gid} gid={gid} onExpired={page.onExpired} />,
    })),
  },
]
