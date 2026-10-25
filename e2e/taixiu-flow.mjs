#!/usr/bin/env node
// P5 acceptance harness for Tài Xỉu (docs/THIET-KE-P5.md §7: V1, V12, V14): a real browser drives the real web client
// against BASE_URL with the WebSocket codec CODEC. The client is driven through its own components (cc.js.getClassByName on
// the registered class names), never by screen coordinates. Contract: docs/HOP-DONG-TAI-XIU.md.
//
// Three scenarios (SCENARIO):
//   rounds   two players, each on a device of its own, sign up, open Tài Xỉu and play two rounds on opposite sides with
//            unequal stakes — each balanced, one side refunded in part; then the session detail (1007), the bet history
//            (1009), the chat (1011) and the daily ranking, as the player opens them.
//   flows    the flows the first never walks (taixiu-scenarios.mjs): a window opened mid-shake, a tab hidden and shown,
//            refused bets, a second bet on a side, the statistics arrows past their budget, the history's second page, a
//            fresh page told "waiting".
//   upgrade  a player logged in before the server is rolled out under it, playing after (stage.sh --upgrade-from).
//
// The verdict on a round's money is CORRECTNESS, not conservation (review P5.6, C-3): what each player must get is
// computed here from the round's bets, dice and rake alone (taixiu-rules.mjs), then compared with what the database stored
// (host hook) AND with what the client showed — the refund at the close, the dice, the winning side and the win text at
// its reveal. Numbers that merely add up — the losing side paid, another rake — fail.
//
// What a page showed, and when, is HEARD where the client makes it, not sampled (first run on staging's Chromium,
// 2026-10-10: a 50 ms timer got 18 to 24 turns in the 6 s between a close and its reveal, for a nominal 120). The harness
// wraps, from outside — no file of the client is touched — the window's own TaiXiuGameView.showResultText (the refund at
// the close, the win at the reveal: TaiXiuGameView.ts:559-570, 604-606, 673) and the setter of the lobby's balance label
// (LobbyViewController.lb_tien: every balance the player sees is written there, LobbyViewController.ts:321, 2272). Each
// call is numbered on the page as it runs: "no balance moved before this page's reveal" (V12) is an order of two
// numbers, whatever the page's frame rate.
//
// Environment:
//   BASE_URL            page to open (default https://varder4.online/)
//   CODEC               msgpack (default) | json (?useWSJson=true&useCardGameWSJson=true)
//   SCENARIO            rounds (default) | flows | upgrade
//   E2E_ALONE           true (default: staging — nobody else bets, totals and player counts are asserted outright) |
//                       false (production: real players share the rounds — only this run's own positions and the change
//                       it causes are asserted; its players are marked as test accounts, write no chat line, and must be
//                       absent from the ranking)
//   E2E_ARTIFACTS_DIR   where to write the artifacts (default ./e2e-artifacts/<UTC stamp>)
//   E2E_TRUST_SPKI      staging: the keys of the staging CA, the only ones Chromium trusts
//   MUTATION            none (default) | one of MUTATIONS below — self-test: each MUST fail first at the check it targets.
//                       A mutated run stops at its first failed check: nothing after it is evidence.
// The run creates two players (usernames in summary.json) with the sign-up grant; they keep what they won or lost.
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import fs from 'node:fs/promises';
import path from 'node:path';
import crypto from 'node:crypto';
import { frameTools } from './taixiu-frames.mjs';
import { APPROVED_RAKE_BP, TAI, XIU, formatMoneyNumber, resolveRound } from './taixiu-rules.mjs';
import { runFlows, runUpgrade } from './taixiu-scenarios.mjs';

// The browser: Playwright's Chromium. For the harness's own LOCAL self-test (taixiu-self-test.mjs) a stand-in takes its
// place — a model of the client, and a server, in this process (stub/taixiu-world.mjs). It answers for
// http://taixiu.stub.invalid/ alone: readConfig refuses the stand-in for any other address, and that address without it.
// e2e/run.sh never hands E2E_TAIXIU_STUB to the browser container: no run it starts can be the stand-in's.
const STUB = process.env.E2E_TAIXIU_STUB === '1';
const STUB_HOST = 'taixiu.stub.invalid';
const { chromium } = await import(STUB ? './stub/taixiu-world.mjs' : 'playwright');

const DEFAULT_BASE_URL = 'https://varder4.online/';
const SIGNUP_GRANT = 10_000_000;                  // Identity__SignupGrant in deploy/compose.yml
const BOOT_TIMEOUT_MS = 90_000;                   // until the lobby can open its popups
const STEP_TIMEOUT_MS = 20_000;                   // a popup to appear, a login to land
const ROUND_TIMEOUT_MS = 90_000;                  // a whole round and a little: the next one to open
const TOTALS_WITHIN_MS = 3_000;                   // 1008 every second while the totals move
const SETTLED_WITHIN_MS = 20_000;                 // from the 1004 to the balance the settlement paid, pushed or asked
// The client reveals 6 s after it hears the 1003 (TaiXiuGameView.ts:609-623: 3 + 1.75 + 1.25 s; 6.2 to 6.9 s on
// staging's Chromium): waited for from the close, with room for a page that heard its dice late (the second scenario's
// slow link, the self-test's late-1003).
const REVEAL_WITHIN_MS = 20_000;
const TOAST_WITHIN_MS = 3_000;                    // a toast shows for 2.5 s (NotiView.showMessage: 0.2 + 2 + 0.3)
// The ranking is read at most once every 60 s by each api process (MiniGameRanking.Freshness): a board read sooner
// after a settlement may predate it. "Listed" is polled for that long; "absent" can only be read after it.
const RANKING_FRESHNESS_MS = 60_000;
const RANKING_MARGIN_MS = 5_000;
const RANKING_RETRY_MS = 5_000;
const RANKING_ROWS = 10;                          // MiniGameRanking.Count: the popup's ten rows
const DETAIL_MAX_BETS = 2_000;                    // TaiXiuSessionDetailCommand.MaxBets: the newest bets a detail lists
// self-test: how late the page hears the 1003. The settlement waits for the client's reveal and a margin
// (RoundDriver.SettleDelay: the 6 s shake + RevealMargin's 3 s — 9 s after the close): a page 5 s late reveals 11 s after
// the close, 2 s after its money moved — every time. Under the paying time (15 s): the next session would cut it short.
const LATE_1003_MS = 5_000;
// TaiXiuGameView.chip_values: 1,000 · 10,000 · 50,000 · 100,000 …
const CHIP = { k1: 0, k10: 1, k50: 2, k100: 3 };
const VALUE = [1_000, 10_000, 50_000, 100_000];
const BET_TAKEN = 'Đặt cược thành công!';         // TaiXiuMessageHandler.ts:94
const CHAT_LINE = 'e2e: tài đi';
const SIDE_NAME = { [TAI]: 'tai', [XIU]: 'xiu' };
const SIDE_CODE = { tai: TAI, xiu: XIU };

const SCENARIOS = {
  rounds: 'two players, two balanced rounds, the detail, the history, the chat, the ranking',
  flows: 'the flows the first scenario never walks',
  upgrade: 'a player logged in before a rollout, playing after it',
};

// Self-test (e2e/run.sh taixiu-self-test): what each mutation breaks, and so the check that must fail first.
const MUTATIONS = {
  none: 'the real client',
  'drop-1004': 'the page never hears the money of a close (1004): no refund is shown',
  'drop-1008': 'the page never hears the live totals (1008): the other side stays at 0',
  'drop-1011': 'the page never hears a chat line (1011): the chat stays empty',
  'drop-1007': 'the page never hears a session detail (1007): its overlay stays up',
  'double-bet': 'the page sends every bet (1000) twice: twice the stake taken',
  // The money and the reveal (review P5.6, C-3).
  'reveal-hook-silent': "the harness's hook on the window's reveal records nothing: no reveal was heard",
  'gold-hook-silent': "the harness's hook on the lobby's balance label records nothing: no balance was heard",
  'late-1003': 'the page hears the dice (1003) 5 s late: its reveal comes after the settlement',
  'wrong-1003-dice': 'the page hears other dice (each face 7 − d): the other side wins on its screen',
  'bump-1004-gx': 'the page hears 1 coin more returned (GX): its win text is 1 too high',
  'bump-1004-gbb': 'the page hears 1 coin more matched (gBB): both totals are 1 too high after the close',
  'bump-1007-rf': "the page hears 1 coin more refunded on the session detail's first bet",
  'bump-1009-po': "the page hears 1 coin more paid on the bet history's first session",
  // Every net as 1 coin, not 1 coin more: a winner the board lists shows the wrong net, and one a full board outranks is
  // outranked by nobody — the check fails either way, however many winners staging's board already holds.
  'wrong-rank-total': 'the page hears every ranked net as 1 coin',
  // The host's hooks (e2e/run.sh reads the same MUTATION): what the database is said to hold.
  'hook-rake-bp': 'the hook reports another rake than the round ran under',
  'hook-escrow-missing': "the hook looks for the round's escrow under another account kind: none found",
  'hook-escrow-missing-settled': 'the same, once the round is settled: a missing escrow that reads as emptied',
  'hook-payout-off': 'the hook reports every payout 1 coin too high',
  'hook-mark-noop': 'the hook answers a marking with ok and "marked": false: nothing was marked',
  // The shared mode's ranking (review P5.6, C-10). The hook stands in for the marking — a staging worker may not have the
  // command yet, and the run must reach its ranking — and the board the page hears lists player A: never left to whether
  // an unmarked winner makes the first ten.
  'rank-lists-own': 'the ranking the page hears lists player A of the run',
  // The second scenario (review P5.6, C-9).
  'drop-1000-second': 'the page hears its first bet answer (1000) only: a second bet never adds up',
  'drop-cmd1': 'the page never hears an error (cmd 1): no refusal is shown',
  'snapshot-result-as-waiting': "player B's page is told \"waiting\" (gS 1) where a snapshot says \"result\" (gS 3)",
  'drop-1005-rejoin': "player B's page never hears a snapshot (1005) after its first two",
  'drop-1007-refused': 'the page never hears a session detail that is not ended: over the budget, no answer',
  'history-next-dead': "the bet history's next-page button does nothing",
};
// Mutations of one device only: on both, they break an earlier step of the other (its arrival), and prove nothing.
const ONLY_PLAYER_B = new Set(['snapshot-result-as-waiting', 'drop-1005-rejoin']);

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, Math.max(0, ms)));
const utcStamp = (d) => d.toISOString().replace(/[-:]/g, '').replace(/\.\d+Z$/, 'Z');
const firstLine = (e) => String(e?.message ?? e).split('\n')[0];
const digits = (text) => {
  const d = String(text ?? '').replace(/\D/g, '');
  return d === '' ? null : Number(d);
};
const sum = (numbers) => numbers.reduce((total, n) => total + n, 0);
const stakeOf = (chips) => sum(chips.map((index) => VALUE[index]));
const { cmdOf, isFalse } = frameTools();

function readConfig() {
  const baseUrl = process.env.BASE_URL || DEFAULT_BASE_URL;
  const codec = process.env.CODEC || 'msgpack';
  const mutation = process.env.MUTATION || 'none';
  const scenario = process.env.SCENARIO || 'rounds';
  const alone = process.env.E2E_ALONE || 'true';
  let url;
  try {
    url = new URL(baseUrl);
  } catch {
    return { error: `BASE_URL is not a URL: ${baseUrl}` };
  }
  if (url.username || url.password) return { error: 'BASE_URL must not carry credentials' };
  if (STUB !== (url.hostname === STUB_HOST)) {
    return { error: STUB ? `the local stub (E2E_TAIXIU_STUB=1) answers for http://${STUB_HOST}/ only, not ${url.host}` : `${STUB_HOST} is the local stub's: E2E_TAIXIU_STUB=1` };
  }
  if (!['msgpack', 'json'].includes(codec)) return { error: `CODEC must be msgpack or json, not ${codec}` };
  if (!Object.hasOwn(SCENARIOS, scenario)) return { error: `SCENARIO must be one of ${Object.keys(SCENARIOS).join(', ')}, not ${scenario}` };
  if (!['true', 'false'].includes(alone)) return { error: `E2E_ALONE must be true or false, not ${alone}` };
  if (alone === 'false' && scenario !== 'rounds') return { error: `SCENARIO ${scenario} is for a stack the run has to itself (E2E_ALONE=true)` };
  if (!Object.hasOwn(MUTATIONS, mutation)) return { error: `MUTATION must be one of ${Object.keys(MUTATIONS).join(', ')}, not ${mutation}` };
  const trustSpki = process.env.E2E_TRUST_SPKI || '';
  if (trustSpki && !/^[A-Za-z0-9+/]{43}=(,[A-Za-z0-9+/]{43}=)*$/.test(trustSpki)) {
    return { error: 'E2E_TRUST_SPKI must be base64 SHA-256 public key hashes, comma-separated' };
  }
  const page = new URL(url);
  if (codec === 'json') {
    page.searchParams.set('useWSJson', 'true');
    page.searchParams.set('useCardGameWSJson', 'true');
  }
  // [a-z0-9] only (IdentityRules), e2e + 9 digits as e2e/run.sh's hooks check: two players a run, never the same.
  const base = Number(`${Date.now()}`.slice(-9));
  const player = (n) => {
    const suffix = String((base + n) % 1_000_000_000).padStart(9, '0');
    return { username: `e2e${suffix}`, displayName: `e2ex${suffix}`, password: `Pw${crypto.randomBytes(5).toString('hex')}9` };
  };
  return {
    baseUrl: url.href,
    pageUrl: page.href,
    origin: url.origin,
    codec,
    mutation,
    scenario,
    alone: alone === 'true',
    launchArgs: trustSpki ? [`--ignore-certificate-errors-spki-list=${trustSpki}`] : [],
    miniSocket: codec === 'json' ? '/ws/minigame-json' : '/ws/minigame',
    a: player(0),
    b: player(1),
    artifactsDir: process.env.E2E_ARTIFACTS_DIR || path.join('e2e-artifacts', utcStamp(new Date())),
  };
}

// Runs in the page before any of its scripts: the client's own objects, found by their registered class names.
function pageHelpers() {
  window.__tx = {
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    components(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      if (!cls || !scene) return [];
      return scene.getComponentsInChildren(cls).filter((c) => cc.js.getClassName(c) === name && c.node && c.node.activeInHierarchy);
    },
    component(name) { return this.components(name)[0] || null; },
    digits(text) { const d = String(text ?? '').replace(/\D/g, ''); return d === '' ? null : Number(d); },
    lobby() { const c = this.cls('LobbyViewController'); return c ? c.instance : null; },
    noti() { const c = this.cls('NotiView'); return c && (c.instance || (c.getInstance && c.getInstance())); },
    // The last toast's words — they stay in the label once it has faded.
    toast() { const n = this.noti(); return n && n.message ? n.message.string : null; },
    // The toast on screen now (NotiView.showMessage raises bg_transform, and lowers it once faded); null without one.
    toastShown() { const n = this.noti(); return n && n.message && n.bg_transform && n.bg_transform.node.active ? n.message.string : null; },
    overlayShown() { const c = this.cls('LoadingView'); const v = c && c.getInstance && c.getInstance(); return Boolean(v && v.black_screen && v.black_screen.active); },
    view() { const c = this.cls('TaiXiuGameView'); return c ? (c.instance || (c.getInstance && c.getInstance())) : null; },
    miniGames() { const c = this.cls('MiniGameNodeController'); return c ? (c.instance || (c.getInstance && c.getInstance())) : null; },
    // Its own button, as the minigame panel's icon calls it (MiniGameNodeController.ts:448-450).
    open() { const m = this.miniGames(); m.btn_game_tai_xiu.node.emit('click', m.btn_game_tai_xiu); },
    lobbyState() {
      const lobby = this.lobby();
      return {
        ready: Boolean(lobby),
        loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active),
        name: lobby && lobby.lb_name ? lobby.lb_name.string : null,
        gold: lobby && lobby.lb_tien ? this.digits(lobby.lb_tien.string) : null,
      };
    },
    // The window's result text as the client left it (TaiXiuGameView.showResultText): its node on or off, the opacity
    // the client fades it with, its words. In the prefab the node is ON, at opacity 0, with no words — and a call with
    // nothing to show touches none of the three: "nothing shown" is never "the node is off" (staging, 2026-10-10).
    resultText(v) {
      const node = v && v.result_node;
      if (!node) return null;
      const fade = typeof node.getComponent === 'function' ? node.getComponent(window.cc && cc.UIOpacity ? cc.UIOpacity : 'cc.UIOpacity') : null;
      return { active: node.active === true, opacity: fade ? fade.opacity : null, text: v.refundMoney ? v.refundMoney.string : null };
    },
    // Words a player can read: the node on, not faded out (the client's "gone" is opacity 1), and not empty.
    resultShows(r) { return Boolean(r && r.active && (r.opacity === null || r.opacity > 1) && typeof r.text === 'string' && r.text !== ''); },
    state() {
      const v = this.view();
      if (!v) return null;
      const own = (label) => (label && label.node.parent && label.node.parent.active ? this.digits(label.string) : 0);
      const die = (sprite) => (sprite.spriteFrame ? this.digits(sprite.spriteFrame.name) : null);
      const lit = Boolean(v.tai_on && v.tai_on.active) === Boolean(v.xiu_on && v.xiu_on.active)
        ? (v.tai_on && v.tai_on.active ? 'both' : null)
        : (v.tai_on.active ? 'tai' : 'xiu');
      return {
        shown: Boolean(v.node && v.node.activeInHierarchy),
        // The window itself: the view's node is always on — it hears every frame, open or not — its root only while open
        // (CommonPopup.IsShowing, what the client asks itself: MiniGameNodeController.ts:943-950).
        opened: Boolean(typeof v.IsShowing === 'function' && v.IsShowing()),
        sid: v._sessionID ? Number(v._sessionID) : null,
        session: v.lblSession ? v.lblSession.string : null,
        playing: v._playing === true,
        tai: this.digits(v.currentTaiMoney.string),
        xiu: this.digits(v.currentXiuMoney.string),
        taiPlayers: this.digits(v.taiPlayersCount.string),
        xiuPlayers: this.digits(v.xiuPlayersCount.string),
        ownTai: own(v.txt_bet_tai_current_amount),
        ownXiu: own(v.txt_bet_xiu_current_amount),
        shownResult: this.resultShows(this.resultText(v)) ? v.refundMoney.string : null,
        resultText: this.resultText(v),
        winAmount: v.win_amount ?? null,
        results: Array.isArray(v._results) ? v._results.length : null,
        // The reveal (TaiXiuGameView.showResult): the three dice by their frames (xx1 … xx6), then the winning side lit.
        dice: v.dice1.node.active && v.dice2.node.active && v.dice3.node.active ? [die(v.dice1), die(v.dice2), die(v.dice3)] : null,
        sideLit: lit,
        rolling: Boolean(v.dice_rolling_anim && v.dice_rolling_anim.node.active),
        // "37" while betting counts down, null once the dice roll; the seconds to the next session after the reveal.
        countdown: v.remainTimeToBetting && v.remainTimeToBetting.enabled ? v.remainTimeToBetting.string : null,
        nextIn: v.remainTimeToStartNew && v.remainTimeToStartNew.node.active ? v.remainTimeToStartNew.string : null,
        // "Nặn": the reveal waits for the player to drag the bowl (TaiXiuGameView.ts:622) — never on in a run.
        squeeze: Boolean(v.btn_nan && v.btn_nan.isChecked),
      };
    },
    // The player's own presses: the side, the chips, then ĐẶT CƯỢC (TaiXiuGameView.ts:276-358).
    bet(side, chips) {
      const v = this.view();
      const sideButton = side === 'tai' ? v.btn_bet_tai : v.btn_bet_xiu;
      sideButton.node.emit('click', sideButton);
      for (const index of chips) v.btn_chips[index].node.emit('click', v.btn_chips[index]);
      v.btn_bet_ok.node.emit('click', v.btn_bet_ok);
    },
    press(button) { const v = this.view(); v[button].node.emit('click', v[button]); },
    // A popup's own close button (CommonPopup.init: btn_close hides it).
    close(name) {
      const popup = this.component(name);
      if (!popup) return false;
      if (popup.btn_close) popup.btn_close.node.emit('click', popup.btn_close);
      else popup.hide();
      return true;
    },
    // A line the window's chat shows, under its writer's name (ChatItemView.show: "name: message").
    chatShows(line, name) {
      const chat = this.view() && this.view().taiXiuChatView;
      return Boolean(chat && chat.loaded_chat_items.some((item) => item.txt_name && item.txt_name.string === name
        && item.txt_message && item.txt_message.string === name + ': ' + line));
    },
    // The session detail as the popup holds and shows it (TaiXiuSessionAnalyticsView.showSessionAnalytics).
    detail() {
      const v = this.component('TaiXiuSessionAnalyticsView');
      if (!v) return null;
      const rows = (list) => list.map((r) => ({ name: r.displayName, bet: r.bet, refund: r.refund }));
      const shown = (views) => views.map((item) => (item.txt_phien_username.node.active
        ? { name: item.txt_phien_username.string, bet: item.txt_phien_datcuoc.string, refund: item.txt_phien_tralai ? item.txt_phien_tralai.string : null }
        : null));
      const die = (sprite) => v.sprFrame_dices.indexOf(sprite.spriteFrame) + 1;
      return {
        sid: v._sessionID === '' ? null : Number(v._sessionID),
        session: v.txt_session.string,
        sum: v.txt_sum.string,
        dice: [die(v.spr_d1), die(v.spr_d2), die(v.spr_d3)],
        lit: v.tai_blink_cmp.node.active === v.xiu_blink_cmp.node.active ? null : (v.tai_blink_cmp.node.active ? 'tai' : 'xiu'),
        tai: rows(v._thongKeTai),
        xiu: rows(v._thongKeXiu),
        taiShown: shown(v.tai_item_views),
        xiuShown: shown(v.xiu_item_views),
        arrows: v.btn_prev_session.interactable && v.btn_next_session.interactable,
      };
    },
    // The bet history as the popup holds and shows it (TaiXiuBetHistoryView.fetchHistory, showBetHistory).
    history() {
      const v = this.component('TaiXiuBetHistoryView');
      if (!v) return null;
      return {
        page: v.currentPage,
        pageLabel: v.lbl_page.string,
        bets: v._bets.map((x) => ({ sid: Number(String(x.sessionID).replace(/\D/g, '')), eid: x.eid, dice: [x.d1, x.d2, x.d3], bet: x.bet, refunded: x.refunded, received: x.received })),
        // A row shows when its labels are on (TaiXiuBetHistoryItemView.show / hide): its session title, "#sid".
        titles: v.item_views.map((item) => (item.txt_phien_title.node.active ? item.txt_phien_title.string : null)),
      };
    },
    // The ranking: marked before a press, so that the rows read after it are the answer's (fetchRank makes a new list).
    rankMark() { const v = this.component('TaiXiuBetRankView'); if (v) v._rank.__txSeen = true; },
    rank() {
      const v = this.component('TaiXiuBetRankView');
      return v ? { fresh: v._rank.__txSeen !== true, rows: v._rank.map((r) => ({ name: r.displayName, amount: r.amount })) } : null;
    },
    // ---- what the page showed, HEARD where the client makes it (review P5.6, C-3; staging 2026-10-10) --------------------
    // Three of the client's own code paths are wrapped, from outside, and every call through one is numbered as it runs
    // (seq: one thread, so the numbers are the order things happened in, whatever the frame rate):
    //   gold     a write of the lobby's balance label that changed its number (LobbyViewController.lb_tien.string: the
    //            answer to cmd 310, pushed or asked, and the login's loadUserInfo both write it — LVC:321, 2272)
    //   closes   showResultText called from updateResultMoney — the 1004 of a close, with the refund (TXGV:673)
    //   reveals  showResultText called from anywhere else — the reveal, with the win (TXGV:604-606), the dice and the
    //            side lit read in the same call
    //   dice     showResult — a 1003, or a snapshot that says "result" (animated: false)
    // roundMark() draws the line a round's events are counted from; roundRead() hands over those after it.
    hooks: { seq: 0, mark: 0, goldAtMark: null, squeezeAtMark: null, goldWrites: 0, inClose: 0, gold: [], closes: [], reveals: [], dice: [] },
    stamp(event) {
      this.hooks.seq += 1;
      return { seq: this.hooks.seq, at: Math.round(performance.now()), wall: Date.now(), ...event };
    },
    // The lobby's balance label: its `string` is an accessor of cc.Label; the label's own takes its place and calls it.
    // true once on; else what is in the way, in words.
    hookGold() {
      const lobby = this.lobby();
      const label = lobby && lobby.lb_tien;
      if (!label) return 'the lobby has no balance label yet (LobbyViewController.lb_tien)';
      if (label.__txHeard === true) return true;
      let owner = label;
      let accessor;
      while (owner && !(accessor = Object.getOwnPropertyDescriptor(owner, 'string'))) owner = Object.getPrototypeOf(owner);
      if (!accessor || typeof accessor.get !== 'function' || typeof accessor.set !== 'function') return 'lb_tien.string is not an accessor (cc.Label)';
      const tx = this;
      Object.defineProperty(label, 'string', {
        configurable: true,
        enumerable: accessor.enumerable === true,
        get() { return accessor.get.call(this); },
        set(value) {
          const before = accessor.get.call(this);
          accessor.set.call(this, value);
          tx.goldWritten(before, accessor.get.call(this));
        },
      });
      label.__txHeard = true;
      return true;
    },
    goldWritten(before, after) {
      if (window.__txMutation === 'gold-hook-silent') return;
      const h = this.hooks;
      h.goldWrites += 1;
      const from = this.digits(before);
      const to = this.digits(after);
      if (from !== to && h.gold.length < 256) h.gold.push(this.stamp({ from, to }));
    },
    // The window's class: its three methods on the prototype, so every instance — the one there, one made later — runs
    // through them. true once on; else what is in the way.
    hookView() {
      const cls = this.cls('TaiXiuGameView');
      if (!cls || !cls.prototype) return 'no TaiXiuGameView class yet';
      const proto = cls.prototype;
      if (Object.prototype.hasOwnProperty.call(proto, '__txHeard')) return true;
      for (const name of ['showResultText', 'updateResultMoney', 'showResult']) {
        if (typeof proto[name] !== 'function') return `TaiXiuGameView.${name} is not a method`;
      }
      const tx = this;
      const h = this.hooks;
      const client = { showResultText: proto.showResultText, updateResultMoney: proto.updateResultMoney, showResult: proto.showResult };
      proto.showResultText = function showResultText(amount) {
        const before = tx.resultText(this);
        const answer = client.showResultText.apply(this, arguments);
        tx.resultTextCalled(this, amount, before);
        return answer;
      };
      proto.updateResultMoney = function updateResultMoney() {
        h.inClose += 1;
        try {
          return client.updateResultMoney.apply(this, arguments);
        } finally {
          h.inClose -= 1;
        }
      };
      proto.showResult = function showResult(d1, d2, d3, animate) {
        if (h.dice.length < 256) h.dice.push(tx.stamp({ sid: Number(this._sessionID) || null, dice: [d1, d2, d3], animated: animate === true }));
        return client.showResult.apply(this, arguments);
      };
      proto.__txHeard = true;
      return true;
    },
    resultTextCalled(view, amount, before) {
      const h = this.hooks;
      const event = { sid: Number(view._sessionID) || null, amount: typeof amount === 'number' ? amount : null, before, after: this.resultText(view) };
      if (h.inClose > 0) {
        if (h.closes.length < 256) h.closes.push(this.stamp(event));
        return;
      }
      if (window.__txMutation === 'reveal-hook-silent') return;
      // The reveal: the dice were set and the winning side lit just before this call (TXGV:575-603).
      const s = this.state();
      event.shown = s && { dice: s.dice, side: s.sideLit, rolling: s.rolling, tai: s.tai, xiu: s.xiu, ownTai: s.ownTai, ownXiu: s.ownXiu,
        squeeze: s.squeeze, opened: s.opened };
      if (h.reveals.length < 256) h.reveals.push(this.stamp(event));
    },
    // Whether both hooks are on what the page has NOW (a label or a class made anew would not be).
    heard() {
      const lobby = this.lobby();
      const cls = this.cls('TaiXiuGameView');
      return {
        goldHook: Boolean(lobby && lobby.lb_tien && lobby.lb_tien.__txHeard === true),
        viewHook: Boolean(cls && cls.prototype && Object.prototype.hasOwnProperty.call(cls.prototype, '__txHeard')),
        goldWrites: this.hooks.goldWrites,
      };
    },
    roundMark() {
      const h = this.hooks;
      const s = this.state();
      h.mark = h.seq;
      h.goldAtMark = this.lobbyState().gold;
      h.squeezeAtMark = s ? s.squeeze : null;
      return h.goldAtMark;
    },
    roundRead() {
      const h = this.hooks;
      const since = (events) => events.filter((event) => event.seq > h.mark);
      return { ...this.heard(), goldAtMark: h.goldAtMark, squeezeAtMark: h.squeezeAtMark, at: Math.round(performance.now()),
        gold: since(h.gold), closes: since(h.closes), reveals: since(h.reveals), dice: since(h.dice) };
    },
    // Everything a failed step may need to be read without a second run: the window, the lobby, the toast, the overlay,
    // the popups, what was heard since the last mark, and the link's controls where the device has them.
    probe() {
      const safely = (read) => {
        try {
          return read();
        } catch (error) {
          return { error: String(error && error.message ? error.message : error).slice(0, 200) };
        }
      };
      return {
        lobby: safely(() => this.lobbyState()),
        window: safely(() => this.state()),
        toast: safely(() => ({ last: this.toast(), onScreen: this.toastShown() })),
        overlay: safely(() => this.overlayShown()),
        heard: safely(() => {
          const r = this.roundRead();
          const last = (events) => events.slice(-3);
          return { goldHook: r.goldHook, viewHook: r.viewHook, goldWrites: r.goldWrites, goldAtMark: r.goldAtMark, at: r.at,
            goldMoves: last(r.gold), closes: last(r.closes), reveals: last(r.reveals), dice: last(r.dice) };
        }),
        detail: safely(() => { const d = this.detail(); return d && { sid: d.sid, session: d.session, arrows: d.arrows, tai: d.tai.length, xiu: d.xiu.length }; }),
        history: safely(() => { const x = this.history(); return x && { page: x.page, pageLabel: x.pageLabel, bets: x.bets.length, titles: x.titles }; }),
        ranking: safely(() => { const r = this.rank(); return r && { fresh: r.fresh, rows: r.rows.length }; }),
        link: safely(() => (window.__txNet ? { held: window.__txNet.held(), rewritten: window.__txNet.rewritten() } : null)),
        paused: safely(() => Boolean(window.cc && cc.game && typeof cc.game.isPaused === 'function' && cc.game.isPaused())),
      };
    },
  };
}

// Installed before any page script, after frameTools (window.__txFrames): what stands between a minigame socket and the
// client's handler. A self-test's mutation — frames of a cmd never reach the handler, reach it changed or late, or every
// bet is sent twice — and, where the scenario asks for them (controls), the conditions of a link: frames held back and
// handed over in order (window.__txNet.hold / release), every snapshot told with another phase (snapshotPhase).
function installPageNetwork({ mutation, controls, lateMs }) {
  window.__txMutation = mutation;
  if (mutation === 'none' && !controls) return;
  const frames = window.__txFrames;
  const dropped = { 'drop-1004': 1004, 'drop-1008': 1008, 'drop-1011': 1011, 'drop-1007': 1007, 'drop-cmd1': 1 }[mutation] ?? null;
  const bumped = { 'bump-1004-gx': [1004, 'GX'], 'bump-1004-gbb': [1004, 'gBB'], 'bump-1007-rf': [1007, 'rf'], 'bump-1009-po': [1009, 'po'] }[mutation] ?? null;
  const net = { holding: null, held: [], phase: null, rewritten: 0, betAnswers: 0, snapshots: 0 };
  if (controls) {
    // What the scenario armed for this load of the page (persist, before a reload): sessionStorage outlives the page.
    try {
      const armed = JSON.parse(sessionStorage.getItem('__txNet') || 'null');
      if (armed) {
        net.phase = armed.phase ?? null;
        net.holding = armed.hold ? new Set(armed.hold) : null;
      }
    } catch {
      // No storage on this document (about:blank): nothing armed.
    }
    window.__txNet = {
      // Frames of these cmds wait, in order, until released or dropped.
      hold(cmds) { net.holding = new Set(cmds); },
      release() {
        net.holding = null;
        const waiting = net.held.splice(0);
        for (const hand of waiting) hand();
        return waiting.length;
      },
      drop() {
        net.holding = null;
        return net.held.splice(0).length;
      },
      held() { return net.held.length; },
      // Every snapshot (1005) from now on tells this phase (gS); null: as the server told it.
      snapshotPhase(phase) { net.phase = phase; },
      rewritten() { return net.rewritten; },
      // The same for the page's next load: { hold: [cmd, …], phase } — or null, nothing.
      persist(settings) {
        if (settings === null) sessionStorage.removeItem('__txNet');
        else sessionStorage.setItem('__txNet', JSON.stringify(settings));
      },
    };
  }
  const RealWebSocket = window.WebSocket;
  const onmessage = Object.getOwnPropertyDescriptor(RealWebSocket.prototype, 'onmessage');
  function ShapedWebSocket(url, protocols) {
    const socket = protocols === undefined ? new RealWebSocket(url) : new RealWebSocket(url, protocols);
    if (!new URL(String(url), location.href).pathname.startsWith('/ws/minigame')) return socket;
    let handler = null;
    Object.defineProperty(socket, 'onmessage', {
      configurable: true,
      get() { return handler; },
      set(value) {
        handler = value;
        onmessage.set.call(socket, value && function deliver(e) {
          const cmd = frames.cmdOf(e.data);
          if (dropped !== null && cmd === dropped) return undefined;
          if (mutation === 'drop-1000-second' && cmd === 1000 && ++net.betAnswers > 1) return undefined;
          if (mutation === 'drop-1005-rejoin' && cmd === 1005 && ++net.snapshots > 2) return undefined;
          if (mutation === 'drop-1007-refused' && cmd === 1007 && frames.isFalse(e.data, 'ended')) return undefined;
          let data = e.data;
          if (bumped !== null && cmd === bumped[0]) data = frames.setInt(data, bumped[1], (n) => n + 1);
          if (mutation === 'wrong-1003-dice' && cmd === 1003) {
            for (const key of ['d1', 'd2', 'd3']) data = frames.setInt(data, key, (face) => 7 - face);
          }
          if (cmd === 1005) {
            if (mutation === 'snapshot-result-as-waiting') data = frames.setInt(data, 'gS', (phase) => (phase === 3 ? 1 : phase));
            if (net.phase !== null) {
              data = frames.setInt(data, 'gS', () => net.phase);
              if (frames.intOf(data, 'gS') === net.phase) net.rewritten += 1;
            }
          }
          const event = data === e.data ? e : new MessageEvent('message', { data });
          const hand = () => value.call(socket, event);
          if (mutation === 'late-1003' && cmd === 1003) {
            setTimeout(hand, lateMs);
            return undefined;
          }
          if (net.holding !== null && net.holding.has(cmd)) {
            net.held.push(hand);
            return undefined;
          }
          return hand();
        });
      },
    });
    if (mutation === 'double-bet') {
      socket.send = function send(data) {
        RealWebSocket.prototype.send.call(socket, data);
        if (frames.cmdOf(data) === 1000) RealWebSocket.prototype.send.call(socket, data);
      };
    }
    return socket;
  }
  ShapedWebSocket.prototype = RealWebSocket.prototype;
  for (const name of ['CONNECTING', 'OPEN', 'CLOSING', 'CLOSED']) ShapedWebSocket[name] = RealWebSocket[name];
  window.WebSocket = ShapedWebSocket;
}

// A mutated run ends at its first failed check (Recorder.step): the self-test reads that check and nothing after it.
class FirstFailure extends Error {}

class Recorder {
  constructor(cfg) {
    this.cfg = cfg;
    this.startedAt = Date.now();
    this.frames = [];
    this.sockets = [];
    this.pageIds = new Map();
    this.devices = [];
    this.foreign = [];
    this.httpErrors = [];
    this.pageErrors = [];
    this.rankings = [];
    this.steps = [];
    this.stopped = false;
    // The pages as they were when a step failed, being read (pagesAt): awaited before the browser goes.
    this.probes = [];
    this.pagesGone = false;
    // Each round's reveal and balance, per page (playRound): the margin V12 was left with — recorded, never judged.
    this.margins = [];
    // An upgrade run: [from, to] in run time, while the stack is rolled out under the page (5xx in it are the rollout's).
    this.rolloutWindow = null;
  }

  now() { return Date.now() - this.startedAt; }

  step(name, ok, detail) {
    const passed = ok === true;
    const step = { name, ok: passed, atMs: this.now(), detail: detail ?? null };
    this.steps.push(step);
    console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${detail !== undefined && detail !== null ? ` — ${typeof detail === 'string' ? detail : JSON.stringify(detail)}` : ''}`);
    if (!passed && !this.pagesGone && this.devices.length > 0) this.probes.push(this.pagesAt(step));
    if (!passed && this.cfg.mutation !== 'none' && !this.stopped) {
      this.stopped = true;
      throw new FirstFailure(name);
    }
    return passed;
  }

  // Every page of the run as it is when a step fails (pageHelpers probe: window, lobby, toast, overlay, popups, what was
  // heard, the link) — beside the step in summary.json (steps[].pages) and on a STATE line: a failure on staging costs a
  // stack and twenty minutes to see again, and the step's own detail says only what its author thought of.
  async pagesAt(step) {
    const pages = {};
    for (const device of this.devices) {
      try {
        pages[device.label] = await Promise.race([
          device.page.evaluate(() => (window.__tx ? window.__tx.probe() : { error: 'no page helpers on this document' })),
          sleep(5_000).then(() => ({ error: 'no answer from the page within 5 s' })),
        ]);
      } catch (error) {
        pages[device.label] = { error: String(error?.message ?? error).slice(0, 200) };
      }
    }
    step.pages = pages;
    console.log(`STATE at "${step.name}" — ${JSON.stringify(pages)}`);
  }

  // The frames of one page's minigame socket with this cmd, received.
  received(pageId, cmd) {
    return this.frames.filter((f) => f.page === pageId && f.path === this.cfg.miniSocket && f.direction === 'received' && f.cmd === cmd);
  }

  // The same, sent.
  sent(pageId, cmd) {
    return this.frames.filter((f) => f.page === pageId && f.path === this.cfg.miniSocket && f.direction === 'sent' && f.cmd === cmd);
  }
}

// options.mutation: this device's (none for a device a one-device mutation spares); options.controls: the link's controls.
async function attach(context, rec, options) {
  context.on('request', (request) => {
    const url = new URL(request.url());
    if (['http:', 'https:', 'ws:', 'wss:'].includes(url.protocol) && url.origin !== rec.cfg.origin
        && url.origin.replace(/^ws/, 'http') !== rec.cfg.origin) {
      rec.foreign.push({ atMs: rec.now(), url: `${url.origin}${url.pathname}` });
    }
  });
  context.on('response', (response) => {
    const url = new URL(response.url());
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), url: url.pathname, status: response.status() });
    if (url.searchParams.get('command') === 'fetch-mini-game-ranking') rec.rankings.push({ atMs: rec.now(), status: response.status() });
  });
  context.on('weberror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.error().name}: ${e.error().message}`.slice(0, 500) }));
  if (options.mutation === 'wrong-rank-total' || options.mutation === 'rank-lists-own') {
    // The ranking is a REST answer (TaiXiuBetRankView.fetchRank reads data.topAssets[0].topUsers: displayName, total):
    // changed on its way to the page.
    await context.route((url) => url.searchParams.get('command') === 'fetch-mini-game-ranking', async (route) => {
      const response = await route.fetch();
      const body = await response.json();
      const users = body?.data?.topAssets?.[0]?.topUsers;
      if (Array.isArray(users)) {
        if (options.mutation === 'wrong-rank-total') for (const user of users) user.total = 1;
        else users.unshift({ displayName: rec.cfg.a.displayName, total: 1 });
      }
      await route.fulfill({ response, json: body });
    });
  }
  await context.addInitScript(`window.__txFrames = (${frameTools.toString()})();`);
  await context.addInitScript(installPageNetwork, { mutation: options.mutation, controls: options.controls === true, lateMs: LATE_1003_MS });
  await context.addInitScript(pageHelpers);
  context.on('page', (page) => {
    const pageId = rec.pageIds.size + 1;
    rec.pageIds.set(page, pageId);
    page.on('websocket', (ws) => {
      const socketPath = new URL(ws.url()).pathname;
      const socketId = rec.sockets.length + 1;
      rec.sockets.push({ id: socketId, page: pageId, atMs: rec.now(), path: socketPath, host: new URL(ws.url()).host });
      const record = (direction) => (frame) => rec.frames.push({
        socket: socketId,
        page: pageId,
        atMs: rec.now(),
        path: socketPath,
        direction,
        binary: typeof frame.payload !== 'string',
        // A JSON LogIn carries the socket signature, a live credential: masked.
        text: typeof frame.payload === 'string' ? frame.payload.replace(/("signature":")[^"]*"/g, '$1…"').slice(0, 300) : null,
        cmd: cmdOf(frame.payload),
        // A session detail (1007) that says "not ended": the answer to a request the server will not serve — a session
        // still playing, or one over the query budget (the second scenario counts them, in either codec).
        notEnded: cmdOf(frame.payload) === 1007 && isFalse(frame.payload, 'ended'),
      });
      ws.on('framesent', record('sent'));
      ws.on('framereceived', record('received'));
    });
    page.on('dialog', (d) => d.dismiss().catch(() => {}));
  });
}

async function waitFor(page, predicate, arg, timeoutMs) {
  try {
    await page.waitForFunction(predicate, arg, { timeout: timeoutMs, polling: 100 });
    return true;
  } catch {
    return false;
  }
}

const tx = (page) => page.evaluate(() => window.__tx.state());
const lobbyOf = (page) => page.evaluate(() => window.__tx.lobbyState());
// What a page's hooks recorded since its last mark (pageHelpers roundRead).
const heardOf = (page) => page.evaluate(() => window.__tx.roundRead());

// What only the host can do for the harness — the database, out of the browser container's reach: e2e/run.sh answers
// <artifacts>/hooks/<id>.request (JSON) with <id>.done (JSON {ok, …}), both written whole.
async function hostHook(cfg, request, timeoutMs = 30_000) {
  const dir = path.join(cfg.artifactsDir, 'hooks');
  await fs.mkdir(dir, { recursive: true });
  const file = path.join(dir, `${Date.now()}-${crypto.randomBytes(3).toString('hex')}-${request.op}`);
  await fs.writeFile(`${file}.tmp`, JSON.stringify(request));
  await fs.rename(`${file}.tmp`, `${file}.request`);
  const until = Date.now() + timeoutMs;
  while (Date.now() < until) {
    try {
      return JSON.parse(await fs.readFile(`${file}.done`, 'utf8'));
    } catch {
      await sleep(100);
    }
  }
  return { ok: false, error: `no answer from the host within ${timeoutMs} ms (run the harness through e2e/run.sh)` };
}

// One player on a device of its own: boots, signs up through RegisterPopup (the client logs in at once), and — unless
// told not to (open: false) — opens Tài Xỉu. controls: the link's controls on this device (installPageNetwork).
// subscribed: false for a server that may not serve Tài Xỉu (the upgrade's old one): no snapshot is waited for.
async function arrive(browser, rec, cfg, player, label, { open = true, controls = false, subscribed = true } = {}) {
  const mutation = ONLY_PLAYER_B.has(cfg.mutation) && player !== cfg.b ? 'none' : cfg.mutation;
  const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block' });
  await attach(context, rec, { mutation, controls });
  const page = await context.newPage();
  const pageId = rec.pageIds.get(page);
  const device = { context, page, pageId, player, label, refusals: 0 };
  rec.devices.push(device);
  await page.goto(cfg.pageUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
  if (!rec.step(`${label}: lobby ready, logged out`, await waitFor(page, () => {
    const s = window.__tx && window.__tx.lobbyState();
    const popups = window.__tx && window.__tx.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_TIMEOUT_MS))) return null;
  // The balance label is heard from before the sign-up: the login writes the grant on it (hookUp says whether it is on).
  await page.evaluate(() => window.__tx.hookGold());

  await page.evaluate(() => {
    const lobby = window.__tx.lobby();
    lobby.btn_register.node.emit('click', lobby.btn_register);
  });
  if (!rec.step(`${label}: register popup opens`, await waitFor(page, () => Boolean(window.__tx.component('RegisterPopup')), null, STEP_TIMEOUT_MS))) return null;
  await page.evaluate((p) => {
    const r = window.__tx.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, player);
  // The detail carries the client's last toast: a sign-up the server refuses tells why there — an address may make 30
  // an hour, and a stack used again and again (stage.sh --suites) reaches that.
  if (!rec.step(`${label}: signed up, the lobby shows its name and the sign-up grant`, await waitFor(page, ({ name, grant }) => {
    const s = window.__tx.lobbyState();
    return s.loggedIn && s.name === name && s.gold === grant;
  }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS),
  { ...(await lobbyOf(page)), lastToast: await page.evaluate(() => window.__tx.toast()) })) return null;

  if (!cfg.alone) {
    // Production (owner's decision, 2026-10-09): the run's players are marked as test accounts — kept out of the daily
    // ranking — before they place a bet. A host that cannot mark them ("not supported") fails the run here, by name:
    // never skipped, and nothing public is left behind by a run that goes no further. The host must SAY it marked
    // ("marked": true), not only that nothing went wrong: on production the board is real winners', and a test account
    // missing from it proves little — this answer is what says the account is one.
    const marked = await hostHook(cfg, { op: 'mark-test-account', username: player.username });
    if (!rec.step(`${label}: marked as a test account by the host (mark-test-account), before any bet`,
      marked.ok === true && marked.marked === true, marked)) return null;
  }

  // The minigame socket logs in after the lobby (and subscribes Tài Xỉu then, MiniGameNodeController.ts:839).
  if (!rec.step(`${label}: the minigame panel is there`, await waitFor(page, () => Boolean(window.__tx.miniGames()), null, STEP_TIMEOUT_MS))) return null;
  // Not a reason to stop: without its hooks a round's "heard" steps fail by name, and everything else is still walked.
  await hookUp(rec, device, label);
  if (!open) {
    if (subscribed && !rec.step(`${label}: its minigame login subscribed Tài Xỉu (1005) with the window still closed`,
      (await waitForFrames(() => rec.received(pageId, 1005).length > 0, STEP_TIMEOUT_MS)) && (await tx(page))?.opened === false,
      { snapshots: rec.received(pageId, 1005).length, opened: (await tx(page))?.opened ?? null })) return null;
    return device;
  }
  return (await openWindow(rec, device)) ? device : null;
}

// The harness's two hooks on a page (pageHelpers hookGold, hookView), put on as soon as what they wrap is there: the
// lobby's label — arrive puts it on before the sign-up — and the window's class, once the minigame bundle registered it.
// One step says both are on, or what is in the way, in the client's own names. After a reload they are put on again.
async function hookUp(rec, device, label) {
  const { page } = device;
  const gold = await page.evaluate(() => window.__tx.hookGold());
  const view = (await waitFor(page, () => window.__tx.hookView() === true, null, STEP_TIMEOUT_MS)) ? true : await page.evaluate(() => window.__tx.hookView());
  return rec.step(`${label}: the harness hears its balance and its reveal where the client makes them (hooks on lb_tien.string, TaiXiuGameView.showResultText)`,
    gold === true && view === true, { gold, view });
}

// The player opens the Tài Xỉu window: open on its screen, on the session its snapshot (1005) names. Before this step
// asked for the window itself (opened), the snapshot of the minigame login alone satisfied it, the window still closed.
async function openWindow(rec, device) {
  const { page, pageId, label } = device;
  await page.evaluate(() => window.__tx.open());
  if (!rec.step(`${label}: Tài Xỉu opens on the session its snapshot (1005) names`, await waitFor(page, () => {
    const s = window.__tx.state();
    return s && s.shown && s.opened && s.sid > 0 && s.session === '#' + s.sid;
  }, null, STEP_TIMEOUT_MS), await tx(page))) return false;
  return rec.step(`${label}: its snapshot came on the minigame socket`, rec.received(pageId, 1005).length > 0, `${rec.received(pageId, 1005).length} frame(s)`);
}

// A round that opens from now on: its 1002 seen by every device, so each has the whole betting time ahead. after: a round
// that opens after that session instead — the one following it may be open already.
async function nextRound(rec, cfg, devices, label, after = null) {
  const [first, ...others] = devices;
  const before = after ?? (await tx(first.page)).sid;
  const opened = await waitFor(first.page, (sid) => {
    const s = window.__tx.state();
    return s.playing && s.sid > sid;
  }, before, ROUND_TIMEOUT_MS);
  const sid = (await tx(first.page)).sid;
  let all = opened;
  for (const device of others) {
    all = all && await waitFor(device.page, (want) => {
      const s = window.__tx.state();
      return s.playing && s.sid === want;
    }, sid, STEP_TIMEOUT_MS);
  }
  const shown = await tx(first.page);
  // Alone, the labels are at 0 for the whole first second; with others betting, a 1008 may already have moved them.
  const who = devices.length === 1 ? `on ${first.label}'s device` : 'on both devices';
  rec.step(`${label}: a new session opens ${who} (1002)${cfg.alone ? ', labels at 0' : ''}`,
    all && (!cfg.alone || (shown.tai === 0 && shown.xiu === 0)),
    Object.fromEntries(await Promise.all(devices.map(async (device) => [device.label, await tx(device.page)]))));
  return all ? sid : null;
}

// One bet, taken. otherSide: what the other side's total must show once the bet is taken — 0 for the round's first bet,
// alone — or null. ownTotal: what the player's own amount must read (a second bet on a side adds up); as: the step's name
// for it, when it is not a plain bet.
async function bet(rec, cfg, device, side, chips, label, { otherSide = null, ownTotal = null, as = null } = {}) {
  const stake = stakeOf(chips);
  const amount = ownTotal ?? stake;
  const goldBefore = (await lobbyOf(device.page)).gold;
  const sideBefore = (await tx(device.page))[side];
  const sentBefore = rec.sent(device.pageId, 1000).length;
  const answered = () => rec.received(device.pageId, 1000).length + rec.received(device.pageId, 1).length;
  const answeredBefore = answered();
  await device.page.evaluate(({ s, c }) => window.__tx.bet(s, c), { s: side, c: chips });
  const own = side === 'tai' ? 'ownTai' : 'ownXiu';
  const amountShown = await waitFor(device.page, ({ o, total, taken }) => window.__tx.state()[o] === total && window.__tx.toast() === taken,
    { o: own, total: amount, taken: BET_TAKEN }, STEP_TIMEOUT_MS);
  // Settled, not passed through: every bet frame the page sent since the click answered, and one click one frame. Waiting
  // only for the amount, a page that sent the bet twice passed — its amount went through the stake on its way to twice it
  // (self-test on staging, 2026-10-09: 60000 shown, then 120000).
  const sent = () => rec.sent(device.pageId, 1000).length - sentBefore;
  const settled = amountShown && (await waitForFrames(() => sent() > 0 && answered() - answeredBefore >= sent(), STEP_TIMEOUT_MS));
  rec.step(as ?? `${label}: ${stake} on ${side === 'tai' ? 'Tài' : 'Xỉu'} taken — its own amount shown, "${BET_TAKEN}" toasted`,
    settled && sent() === 1 && (await tx(device.page))[own] === amount, { ...(await tx(device.page)), betFrames: sent() });
  if (otherSide !== null) {
    // The bet's answer redraws both sides from the client's own copy of the totals: a copy left from the last round showed
    // its balanced total here until the next 1008 (2026-10-09, fixed by the 1008 that comes with every 1002).
    const shown = await tx(device.page);
    rec.step(`${label}: the other side shows this round's total (${otherSide}), never the last round's`,
      (side === 'tai' ? shown.xiu : shown.tai) === otherSide, shown);
  }
  if (!cfg.alone) {
    // Others bet in the same round: the total can only be asserted by what this bet added to it, at least.
    const sideAfter = (await tx(device.page))[side];
    rec.step(`${label}: its side's total rose by the stake at least`, sideAfter - sideBefore >= stake, { before: sideBefore, after: sideAfter, stake });
  }
  rec.step(`${label}: the lobby's balance went down by the stake`,
    await waitFor(device.page, (want) => window.__tx.lobbyState().gold === want, goldBefore - stake, STEP_TIMEOUT_MS),
    { before: goldBefore, now: (await lobbyOf(device.page)).gold });
  return stake;
}

// One bet the server must refuse (docs/HOP-DONG-TAI-XIU.md §7): the click sends one frame, answered by one error (cmd 1)
// and no acceptance; the toast on screen tells why; nothing of the player's moved. The refusal is counted on the device:
// the run's last check allows exactly the refusals it asked for.
async function refusedBet(rec, device, side, chips, name, text) {
  const before = { state: await tx(device.page), gold: (await lobbyOf(device.page)).gold, sent: rec.sent(device.pageId, 1000).length,
    taken: rec.received(device.pageId, 1000).length, refused: rec.received(device.pageId, 1).length };
  device.refusals += 1;
  await device.page.evaluate(({ s, c }) => window.__tx.bet(s, c), { s: side, c: chips });
  const count = () => ({ sent: rec.sent(device.pageId, 1000).length - before.sent, taken: rec.received(device.pageId, 1000).length - before.taken,
    refused: rec.received(device.pageId, 1).length - before.refused });
  const answered = await waitForFrames(() => count().sent > 0 && count().taken + count().refused >= count().sent, STEP_TIMEOUT_MS);
  const told = answered && await waitFor(device.page, (m) => window.__tx.toastShown() === m, text, TOAST_WITHIN_MS);
  const after = { state: await tx(device.page), gold: (await lobbyOf(device.page)).gold };
  const frames = count();
  return rec.step(`${name} — one bet sent, one error (cmd 1) back, "${text}" on screen, nothing of the player's moved`,
    told && frames.sent === 1 && frames.refused === 1 && frames.taken === 0
      && after.state.ownTai === before.state.ownTai && after.state.ownXiu === before.state.ownXiu && after.gold === before.gold,
    { frames, toast: await device.page.evaluate(() => window.__tx.toastShown()), before: { ownTai: before.state.ownTai, ownXiu: before.state.ownXiu, gold: before.gold },
      after: { ownTai: after.state.ownTai, ownXiu: after.state.ownXiu, gold: after.gold } });
}

// What a round's hook answer keeps of the run's own players, for a step's detail: never another player's row.
const ownRows = (rows) => (rows ?? []).filter((row) => row.username !== null);
// A session detail for a step's detail: on production it lists real players beside the run's own (e2ex + 9 digits) —
// their bets are part of the evidence, their names are not written to the artifacts.
const namesOfOthersOut = (detail) => {
  const rows = (list) => list.map((row) => (row === null || /^e2ex[0-9]{9}$/.test(row.name) ? row : { ...row, name: '(another player)' }));
  return detail && { ...detail, tai: rows(detail.tai), xiu: rows(detail.xiu), taiShown: rows(detail.taiShown), xiuShown: rows(detail.xiuShown) };
};
const slim = (round) => (round && round.ok
  ? { sid: round.sid, status: round.status, dice: round.dice, matched: round.matched, rakeBp: round.rakeBp, escrowAccounts: round.escrowAccounts,
    escrow: round.escrow, rakeBooked: round.rakeBooked, sides: round.sides, bets: round.bets.length, positions: ownRows(round.positions) }
  : round);

// The round as the rules resolve it from the hook's bets and dice, or null when the hook's answer cannot be resolved.
function expectedOf(round) {
  try {
    return resolveRound(round.bets.map((b) => ({ id: b.id, player: b.player, side: b.side, amount: b.amount })), round.dice, round.rakeBp);
  } catch {
    return null;
  }
}

// One round, from its 1002 to its money in the lobbies.
//   plan.label    the steps' prefix
//   plan.bets     [{device, side, chips}] in the order they are placed (a device's second bet adds to its first)
//   plan.also     devices that watch the round with their window open and place no bet
//   plan.during   async (round) — once the bets are in and the database has been read, betting still open
//   plan.atClose  async (round) — once the close is on the wire of every device, before any page is read
//   plan.afterReveal async (round) — once every verified device has revealed, before the database is read again
//   plan.lateReveal  devices whose frames the scenario held back: their reveal is late by design, V12 is not theirs
// Checked against what the rules give (taixiu-rules.mjs), what the database stored (the host's hook) and what each page
// showed (its watch).
async function playRound(rec, cfg, plan) {
  const { label } = plan;
  const bettors = [...new Set(plan.bets.map((b) => b.device))];
  const devices = [...bettors, ...(plan.also ?? [])];
  const lateReveal = new Set(plan.lateReveal ?? []);
  const sid = await nextRound(rec, cfg, devices, label);
  if (sid === null) return null;
  const roundStart = rec.frames.length;
  const round = { sid, label, roundStart, openedAtMs: rec.received(devices[0].pageId, 1002).at(-1)?.atMs ?? rec.now() };
  round.since = (device, cmd) => rec.frames.slice(roundStart)
    .filter((f) => f.page === device.pageId && f.path === cfg.miniSocket && f.direction === 'received' && f.cmd === cmd);

  // The bets, in order. A device's stake is what it placed on its one side.
  const placed = new Map();
  for (const [index, b] of plan.bets.entries()) {
    const own = placed.get(b.device);
    const total = (own?.stake ?? 0) + stakeOf(b.chips);
    const name = `${label} ${b.device.label}`;
    await bet(rec, cfg, b.device, b.side, b.chips, name, {
      otherSide: cfg.alone && index === 0 ? 0 : null,
      ownTotal: total,
      as: own ? `${name}: a second bet on the same side adds up — ${total} shown as its own, "${BET_TAKEN}" toasted` : null,
    });
    placed.set(b.device, { side: b.side, stake: total });
  }
  round.placed = placed;
  // The line this round's hooks count from, on every device: its bets are in and their money gone from its balance (each
  // bet waited for that). From here to its own reveal nothing may move a device's balance — whatever the scenario does
  // meanwhile (a refused bet, a hidden tab that logs in again: the same balance written again is not a move).
  const goldAtMark = new Map();
  for (const device of devices) goldAtMark.set(device, await device.page.evaluate(() => window.__tx.roundMark()));
  const tai = sum([...placed.values()].filter((p) => p.side === 'tai').map((p) => p.stake));
  const xiu = sum([...placed.values()].filter((p) => p.side === 'xiu').map((p) => p.stake));
  const taiPlayers = [...placed.values()].filter((p) => p.side === 'tai').length;
  const xiuPlayers = [...placed.values()].filter((p) => p.side === 'xiu').length;
  if (cfg.alone) {
    for (const device of devices) {
      rec.step(`${label} ${device.label}: both sides' totals and players shown (1000, 1008)`, await waitFor(device.page, (want) => {
        const s = window.__tx.state();
        return s.tai === want.tai && s.xiu === want.xiu && s.taiPlayers === want.taiPlayers && s.xiuPlayers === want.xiuPlayers;
      }, { tai, xiu, taiPlayers, xiuPlayers }, TOTALS_WITHIN_MS), await tx(device.page));
    }
  }

  // The database while betting is open: the rules the round runs under, and its escrow holding the stakes. One statement,
  // one snapshot: the escrow, the sides and the bets agree in it whoever else is betting.
  const open = await hostHook(cfg, { op: 'taixiu-round', sid });
  rec.step(`${label}: played under the approved rules (rake ${APPROVED_RAKE_BP} bp of a winner's matched stake)`,
    open.ok === true && open.status === 1 && open.rakeBp === APPROVED_RAKE_BP, slim(open));
  const staked = open.ok === true ? sum(open.bets.map((b) => b.amount)) : null;
  const stakedOn = (code) => (open.ok === true ? sum(open.bets.filter((b) => b.side === code).map((b) => b.amount)) : null);
  rec.step(`${label}: the escrow holds the stakes while betting is open (its account is there)`,
    open.ok === true && open.escrowAccounts === 1 && open.escrow === staked
      && (open.sides.tai?.stake ?? 0) === stakedOn(TAI) && (open.sides.xiu?.stake ?? 0) === stakedOn(XIU)
      && (!cfg.alone || (stakedOn(TAI) === tai && stakedOn(XIU) === xiu && open.bets.length === plan.bets.length)),
    { ...slim(open), staked, expected: cfg.alone ? { tai, xiu, bets: plan.bets.length } : 'at least the run\'s own' });

  if (plan.during) await plan.during(round);

  // The close: 1004 then 1003 — betting stops, the larger side's excess is shown refunded at once.
  const got1004 = await waitForFrames(() => devices.every((device) => round.since(device, 1004).length > 0), ROUND_TIMEOUT_MS);
  if (got1004 && plan.atClose) await plan.atClose(round);
  const closed = got1004 && (await Promise.all(devices.map((device) => waitFor(device.page, () => !window.__tx.state().playing, null, STEP_TIMEOUT_MS)))).every(Boolean);
  if (!rec.step(`${label}: betting closed, the money told (1004) ${devices.length === 1 ? `on ${devices[0].label}'s device` : 'on both devices'}`, closed)) return null;
  // This round's first two of them on each device: the money, then the dice — the 1003 a frame behind, recorded a moment later.
  const firstTwo = (device) => rec.frames.slice(roundStart)
    .filter((f) => f.page === device.pageId && f.path === cfg.miniSocket && f.direction === 'received' && (f.cmd === 1004 || f.cmd === 1003))
    .slice(0, 2).map((f) => f.cmd);
  const ordered = await waitForFrames(() => devices.every((device) => firstTwo(device).length === 2), STEP_TIMEOUT_MS);
  rec.step(`${label}: the money (1004), then the dice (1003), ${devices.length === 1 ? `on ${devices[0].label}'s device` : 'on both devices'}`,
    ordered && devices.every((device) => firstTwo(device)[0] === 1004 && firstTwo(device)[1] === 1003),
    Object.fromEntries(devices.map((device) => [device.label, firstTwo(device)])));

  // Every device reveals, 6 s after its 1003: its hooks hold the close and the reveal as the client made them, and every
  // move of its balance, each numbered in the order it happened on the page.
  await Promise.all(devices.map((device) => waitFor(device.page, () => window.__tx.roundRead().reveals.length > 0, null, REVEAL_WITHIN_MS)));
  const heard = new Map();
  for (const device of devices) heard.set(device, await heardOf(device.page));
  if (plan.afterReveal) await plan.afterReveal(round);

  // The round as closed: dice and every outcome are stored at the close (THIET-KE-P5 §4.6). What the rules give for
  // these bets and dice is computed here; the database and the pages are held to it.
  const atClose = await waitForStatus(cfg, sid, 2);
  const expected = atClose.ok === true && (atClose.status === 2 || atClose.status === 3) ? expectedOf(atClose) : null;
  if (!rec.step(`${label}: session ${sid} closed in the database, its bets and dice resolved by the rules`, expected !== null, slim(atClose))) return null;
  const mismatches = [];
  if (atClose.matched !== expected.matched) mismatches.push({ matched: atClose.matched, rules: expected.matched });
  for (const b of atClose.bets) {
    if (b.refund !== expected.refundOf.get(b.id)) mismatches.push({ bet: b.id, refund: b.refund, rules: expected.refundOf.get(b.id) });
  }
  for (const p of atClose.positions) {
    const want = expected.players.get(p.player);
    if (!want || p.side !== want.side || p.stake !== want.stake || p.refund !== want.refund || p.payout !== want.payout || p.rake !== want.rake) {
      mismatches.push({ player: p.username ?? 'another player', stored: { side: p.side, stake: p.stake, refund: p.refund, payout: p.payout, rake: p.rake }, rules: want ?? null });
    }
  }
  rec.step(`${label}: the database stored what the rules give — the winner, the matched total, every bet's refund, every player's payout and rake`,
    mismatches.length === 0 && atClose.positions.length === expected.players.size,
    { dice: atClose.dice, winner: SIDE_NAME[expected.winner], rakeBp: atClose.rakeBp, matched: expected.matched, positions: ownRows(atClose.positions), mismatches: mismatches.slice(0, 5) });

  const positionOf = (source, device) => source.positions.find((p) => p.username === device.player.username) ?? null;
  rec.step(`${label}: the database holds each bet as placed${cfg.alone ? ', and the round as nobody else played it' : ''}`,
    bettors.every((device) => {
      const p = positionOf(atClose, device);
      return p !== null && p.stake === placed.get(device).stake && p.side === SIDE_CODE[placed.get(device).side];
    }) && (!cfg.alone || (atClose.matched === Math.min(tai, xiu) && atClose.positions.length === bettors.length)),
    { stored: ownRows(atClose.positions), matched: atClose.matched, placed: bettors.map((device) => ({ player: device.player.username, ...placed.get(device) })) });

  // What each page showed, against the rules: read from the calls its client made (pageHelpers hooks), in their order.
  const wantDice = atClose.dice;
  const wantSide = SIDE_NAME[expected.winner];
  // The result text before and after a call: the client did nothing when the three are what they were.
  const untouched = (call) => Boolean(call.before && call.after) && call.before.active === call.after.active
    && call.before.opacity === call.after.opacity && call.before.text === call.after.text;
  // Words a player can read (pageHelpers resultShows): the node on, not faded out, not empty — and "+N".
  const shows = (text, amount) => Boolean(text && text.active && (text.opacity === null || text.opacity > 1)
    && typeof text.text === 'string' && text.text.startsWith('+') && digits(text.text) === amount);
  const visible = (text) => Boolean(text && text.active && (text.opacity === null || text.opacity > 1) && typeof text.text === 'string' && text.text !== '');
  for (const device of devices) {
    const name = `${label} ${device.label}`;
    const h = heard.get(device);
    const stored = positionOf(atClose, device);
    const p = stored ? expected.players.get(stored.player) : { side: null, stake: 0, refund: 0, payout: 0 };
    // One close and one reveal a round: two of either are two rounds' — or a snapshot's result on top of the round's.
    const close = h.closes.length === 1 ? h.closes[0] : null;
    const reveal = h.reveals.length === 1 ? h.reveals[0] : null;
    const fromClose = (event) => (close === null ? null : event.at - close.at);
    rec.step(`${name}: watched — its reveal heard once, where the client makes it, and its balance at the lobby's label ("nặn" off)`,
      h.goldHook === true && h.viewHook === true && h.goldWrites >= 1 && reveal !== null && reveal.sid === sid
        && h.squeezeAtMark === false && reveal.shown?.squeeze === false,
      { goldHook: h.goldHook, viewHook: h.viewHook, balanceWrites: h.goldWrites, squeeze: h.squeezeAtMark, closes: h.closes.length,
        reveals: h.reveals.map((r) => ({ sid: r.sid, win: r.amount, msFromClose: fromClose(r) })),
        dice: h.dice.map((d) => ({ sid: d.sid, dice: d.dice, animated: d.animated, msFromClose: fromClose(d) })) });
    const closeDetail = { closes: h.closes.length, session: close?.sid ?? null, told: close?.amount ?? null, before: close?.before ?? null, after: close?.after ?? null };
    if (p.refund > 0) {
      rec.step(`${name}: its balancing refund shown at the close (+${p.refund})`,
        close !== null && close.sid === sid && close.amount === p.refund && shows(close.after, p.refund), closeDetail);
    } else {
      // Told 0, the client touches neither the node nor its words (TaiXiuGameView.ts:561) — in the prefab the node is on,
      // faded out and empty: "nothing shown" is that the call changed nothing and no words can be read, not a node off.
      rec.step(`${name}: nothing refunded, nothing shown at the close`,
        close !== null && close.sid === sid && close.amount === 0 && untouched(close) && !visible(close.after), closeDetail);
    }
    if (lateReveal.has(device)) {
      console.log(`NOTE ${name}: its frames were held back by the scenario — its reveal is late by design, V12 is not asserted on it`);
    } else {
      // V12: the settlement waits for the reveal — no move of the lobby's balance is numbered before the page's own reveal.
      rec.step(`${name}: no balance moved before its own reveal (V12: the result is not given away)`,
        reveal !== null && h.gold.every((move) => move.seq > reveal.seq),
        { atItsBets: h.goldAtMark, revealMsFromClose: reveal === null ? null : fromClose(reveal),
          moves: h.gold.map((move) => ({ from: move.from, to: move.to, msFromClose: fromClose(move), msBeforeReveal: reveal === null ? null : reveal.at - move.at,
            beforeReveal: reveal === null ? null : move.seq < reveal.seq })) });
    }
    const shown = reveal?.shown ?? null;
    rec.step(`${name}: at its reveal the dice and the winning side shown are the round's (${wantDice.join('-')}, ${wantSide === 'tai' ? 'Tài' : 'Xỉu'})`,
      shown !== null && reveal.sid === sid && JSON.stringify(shown.dice) === JSON.stringify(wantDice) && shown.side === wantSide && shown.rolling === false,
      reveal && { session: reveal.sid, ...shown });
    // A win is "+N" put on by this very call; no win is a call told 0 that changed nothing (a refund's "+R" may still be
    // fading from the close: it is not the reveal's).
    rec.step(`${name}: at its reveal the win text is what the rules pay (${p.payout > 0 ? `+${p.payout}` : 'none'})`,
      reveal !== null && (p.payout > 0 ? reveal.amount === p.payout && shows(reveal.after, p.payout) : reveal.amount === 0 && untouched(reveal)),
      { told: reveal?.amount ?? null, before: reveal?.before ?? null, after: reveal?.after ?? null, rules: { stake: p.stake, refund: p.refund, payout: p.payout } });
    const left = p.stake - p.refund;
    rec.step(`${name}: after the close both sides show the matched total (${expected.matched}), its own bet what balancing left of it (${left})`,
      shown !== null && shown.tai === expected.matched && shown.xiu === expected.matched
        && shown.ownTai === (p.side === TAI ? left : 0) && shown.ownXiu === (p.side === XIU ? left : 0),
      shown && { tai: shown.tai, xiu: shown.xiu, ownTai: shown.ownTai, ownXiu: shown.ownXiu });
  }

  // What the database paid, once settled.
  const settled = await waitForStatus(cfg, sid, 3);
  if (!rec.step(`${label}: session ${sid} settled in the database`, settled.ok === true && settled.status === 3, slim(settled))) return null;
  const sumStake = sum(settled.positions.map((p) => p.stake));
  const sumBack = sum(settled.positions.map((p) => p.refund + p.payout + p.rake));
  const sumRake = sum(settled.positions.map((p) => p.rake));
  rec.step(`${label}: to the coin — stakes = refunds + payouts + rake, the escrow there and emptied, the rules' rake booked to the house`,
    sumStake === sumBack && settled.escrowAccounts === 1 && settled.escrow === 0 && settled.rakeBooked === sumRake && sumRake === expected.totalRake,
    { sumStake, sumBack, sumRake, rulesRake: expected.totalRake, escrowAccounts: settled.escrowAccounts, escrow: settled.escrow, rakeBooked: settled.rakeBooked });

  for (const device of bettors) {
    const position = positionOf(settled, device);
    const goldBefore = goldAtMark.get(device);
    const want = goldBefore + position.refund + position.payout;
    rec.step(`${label} ${device.label}: the lobby's balance is what the settlement paid (${goldBefore} + ${position.refund} + ${position.payout})`,
      await waitFor(device.page, (w) => window.__tx.lobbyState().gold === w, want, SETTLED_WITHIN_MS), { shown: (await lobbyOf(device.page)).gold, want });
  }
  // Not a check — the margin V12 was left with, for the record (summary.json: margins): how long after its close each
  // page revealed, and how long after its reveal its balance moved (null: nothing was paid to it).
  for (const device of devices) {
    const before = heard.get(device);
    const reveal = before.reveals.length === 1 ? before.reveals[0] : null;
    const close = before.closes.length === 1 ? before.closes[0] : null;
    const moved = reveal === null ? null : (await heardOf(device.page)).gold.find((move) => move.seq > reveal.seq) ?? null;
    rec.margins.push({ round: label, device: device.label, sid, lateByDesign: lateReveal.has(device),
      revealMsAfterClose: reveal !== null && close !== null ? reveal.at - close.at : null,
      balanceMsAfterReveal: moved === null ? null : moved.at - reveal.at });
  }
  console.log(`NOTE ${label}: reveal and balance, ms — ${rec.margins.filter((m) => m.sid === sid).map((m) => `${m.device} revealed ${m.revealMsAfterClose} after its close, balance ${m.balanceMsAfterReveal === null ? 'unmoved' : `${m.balanceMsAfterReveal} after its reveal`}`).join('; ')}`);
  return { ...round, round: settled, expected, settledSeenAt: Date.now() };
}

async function waitForFrames(predicate, timeoutMs) {
  const until = Date.now() + timeoutMs;
  while (Date.now() < until) {
    if (predicate()) return true;
    await sleep(50);
  }
  return predicate();
}

// The round once it has reached a status (2 closed, 3 settled) or left the way to it; what the host last answered otherwise.
async function waitForStatus(cfg, sid, status) {
  const until = Date.now() + 30_000;
  let round = { ok: false };
  while (Date.now() < until) {
    round = await hostHook(cfg, { op: 'taixiu-round', sid });
    // An open round (1) is on its way to closed (2), a closed one to settled (3); any other status — settled already,
    // frozen or voided (5, 4) — never becomes the one waited for.
    if (round.ok === true && !(round.status === 1 || (round.status === 2 && status === 3))) return round;
    await sleep(500);
  }
  return round;
}

// The session detail popup against the database's round: the dice, their sum, the side lit, and every bet — name, amount,
// refund — in the order placed, each side's table. A bet of another player (production) is compared without its name.
function detailMatches(detail, round) {
  if (!detail || round.ok !== true) return false;
  const rowsOf = (code) => round.bets.slice(-DETAIL_MAX_BETS).filter((b) => b.side === code);
  const tables = [[detail.tai, detail.taiShown, rowsOf(TAI)], [detail.xiu, detail.xiuShown, rowsOf(XIU)]];
  const total = round.dice[0] + round.dice[1] + round.dice[2];
  return detail.sid === round.sid && detail.session.startsWith(`#${round.sid} (`)
    && JSON.stringify(detail.dice) === JSON.stringify(round.dice) && detail.sum === String(total) && detail.lit === (total > 10 ? 'tai' : 'xiu')
    && tables.every(([held, shown, bets]) => held.length === bets.length
      && bets.every((b, i) => held[i].bet === b.amount && held[i].refund === b.refund && (b.displayName === null || held[i].name === b.displayName))
      // The first page's rows, as printed (7 a page; TaiXiuSessionAnalyticsItemView.show).
      && shown.every((row, i) => (i < bets.length
        ? row !== null && row.bet === formatMoneyNumber(bets[i].amount) && (row.refund === null || row.refund === formatMoneyNumber(bets[i].refund))
          && (bets[i].displayName === null || row.name === bets[i].displayName)
        : row === null)));
}

// A player's bet history as the database holds it: its settled rounds, newest first (docs/HOP-DONG-TAI-XIU.md §3.6).
function historyOf(player, played) {
  return played.map(({ round }) => {
    const p = round.positions.find((position) => position.username === player.username);
    return p ? { sid: round.sid, eid: p.side, dice: round.dice, bet: p.stake, refunded: p.refund, received: p.payout } : null;
  }).filter(Boolean).sort((x, y) => y.sid - x.sid);
}

// Each of the run's players' net over the rounds settled on a business day: refunds + payouts − stakes
// (TaiXiuRankingStore: the daily ranking's own sum, by settled_at).
function netsOf(players, played, day) {
  return players.map((player) => ({
    name: player.displayName,
    net: sum(played.filter(({ round }) => round.settledDay === day).map(({ round }) => {
      const p = round.positions.find((position) => position.username === player.username);
      return p ? p.refund + p.payout - p.stake : 0;
    })),
  }));
}

// One press of "Xếp hạng" and the board its answer brought; null when no answer came.
async function readRanking(rec, device) {
  await device.page.evaluate(() => window.__tx.rankMark());
  const before = rec.rankings.length;
  await device.page.evaluate(() => window.__tx.press('btn_rank'));
  const answered = (await waitForFrames(() => rec.rankings.length > before, STEP_TIMEOUT_MS))
    && await waitFor(device.page, () => {
      const board = window.__tx.rank();
      return board !== null && board.fresh && !window.__tx.overlayShown();
    }, null, STEP_TIMEOUT_MS);
  return answered ? (await device.page.evaluate(() => window.__tx.rank())).rows : null;
}

// The daily ranking, as the player opens it. Alone (staging): every player of the run with a net above 0 today is listed
// with exactly that net — or outranked, on a full board — and the others are not: a winner of another run cannot satisfy
// it. Polled for the ranking's freshness: the board read at once may predate the last settlement. Shared (production):
// the run's players are test accounts, and none is on a board read after that freshness. That is all a board can say:
// where ten real winners out-earn the run's, an unmarked account is missing from it too — what says the accounts ARE
// marked is the host's own answer at their arrival ("marked": true), and the server's tests that a marked account is
// never ranked.
async function checkRanking(rec, cfg, device, players, played) {
  const lastSid = Math.max(...played.map(({ sid }) => sid));
  if (!cfg.alone) {
    const lastSettled = Math.max(...played.map(({ settledSeenAt }) => settledSeenAt));
    await sleep(lastSettled + RANKING_FRESHNESS_MS + RANKING_MARGIN_MS - Date.now());
    const board = await readRanking(rec, device);
    const names = new Set(players.map((player) => player.displayName));
    rec.step(`ranking: this run's players are absent from the board (test accounts), read ${RANKING_FRESHNESS_MS / 1000} s after their last settlement`,
      board !== null && board.every((row) => !names.has(row.name)), { board: board && board.filter((row) => names.has(row.name)), rows: board?.length ?? null });
    return;
  }
  const until = Date.now() + RANKING_FRESHNESS_MS + RANKING_MARGIN_MS + STEP_TIMEOUT_MS;
  let seen = null;
  for (;;) {
    const today = (await hostHook(cfg, { op: 'taixiu-round', sid: lastSid })).today ?? null;
    const nets = netsOf(players, played, today);
    const board = await readRanking(rec, device);
    const listed = (player) => board.find((row) => row.name === player.name) ?? null;
    const outranked = (player) => board.length === RANKING_ROWS && board[RANKING_ROWS - 1].amount >= player.net;
    const ok = board !== null && today !== null
      && nets.every((player) => (player.net > 0 ? (listed(player) ? listed(player).amount === player.net : outranked(player)) : listed(player) === null));
    seen = { ok, today, nets, board: board && board.slice(0, RANKING_ROWS) };
    if (ok || Date.now() >= until) break;
    await device.page.evaluate(() => window.__tx.close('TaiXiuBetRankView'));
    await sleep(RANKING_RETRY_MS);
  }
  rec.step('ranking: this run\'s winner is listed with its net, its loser is not, the overlay down',
    seen.ok && seen.nets.some((player) => player.net > 0), seen);
}

// The first scenario: two players, two rounds on opposite sides.
async function runRounds(browser, cfg, rec, facts) {
  const a = await arrive(browser, rec, cfg, cfg.a, 'player A');
  if (!a) return;
  const b = await arrive(browser, rec, cfg, cfg.b, 'player B');
  if (!b) return;

  // Two rounds, each player on both sides: A's 60,000 against B's 50,000, then B's 30,000 against A's 20,000 — the larger
  // side refunded 10,000 each time (balancing).
  const first = await playRound(rec, cfg, { label: 'round 1', bets: [
    { device: a, side: 'tai', chips: [CHIP.k50, CHIP.k10] }, { device: b, side: 'xiu', chips: [CHIP.k50] }] });
  if (!first) return;
  const second = await playRound(rec, cfg, { label: 'round 2', bets: [
    { device: a, side: 'xiu', chips: [CHIP.k10, CHIP.k10] }, { device: b, side: 'tai', chips: [CHIP.k10, CHIP.k10, CHIP.k10] }] });
  if (!second) return;
  const played = [first, second];
  facts.sessions = [first.sid, second.sid];

  // Both players' balances, read from the ledger, are what their lobbies show — and what the rules leave of the grant.
  const balances = await hostHook(cfg, { op: 'taixiu-balances', usernames: [cfg.a.username, cfg.b.username] });
  const shown = { [cfg.a.username]: (await lobbyOf(a.page)).gold, [cfg.b.username]: (await lobbyOf(b.page)).gold };
  const byRules = Object.fromEntries([cfg.a, cfg.b].map((player) => [player.username,
    SIGNUP_GRANT + sum(played.map(({ round, expected }) => {
      const p = expected.players.get(round.positions.find((position) => position.username === player.username).player);
      return p.refund + p.payout - p.stake;
    }))]));
  rec.step('the ledger holds what each lobby shows, and what the rules leave of the sign-up grant',
    balances.ok === true && [cfg.a, cfg.b].every((player) => balances.balances[player.username] === shown[player.username]
      && balances.balances[player.username] === byRules[player.username]), { ledger: balances, shown, byRules });

  // The session detail (1007) of the round just played: the next round has opened, so "Thống kê" asks sid − 1. That round
  // may have opened while the ledger was read above (a slow staging host), so the wait is for the one after the round played,
  // not for one after now: waiting for the next from now let a whole round pass, and "Thống kê" asked that one (17/10).
  await nextRound(rec, cfg, [a, b], 'detail', second.sid);
  await a.page.evaluate(() => window.__tx.press('btn_session_analytics'));
  const detailShown = await waitFor(a.page, ({ sid, bets }) => {
    const v = window.__tx.component('TaiXiuSessionAnalyticsView');
    return v && String(v._sessionID) === String(sid) && v._thongKeTai.length + v._thongKeXiu.length === bets && !window.__tx.overlayShown();
  }, { sid: second.sid, bets: second.round.bets.length }, STEP_TIMEOUT_MS);
  const detail = await a.page.evaluate(() => window.__tx.detail());
  rec.step(`session detail (1007): shown for the session just played, ${cfg.alone ? 'both bets' : 'every bet'} listed, the overlay down`,
    detailShown, detail && { sid: detail.sid, tai: detail.tai.length, xiu: detail.xiu.length });
  rec.step('session detail (1007): its dice, their sum, the side lit and every bet — name, amount, refund — are the database\'s',
    detailMatches(detail, second.round), { shown: namesOfOthersOut(detail), database: { dice: second.round.dice, bets: second.round.bets.map((bt) => ({ ...bt, username: undefined })) } });

  // The bet history (1009): both rounds, newest first.
  await a.page.evaluate(() => window.__tx.press('btn_bet_history'));
  const want = historyOf(cfg.a, played);
  const historyShown = await waitFor(a.page, (sids) => {
    const v = window.__tx.component('TaiXiuBetHistoryView');
    return v && v._bets.length === 2 && String(v._bets[0].sessionID).replace(/\D/g, '') === String(sids[1])
      && String(v._bets[1].sessionID).replace(/\D/g, '') === String(sids[0]) && !window.__tx.overlayShown();
  }, facts.sessions, STEP_TIMEOUT_MS);
  const history = await a.page.evaluate(() => window.__tx.history());
  rec.step('bet history (1009): both sessions, newest first, the overlay down', historyShown, history && history.bets.map((x) => ({ sid: x.sid, bet: x.bet })));
  rec.step('bet history (1009): each session as the database holds it — side, dice, stake, refund, payout — and titled on its row',
    history !== null && JSON.stringify(history.bets) === JSON.stringify(want)
      && JSON.stringify(history.titles) === JSON.stringify(history.titles.map((_, i) => (i < want.length ? `#${want[i].sid}` : null))),
    { shown: history, database: want });

  if (cfg.alone) {
    // The chat (1011): A's line shows in both windows' chat — the writer's too: the client shows nothing of its own until
    // it comes back. Not on production: a run leaves no public line there (owner's decision, 2026-10-09).
    await a.page.evaluate((line) => {
      const chat = window.__tx.view().taiXiuChatView;
      chat.edbChat.string = line;
      chat.sendMes();
    }, CHAT_LINE);
    const shownBy = async (device) => waitFor(device.page, ({ line, name }) => window.__tx.chatShows(line, name),
      { line: CHAT_LINE, name: cfg.a.displayName }, STEP_TIMEOUT_MS);
    rec.step('chat (1011): the line shows in both windows, under its writer\'s name, the writer\'s too',
      (await shownBy(a)) && (await shownBy(b)));
  }

  await checkRanking(rec, cfg, a, [cfg.a, cfg.b], played);
  facts.reachedEnd = true;
}

async function run(cfg, rec, facts) {
  const browser = await chromium.launch({ headless: true, args: cfg.launchArgs });
  // What the other scenarios (taixiu-scenarios.mjs) share with this one.
  const tools = { CHIP, SIGNUP_GRANT, STEP_TIMEOUT_MS, BOOT_TIMEOUT_MS, ROUND_TIMEOUT_MS,
    arrive, openWindow, hookUp, refusedBet, playRound, waitFor, waitForFrames, waitForStatus, hostHook, tx, lobbyOf, heardOf, sleep, sum,
    detailMatches, historyOf };
  try {
    if (cfg.scenario === 'rounds') await runRounds(browser, cfg, rec, facts);
    else if (cfg.scenario === 'flows') await runFlows(browser, cfg, rec, facts, tools);
    else await runUpgrade(browser, cfg, rec, facts, tools);
  } finally {
    // The pages of the steps that failed are read while there are pages.
    await Promise.allSettled(rec.probes);
    rec.pagesGone = true;
    await browser.close();
  }
}

function finalChecks(cfg, rec) {
  const socketFrames = rec.frames.filter((f) => f.path.startsWith('/ws/'));
  rec.step(`codec: every socket frame is ${cfg.codec === 'json' ? 'text' : 'binary'}`,
    socketFrames.length > 0 && socketFrames.every((f) => f.binary === (cfg.codec === 'msgpack')),
    `${socketFrames.filter((f) => f.binary).length} binary / ${socketFrames.filter((f) => !f.binary).length} text`);
  const pageHost = new URL(cfg.baseUrl).host;
  const foreignSockets = rec.sockets.filter((socket) => socket.host !== pageHost);
  rec.step('one origin only', rec.foreign.length === 0 && foreignSockets.length === 0, [...rec.foreign, ...foreignSockets].slice(0, 5));
  // An upgrade run rolls the stack out under its page: what the api answers while it restarts is the rollout's, listed.
  const duringRollout = (e) => rec.rolloutWindow !== null && e.atMs >= rec.rolloutWindow[0] && e.atMs <= rec.rolloutWindow[1];
  const httpErrors = rec.httpErrors.filter((e) => !duringRollout(e));
  rec.step(`no HTTP 5xx${rec.rolloutWindow === null ? '' : ' outside the rollout'}`, httpErrors.length === 0,
    rec.rolloutWindow === null ? httpErrors.slice(0, 5) : { errors: httpErrors.slice(0, 5), duringRollout: rec.httpErrors.filter(duringRollout).slice(0, 5) });
  rec.step('no uncaught page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 5));
  // Every error toast the server sent, on every page: exactly the refusals the run asked for, each on its own device.
  const refusals = rec.frames.filter((f) => f.path === cfg.miniSocket && f.direction === 'received' && f.cmd === 1);
  const asked = sum(rec.devices.map((device) => device.refusals));
  rec.step(`no error toast (cmd 1) from the server but the ${asked} refusal(s) the run asked for`,
    refusals.length === asked && rec.devices.every((device) => refusals.filter((f) => f.page === device.pageId).length === device.refusals),
    { asked: Object.fromEntries(rec.devices.map((device) => [device.label, device.refusals])), received: refusals.slice(0, 5) });
}

async function main() {
  const cfg = readConfig();
  if (cfg.error) {
    console.error(`misconfiguration: ${cfg.error}`);
    process.exit(2);
  }
  await fs.mkdir(cfg.artifactsDir, { recursive: true });
  console.log(`taixiu-flow ${cfg.pageUrl} codec=${cfg.codec} scenario=${cfg.scenario} alone=${cfg.alone} mutation=${cfg.mutation} players=${cfg.a.username},${cfg.b.username}`);
  const rec = new Recorder(cfg);
  const facts = {};
  let harnessError = null;
  try {
    await run(cfg, rec, facts);
  } catch (e) {
    if (!(e instanceof FirstFailure)) {
      harnessError = firstLine(e);
      rec.step('harness ran to the end', false, harnessError);
    }
  }
  rec.step('the run reached its last step', facts.reachedEnd === true, facts.reachedEnd ? null : 'returned before it');
  finalChecks(cfg, rec);
  const passed = rec.steps.length > 0 && rec.steps.every((st) => st.ok);
  const summary = {
    verdict: passed ? 'PASS' : 'FAIL', stub: STUB, baseUrl: cfg.baseUrl, codec: cfg.codec, scenario: cfg.scenario, alone: cfg.alone, mutation: cfg.mutation,
    usernames: [cfg.a.username, cfg.b.username], steps: rec.steps, margins: rec.margins, sockets: rec.sockets,
    failedSteps: rec.steps.filter((st) => !st.ok).map((st) => st.name), harnessError, facts,
  };
  const lines = (items) => items.map((x) => JSON.stringify(x)).join('\n') + '\n';
  await fs.writeFile(path.join(cfg.artifactsDir, 'summary.json'), `${JSON.stringify(summary, null, 2)}\n`);
  await fs.writeFile(path.join(cfg.artifactsDir, 'frames.jsonl'), lines(rec.frames));
  console.log(`${STUB ? 'LOCAL STUB (the harness alone is proved, not the client or the server) ' : ''}${summary.verdict}: ${rec.steps.filter((st) => st.ok).length}/${rec.steps.length} checks · players ${cfg.a.username}, ${cfg.b.username} · artifacts ${cfg.artifactsDir}`);
  process.exit(passed ? 0 : 1);
}

main();
