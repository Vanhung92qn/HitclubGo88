// The Tài Xỉu harness's other scenarios (taixiu-flow.mjs, SCENARIO=flows | upgrade). They are handed its tools (t) —
// the page reads, the bets, a whole round with its verdict — and add only what they walk.
//
// flows (review P5.6, C-9): what the first scenario never walks, with the real client, two players and at most two
// pages alive (a third starves the browser container's CPU):
//   round 1  A bets twice on one side (the amounts add up), then on the other side (refused, E8-c); nobody is against it:
//            refunded whole. B, its window closed until now, opens it while A's dice still roll (coverage map A5).
//   round 2  B's link is slow at the close — its 1004 and 1003 held back — and B bets at "00": refused (E8-a).
//   round 3  B's tab is hidden for 5 s while betting, then shown: the lobby logs in again, the minigame asks its
//            snapshot, and B's window must be the live page's (A8).
//   round 4  A walks the statistics' arrows across sessions, each compared with the database, then presses faster than
//            the query budget: every press is answered and lifts its overlay (V14). After the reveal B's tab hides and
//            comes back between rounds.
//   round 5  a plain round, one side refunded in part.
//   then     B's page is reloaded and told "waiting" (gS 1) by every snapshot, the round's frames held back: what a fresh
//            page shows then (A6) — asserted as far as the client's code says, recorded and photographed for the rest.
//   round 6  the next 1002 puts that page right; both bet.
//   round 7  a seventh round for A: the bet history's second page.
//   then     the ledger against the lobbies and the rules.
// Every refusal the run asks for is counted on its device: the run's last check allows exactly those.
//
// upgrade (review P5.6, C-4): a player signs up on the stack as production runs it, stays logged in while this commit is
// rolled out through the real rollout (stage.sh --upgrade-from, the host's upgrade-rollout hook), and plays a round after.
import path from 'node:path';

// Away this long, a tab that comes back logs its lobby in again (LobbyViewController.handleBackGameFromInterupt: 2 s).
// Between two rounds the tab hides at its reveal — 6 to 7 s after the close — and must come back after the settlement
// (the close + 9 s, RoundDriver.SettleDelay: a login that lands with it may read the balance of before or after, and the
// push is missed while away) and well before the next session (the close + 15 s): 4.5 s puts it at 10.5 to 11.5 s.
const TAB_AWAY_MS = 4_500;
// The tab hidden while betting: the engine sleeps, every countdown with it. A page that only woke up — no fresh snapshot —
// counts 7 s behind the live one, well past COUNTDOWN_AGREES_WITHIN_S whatever the two clocks' ticks.
const TAB_HIDDEN_MS = 7_000;
// Two pages count the same seconds 0.98 s a tick, each from its own frame, and are read one after the other. On a slow
// staging host a page back with its fresh snapshot (applied, one 1005) counted 3 s behind the live one (17/10): 3 s, with
// a hidden tab of 7 s, still tells "a fresh snapshot" from "only woke up" by 4 s.
const COUNTDOWN_AGREES_WITHIN_S = 3;
const SNAPSHOT_APPLIED_WITHIN_MS = 5_000;
// Two pages are compared in one phase of a round: read again, this many times at most, when a session opened in between.
const PHASE_READS = 5;
// What follows a frame at once on the page — a snapshot's result where a page that was there shakes for 6 s, a popup
// shown on its answer, a window that has not heard the close: waited for this long, far under the shake.
const SOON_MS = 3_000;
// A window opened while the dice roll shows the seconds to the next session its snapshot gave: the paying time less the
// shake (6 s) at most, read a moment later.
const MID_SHAKE_WITHIN_S = 7;
const OTHER_SIDE = 'Mỗi phiên chỉ được đặt một cửa.';      // E8-c (TaiXiuMessages.OtherSide)
const BETTING_CLOSED = 'Đã hết thời gian đặt cược.';        // E8-a (TaiXiuMessages.BettingClosed)
const NOT_ENDED = 'Phiên chưa kết thúc';                    // TaiXiuMessageHandler.ts:130
// The session detail and the bet history share a budget: 5 at once, then one a second (TaiXiuCommands.Queries). Twelve
// presses in one turn of the page are seven over it at least, however much of it the walk before them left.
const QUERY_BURST = 5;
const RAPID_PRESSES = 12;
const OVERLAY_LIFTS_WITHIN_MS = 5_000;
const HISTORY_PAGE_ROWS = 6;                                // TaiXiuBetHistoryView.max_item
// The frames that tell a round (docs/HOP-DONG-TAI-XIU.md §3.2): held back from the fresh page, it knows snapshots only.
const NARRATED = [1002, 1003, 1004, 1008];
// The rollout of an upgrade builds what images it lacks: minutes, on the VPS.
const UPGRADE_ROLLOUT_TIMEOUT_MS = 45 * 60_000;

// The tab hidden the way the browser hides it — the engine's own Game._onHide: EVENT_HIDE, then pause() — and shown again
// (Game._onShow), as the login harness does it (login-flow.mjs hideTab). Killing the sockets is not it: the client would
// reconnect at once from a running engine, with no return of the tab and no lobby re-login.
// Then the page must be the live one's: `live` never left, and is held to the database by the round's own checks.
async function backFromHiddenTab(rec, t, live, device, name, awayMs) {
  const before = await t.tx(device.page);
  const snapshotsBefore = rec.received(device.pageId, 1005).length;
  // The snapshot's own mark on the page: every 1005 replaces the list of results (TaiXiuGameView.setCau).
  await device.page.evaluate(() => {
    window.__tx.view()._results.__txSeen = true;
    cc.game._onHide();
  });
  await t.sleep(awayMs);
  await device.page.evaluate(() => cc.game._onShow());
  const asked = (await t.waitForFrames(() => rec.received(device.pageId, 1005).length > snapshotsBefore, t.STEP_TIMEOUT_MS))
    && await t.waitFor(device.page, () => !window.__tx.overlayShown() && window.__tx.lobbyState().loggedIn, null, t.STEP_TIMEOUT_MS);
  rec.step(`${name}: the lobby logged in again and the minigame asked its snapshot (1005) on the wire`, asked,
    { snapshots: rec.received(device.pageId, 1005).length - snapshotsBefore, awayMs });
  const applied = await t.waitFor(device.page, () => window.__tx.view()._results.__txSeen !== true, null, SNAPSHOT_APPLIED_WITHIN_MS);
  // The two pages read in one phase: this one, the live one, this one again. A session that opened between two reads —
  // the tab that left between two rounds is back a few seconds before the next — is read again, not compared across.
  let mine = null;
  let theirs = null;
  for (let attempt = 0; attempt < PHASE_READS; attempt++) {
    mine = await t.tx(device.page);
    theirs = await t.tx(live.page);
    const again = await t.tx(device.page);
    if (again.sid === mine.sid && again.playing === mine.playing && theirs.sid === mine.sid && theirs.playing === mine.playing) break;
    await t.sleep(300);
  }
  const sameRound = mine.sid === theirs.sid && mine.playing === theirs.playing && mine.session === `#${mine.sid}`
    && mine.tai === theirs.tai && mine.xiu === theirs.xiu && mine.taiPlayers === theirs.taiPlayers && mine.xiuPlayers === theirs.xiuPlayers;
  // Its own bet: what it showed when it left, in the session it left — none yet in one that opened since.
  const ownBet = mine.sid === before.sid ? mine.ownTai === before.ownTai && mine.ownXiu === before.ownXiu : mine.ownTai === 0 && mine.ownXiu === 0;
  const samePhase = mine.playing
    ? mine.countdown !== null && theirs.countdown !== null && Math.abs(Number(mine.countdown) - Number(theirs.countdown)) <= COUNTDOWN_AGREES_WITHIN_S
    // One side lit, the live page's: in the prefab BOTH are (TaiXiuGameView before any round), which is no result.
    : mine.dice !== null && JSON.stringify(mine.dice) === JSON.stringify(theirs.dice) && ['tai', 'xiu'].includes(mine.sideLit) && mine.sideLit === theirs.sideLit;
  rec.step(`${name}: its window is the live page's with the fresh snapshot — session, phase, totals, players, its own bet, ${mine.playing ? 'the countdown' : 'the dice and the side lit'}`,
    applied && mine.opened && sameRound && ownBet && samePhase,
    { applied, mine, live: theirs, leftAt: { sid: before.sid, ownTai: before.ownTai, ownXiu: before.ownXiu }, snapshots: rec.received(device.pageId, 1005).length - snapshotsBefore });
}

// Round 1's close: B opens its window for the first time while A's dice still roll. The window's own subscription
// (TaiXiuGameView.show, the second 1005) is answered "result": the client shows it at once, with no shake — up to 6 s
// before the page that was there. Bets are frozen with the dice, so nothing can be made of it; it is what the client does.
async function openedMidShake(rec, cfg, t, a, b, round) {
  await t.waitForFrames(() => round.since(a, 1003).length > 0, t.STEP_TIMEOUT_MS);
  const snapshotsBefore = rec.received(b.pageId, 1005).length;
  await b.page.evaluate(() => window.__tx.open());
  const revealed = await t.waitFor(b.page, () => {
    const s = window.__tx.state();
    return s.opened && s.dice !== null && s.sideLit !== null;
  }, null, SOON_MS);
  const shown = await t.tx(b.page);
  // A's own reveal has not been made yet (its hooks: no call of the reveal since its bets).
  const stillRolling = (await t.heardOf(a.page)).reveals.length === 0;
  const closed = await t.waitForStatus(cfg, round.sid, 2);
  const total = closed.ok === true && closed.dice.every(Number.isInteger) ? t.sum(closed.dice) : null;
  // The seconds to the next session, as the snapshot gave them: the window was opened within the 6 s shake, so they are
  // the paying time less 7 s at most. Not "the label is on": in the prefab it is on, and reads "30".
  const paying = closed.ok === true ? closed.payMs / 1000 : null;
  const nextIn = shown.nextIn === null ? null : Number(shown.nextIn);
  const counting = paying !== null && Number.isInteger(nextIn) && nextIn <= paying && nextIn >= paying - MID_SHAKE_WITHIN_S;
  rec.step('round 1 player B: opened mid-shake, its window shows the result at once — the session, the dice, the side lit, the matched totals, the seconds to the next session, no win text — while player A\'s dice still roll',
    revealed && stillRolling && total !== null && rec.received(b.pageId, 1005).length > snapshotsBefore
      && shown.sid === round.sid && shown.session === `#${round.sid}` && shown.playing === false
      && JSON.stringify(shown.dice) === JSON.stringify(closed.dice) && shown.sideLit === (total > 10 ? 'tai' : 'xiu')
      && shown.tai === closed.matched && shown.xiu === closed.matched && counting && shown.shownResult === null,
    { shown, database: closed.ok === true ? { dice: closed.dice, matched: closed.matched, payingSeconds: paying } : closed, playerAStillRolling: stillRolling,
      snapshots: rec.received(b.pageId, 1005).length - snapshotsBefore, heardByB: await t.heardOf(b.page) });
}

// Round 2's close: B's link is slow — the close (1004) and the dice (1003) are on its wire, held back from its client.
// Its window still takes bets, its clock at "00" (the client never stops by itself, TaiXiuGameView.ts:472-479): the bet
// it places now reaches a server that has closed. A player on a slow link lives in this window for its latency; holding
// the two frames makes it wide enough to walk.
async function betAfterTheClose(rec, t, b, round) {
  // The step's own time, not SOON_MS: the frames stay held until this function releases them, so the state it waits for
  // stays once reached — waiting longer lets nothing through. On a slow staging host the client's clock reached "00" just
  // past 3 s after the close was held (17/10: playing, "00", 2 held, read right after the wait gave up).
  const stillBetting = await t.waitFor(b.page, () => {
    const s = window.__tx.state();
    return s.playing && s.countdown === '00' && window.__txNet.held() >= 1;
  }, null, t.STEP_TIMEOUT_MS);
  rec.step('round 2 player B: on a slow link the close has not reached its window — it still takes bets, its clock at "00"', stillBetting,
    { state: await t.tx(b.page), held: await b.page.evaluate(() => window.__txNet.held()), onTheWire: round.since(b, 1004).length });
  await t.refusedBet(rec, b, 'xiu', [t.CHIP.k10], 'round 2 player B: a bet at "00", after the close, refused', BETTING_CLOSED);
  // In order: the money, then the dice. Its reveal comes that much later than the settlement waited for (V12 is not
  // asserted on this device in this round: playRound's lateReveal).
  const handedOver = await b.page.evaluate(() => window.__txNet.release());
  console.log(`NOTE round 2 player B: ${handedOver} held frame(s) handed over`);
}

// The statistics popup on device (round 4, betting open): "Thống kê" asks the session before the one playing, the arrows
// the ones around it. Each shown session is compared with the database's round; then the arrows are pressed faster than
// the budget refills.
async function statistics(rec, cfg, t, device, sid) {
  const page = device.page;
  const detailOf = () => page.evaluate(() => window.__tx.detail());
  const frames = () => ({ sent: rec.sent(device.pageId, 1007).length, received: rec.received(device.pageId, 1007).length });
  // The answers that say "not ended" (ended: false), counted on the wire in either codec (taixiu-flow.mjs attach).
  const notEnded = () => rec.received(device.pageId, 1007).filter((frame) => frame.notEnded).length;
  // One press, as the player's: answered on the wire, the overlay down and the arrows back. What the popup shows then.
  const press = async (button, onView) => {
    const before = frames();
    await page.evaluate(({ b, popup }) => {
      const target = popup ? window.__tx.component('TaiXiuSessionAnalyticsView') : window.__tx.view();
      target[b].node.emit('click', target[b]);
    }, { b: button, popup: !onView });
    const answered = await t.waitForFrames(() => frames().sent === before.sent + 1 && frames().received === before.received + 1, t.STEP_TIMEOUT_MS);
    const lifted = await t.waitFor(page, () => {
      const d = window.__tx.detail();
      return !window.__tx.overlayShown() && (d === null || d.arrows);
    }, null, OVERLAY_LIFTS_WITHIN_MS);
    return { answered, lifted, detail: await detailOf() };
  };
  const shownAs = async (pressed, want, what) => {
    // The popup itself is loaded on its first answer (TaiXiuGameView.loadTaiXiuSessionAnalytics: a prefab fetched and
    // instantiated — seconds on a page short of CPU): shown some time after the overlay lifted. Waited for, then read
    // once: the session asked for is the only one this press can bring.
    if (await t.waitFor(page, (sid) => {
      const d = window.__tx.detail();
      return d !== null && d.sid === sid;
    }, want, t.STEP_TIMEOUT_MS)) pressed.detail = await detailOf();
    const round = await t.hostHook(cfg, { op: 'taixiu-round', sid: want });
    rec.step(`statistics: ${what} shows session ${want} as the database holds it — dice, sum, side lit, every bet's name, amount and refund`,
      pressed.answered && pressed.lifted && t.detailMatches(pressed.detail, round),
      { answered: pressed.answered, lifted: pressed.lifted, shown: pressed.detail,
        database: round.ok === true ? { sid: round.sid, status: round.status, dice: round.dice, bets: round.bets.map(({ username, ...bet }) => bet) } : round });
  };

  // The walk: five requests, the budget's burst.
  await shownAs(await press('btn_session_analytics', true), sid - 1, '"Thống kê"');
  await shownAs(await press('btn_prev_session'), sid - 2, '"<"');
  await shownAs(await press('btn_prev_session'), sid - 3, 'a second "<"');
  await shownAs(await press('btn_next_session'), sid - 2, '">"');
  await shownAs(await press('btn_next_session'), sid - 1, 'a second ">"');

  // A request the server will not serve is answered all the same, and the answer alone lifts the overlay (V14). First
  // one by itself, whatever the budget holds: ">" from the last finished session asks for the one still playing.
  const stayedOn = (await detailOf())?.sid ?? null;
  const refusedBefore = notEnded();
  const lone = await press('btn_next_session');
  const told = await t.waitFor(page, (words) => window.__tx.toast() === words, NOT_ENDED, SOON_MS);
  rec.step(`statistics: ">" onto the session still playing — answered "not ended" on the wire, its overlay lifted, the arrows back, the session shown stayed, the player told "${NOT_ENDED}"`,
    lone.answered && lone.lifted && notEnded() === refusedBefore + 1 && stayedOn === sid - 1 && lone.detail?.sid === stayedOn && told,
    { answered: lone.answered, lifted: lone.lifted, notEndedOnTheWire: notEnded() - refusedBefore, shownBefore: stayedOn,
      shown: lone.detail && { sid: lone.detail.sid, arrows: lone.detail.arrows },
      toast: await page.evaluate(() => ({ last: window.__tx.toast(), onScreen: window.__tx.toastShown() })), overlay: await page.evaluate(() => window.__tx.overlayShown()) });

  // Then faster than the budget refills: RAPID_PRESSES presses of "<" in ONE turn of the page. Pressed one after the
  // other, each waited for, a page short of CPU spaces them a second apart and never leaves the budget — on staging's
  // Chromium a press and its reads take that long. Every request must be answered on the wire; those past the budget say
  // "not ended"; and when the last answer is in, the overlay is down and the arrows are back.
  const before = frames();
  const refusedAt = notEnded();
  await page.evaluate((presses) => {
    const popup = window.__tx.component('TaiXiuSessionAnalyticsView');
    for (let i = 0; i < presses; i++) popup.btn_prev_session.node.emit('click', popup.btn_prev_session);
  }, RAPID_PRESSES);
  const burst = () => ({ sent: frames().sent - before.sent, received: frames().received - before.received });
  const answered = await t.waitForFrames(() => burst().sent === RAPID_PRESSES && burst().received === RAPID_PRESSES, t.STEP_TIMEOUT_MS);
  const lifted = await t.waitFor(page, () => {
    const d = window.__tx.detail();
    return !window.__tx.overlayShown() && d !== null && d.arrows;
  }, null, OVERLAY_LIFTS_WITHIN_MS);
  const after = await detailOf();
  const refused = notEnded() - refusedAt;
  const served = RAPID_PRESSES - refused;
  const seen = { ...burst(), notEndedOnTheWire: refused, served, lifted, shownBefore: stayedOn, shown: after && { sid: after.sid, arrows: after.arrows },
    overlay: await page.evaluate(() => window.__tx.overlayShown()) };
  rec.step(`statistics: pressed faster than the budget (${RAPID_PRESSES} presses of "<" in one turn of the page; the budget is ${QUERY_BURST} at once, one a second) — every one answered on the wire, the overlay lifted, the arrows back`,
    answered && lifted, seen);
  // Every press asked for the session before the one shown: a press served brought it, none served left the popup where it was.
  rec.step('statistics: some of those presses were over the budget — answered "not ended" on the wire, and the session shown is the one the served presses asked for',
    answered && refused >= 1 && after?.sid === (served >= 1 ? stayedOn - 1 : stayedOn), seen);
  await page.evaluate(() => window.__tx.close('TaiXiuSessionAnalyticsView'));
}

// A fresh page told "waiting" (coverage map A6): B's page is loaded anew — it logs in by itself — with every snapshot
// rewritten to gS 1 and the round's frames held back, as on a server whose round stands still (a close pending, a round
// refunded, no driver). The client's branch for it is empty (TaiXiuGameView.ts:409): the page keeps what its prefab
// carries. What the code implies is asserted; what the labels read is recorded in facts and photographed, for the owner.
async function freshPageToldWaiting(rec, cfg, t, a, b, facts, lastPlayed) {
  // In a session nobody bets in: its totals are 0 from its 1002 on, on any page, whenever the fresh one is ready. Reloaded
  // while the last round still paid, its snapshot would carry that round's matched totals — and the next 1002, held back
  // from it, would zero the live page's alone.
  const idle = await t.waitFor(a.page, (sid) => {
    const s = window.__tx.state();
    return s.playing && s.sid > sid;
  }, lastPlayed, t.ROUND_TIMEOUT_MS);
  console.log(`NOTE fresh page: ${idle ? `session ${(await t.tx(a.page)).sid} is open, nobody bets in it` : 'no new session opened in time'}`);
  await b.page.evaluate((narrated) => window.__txNet.persist({ hold: narrated, phase: 1 }), NARRATED);
  await b.page.reload({ waitUntil: 'commit', timeout: t.BOOT_TIMEOUT_MS });
  if (!rec.step('fresh page (player B, reloaded): logged in by itself, its minigame login told "waiting"', await t.waitFor(b.page, (name) => {
    const s = window.__tx && window.__tx.lobbyState();
    return Boolean(s && s.loggedIn && s.name === name && window.__tx.miniGames() && window.__tx.view() && window.__txNet.rewritten() >= 1);
  }, cfg.b.displayName, t.BOOT_TIMEOUT_MS), await t.lobbyOf(b.page))) return false;
  // A new document: the harness's hooks went with the old one.
  await t.hookUp(rec, b, 'fresh page (player B, reloaded)');
  const liveBefore = await t.tx(a.page);
  await b.page.evaluate(() => window.__tx.open());
  const opened = await t.waitFor(b.page, () => window.__tx.state().opened && window.__txNet.rewritten() >= 2, null, t.STEP_TIMEOUT_MS);
  const shown = await t.tx(b.page);
  const live = await t.tx(a.page);
  const shot = path.join(cfg.artifactsDir, 'a6-fresh-page-told-waiting.png');
  await b.page.screenshot({ path: shot });
  facts.freshPageToldWaiting = { shown, screenshot: path.basename(shot) };
  // Its own bet in the session the snapshot names, as the database holds it: the stake while betting is open, what
  // balancing left of it once closed — the snapshot's `b`, which every phase applies (TaiXiuGameView.ts:418).
  const session = await t.hostHook(cfg, { op: 'taixiu-round', sid: shown.sid });
  const mine = session.ok === true ? session.positions.find((p) => p.username === cfg.b.username) ?? null : null;
  const own = mine === null ? 0 : mine.stake - (mine.refund ?? 0);
  rec.step('fresh page: told "waiting" by both its snapshots, its window is open on the live session — taking no bet, the totals the live page\'s, its own bet the database\'s, the session label not that session\'s (the prefab\'s own)',
    opened && session.ok === true && shown.playing === false && (shown.sid === liveBefore.sid || shown.sid === live.sid)
      && shown.tai === live.tai && shown.xiu === live.xiu && shown.session !== `#${shown.sid}`
      && shown.ownTai === (mine !== null && mine.side === 1 ? own : 0) && shown.ownXiu === (mine !== null && mine.side === 2 ? own : 0),
    { shown, live: { sid: live.sid, tai: live.tai, xiu: live.xiu }, own: mine && { side: mine.side, stake: mine.stake, refund: mine.refund },
      screenshot: path.basename(shot) });
  // The server tells again; the frames held meanwhile are of rounds gone by, and are not replayed.
  const dropped = await b.page.evaluate(() => {
    window.__txNet.persist(null);
    window.__txNet.snapshotPhase(null);
    return window.__txNet.drop();
  });
  console.log(`NOTE fresh page: ${dropped} narrated frame(s) had been held back`);
  return true;
}

// The bet history's pages: more sessions than a page holds, each as the database holds it, and the next button turning
// to the second page (TaiXiuBetHistoryView.ts:76-83 — a count that is a multiple of six never reaches its last page:
// docs/HOP-DONG-TAI-XIU.md §8; seven sessions do).
async function historyPages(rec, cfg, t, device, player, played) {
  const page = device.page;
  const want = t.historyOf(player, played);
  const titles = (rows, from) => rows.map((_, i) => (want[from + i] ? `#${want[from + i].sid}` : null));
  await page.evaluate(() => window.__tx.press('btn_bet_history'));
  const listed = await t.waitFor(page, (count) => {
    const h = window.__tx.history();
    return h !== null && h.bets.length === count && !window.__tx.overlayShown();
  }, want.length, t.STEP_TIMEOUT_MS);
  const first = await page.evaluate(() => window.__tx.history());
  rec.step(`bet history: ${want.length} sessions, newest first, each as the database holds it — side, dice, stake, refund, payout; page 1 shows the first ${HISTORY_PAGE_ROWS}`,
    listed && want.length > HISTORY_PAGE_ROWS && first.page === 1 && first.pageLabel === '1' && JSON.stringify(first.bets) === JSON.stringify(want)
      && first.titles.length === HISTORY_PAGE_ROWS && JSON.stringify(first.titles) === JSON.stringify(titles(first.titles, 0)),
    { shown: first, database: want });
  if (cfg.mutation === 'history-next-dead') {
    await page.evaluate(() => window.__tx.component('TaiXiuBetHistoryView').btn_next.node.off('click'));
  }
  await page.evaluate(() => {
    const v = window.__tx.component('TaiXiuBetHistoryView');
    v.btn_next.node.emit('click', v.btn_next);
  });
  const turned = await t.waitFor(page, () => window.__tx.history().page === 2, null, OVERLAY_LIFTS_WITHIN_MS);
  const second = await page.evaluate(() => window.__tx.history());
  rec.step('bet history: page 2 — the next button turns the page, the oldest session(s) on it, the rows after them empty',
    turned && second.pageLabel === '2' && JSON.stringify(second.titles) === JSON.stringify(titles(second.titles, HISTORY_PAGE_ROWS)),
    { shown: { page: second.page, pageLabel: second.pageLabel, titles: second.titles }, expected: titles(second.titles, HISTORY_PAGE_ROWS) });
  await page.evaluate(() => window.__tx.close('TaiXiuBetHistoryView'));
}

// Every player's balance: the ledger's, what the lobby of a page still alive shows, and what the rules leave of the
// sign-up grant over the rounds it bet in.
async function ledgerAgainstTheRules(rec, cfg, t, devices, played) {
  const players = devices.map((device) => device.player);
  const balances = await t.hostHook(cfg, { op: 'taixiu-balances', usernames: players.map((p) => p.username) });
  const shown = {};
  for (const device of devices) shown[device.player.username] = (await t.lobbyOf(device.page)).gold;
  const byRules = Object.fromEntries(players.map((player) => [player.username, t.SIGNUP_GRANT + t.sum(played.map(({ round, expected }) => {
    const stored = round.positions.find((position) => position.username === player.username);
    if (!stored) return 0;
    const p = expected.players.get(stored.player);
    return p.refund + p.payout - p.stake;
  }))]));
  rec.step('the ledger holds what each lobby shows, and what the rules leave of the sign-up grant',
    balances.ok === true && players.every((p) => balances.balances[p.username] === shown[p.username] && balances.balances[p.username] === byRules[p.username]),
    { ledger: balances, shown, byRules });
}

export async function runFlows(browser, cfg, rec, facts, t) {
  const { CHIP } = t;
  const a = await t.arrive(browser, rec, cfg, cfg.a, 'player A');
  if (!a) return;
  // B's device carries the link's controls; its window stays closed until round 1's dice roll.
  const b = await t.arrive(browser, rec, cfg, cfg.b, 'player B', { open: false, controls: true });
  if (!b) return;
  const played = [];
  const play = async (plan) => {
    const round = await t.playRound(rec, cfg, plan);
    if (round) played.push(round);
    return round;
  };

  // Round 1: 10,000 twice on Tài, the other side refused, nobody against it — both bets refunded whole.
  if (!(await play({
    label: 'round 1',
    bets: [{ device: a, side: 'tai', chips: [CHIP.k10] }, { device: a, side: 'tai', chips: [CHIP.k10] }],
    during: () => t.refusedBet(rec, a, 'xiu', [CHIP.k10], 'round 1 player A: the other side refused', OTHER_SIDE),
    atClose: (round) => openedMidShake(rec, cfg, t, a, b, round),
  }))) return;

  // Round 2: equal sides; B's link slow at the close.
  if (!(await play({
    label: 'round 2',
    bets: [{ device: a, side: 'tai', chips: [CHIP.k10, CHIP.k10] }, { device: b, side: 'xiu', chips: [CHIP.k10, CHIP.k10] }],
    during: () => b.page.evaluate(() => window.__txNet.hold([1004, 1003])),
    atClose: (round) => betAfterTheClose(rec, t, b, round),
    lateReveal: [b],
  }))) return;

  // Round 3: B's 30,000 against A's 10,000 (B refunded 20,000); B's tab hidden while betting.
  if (!(await play({
    label: 'round 3',
    bets: [{ device: a, side: 'xiu', chips: [CHIP.k10] }, { device: b, side: 'tai', chips: [CHIP.k10, CHIP.k10, CHIP.k10] }],
    during: () => backFromHiddenTab(rec, t, a, b, 'round 3 player B: back from a hidden tab', TAB_HIDDEN_MS),
  }))) return;

  // Round 4: the statistics while betting; B's tab away between the reveal and the next session.
  if (!(await play({
    label: 'round 4',
    bets: [{ device: a, side: 'tai', chips: [CHIP.k10] }, { device: b, side: 'xiu', chips: [CHIP.k10] }],
    during: (round) => statistics(rec, cfg, t, a, round.sid),
    afterReveal: () => backFromHiddenTab(rec, t, a, b, 'round 4 player B: back from a hidden tab between rounds', TAB_AWAY_MS),
  }))) return;

  // Round 5: A's 30,000 in one bet against B's 10,000 (A refunded 20,000 of it).
  if (!(await play({
    label: 'round 5',
    bets: [{ device: a, side: 'tai', chips: [CHIP.k10, CHIP.k10, CHIP.k10] }, { device: b, side: 'xiu', chips: [CHIP.k10] }],
  }))) return;

  if (!(await freshPageToldWaiting(rec, cfg, t, a, b, facts, played.at(-1).sid))) return;

  // Round 6: the next 1002 puts the fresh page right — the session's number, the countdown — and it bets.
  if (!(await play({
    label: 'round 6',
    bets: [{ device: a, side: 'xiu', chips: [CHIP.k10] }, { device: b, side: 'tai', chips: [CHIP.k10] }],
    during: async (round) => {
      const shown = await t.tx(b.page);
      const live = await t.tx(a.page);
      // Its countdown is the live page's, to the tick — not merely "a label that is on": the prefab's is, and reads "16".
      const counting = shown.countdown !== null && live.countdown !== null
        && Math.abs(Number(shown.countdown) - Number(live.countdown)) <= COUNTDOWN_AGREES_WITHIN_S;
      rec.step('fresh page: the next 1002 put it right — the session\'s number on its label, its countdown running, its bet taken',
        shown.session === `#${round.sid}` && shown.playing && counting && shown.ownTai === 10_000,
        { shown, liveCountdown: live.countdown });
    },
  }))) return;

  // Round 7: a seventh settled round for A.
  if (!(await play({
    label: 'round 7',
    bets: [{ device: a, side: 'tai', chips: [CHIP.k10] }, { device: b, side: 'xiu', chips: [CHIP.k10, CHIP.k10] }],
  }))) return;
  facts.sessions = played.map((round) => round.sid);

  await historyPages(rec, cfg, t, a, cfg.a, played);
  await ledgerAgainstTheRules(rec, cfg, t, [a, b], played);
  facts.reachedEnd = true;
}

export async function runUpgrade(browser, cfg, rec, facts, t) {
  const { CHIP } = t;
  const lobbySocket = cfg.codec === 'json' ? '/ws/cardgame-json' : '/ws/cardgame';
  // Before: the stack as production runs it. The old server may not serve Tài Xỉu at all: the lobby alone is asked of it.
  const a = await t.arrive(browser, rec, cfg, cfg.a, 'player A (before the upgrade)', { open: false, subscribed: false });
  if (!a) return;
  a.label = 'player A';
  const socketsBefore = rec.sockets.length;
  const from = rec.now();
  const rolled = await t.hostHook(cfg, { op: 'upgrade-rollout' }, UPGRADE_ROLLOUT_TIMEOUT_MS);
  rec.rolloutWindow = [from, rec.now()];
  facts.upgrade = { rolloutMs: rec.now() - from, gamehostSwitched: rolled.switched ?? null };
  if (!rec.step('upgrade: this commit rolled out under the logged-in player — the host\'s own rollout: the migrator, then the gamehost\'s colours',
    rolled.ok === true, rolled)) return;

  // After: the page never reloaded. A gamehost that changed closed its sockets (1012) and the client reconnected.
  const opened = () => rec.sockets.slice(socketsBefore).filter((socket) => socket.page === a.pageId);
  if (rolled.switched === true) {
    rec.step('upgrade: the gamehost changed colour — the page reconnected on both sockets',
      await t.waitForFrames(() => opened().some((s) => s.path === lobbySocket) && opened().some((s) => s.path === cfg.miniSocket), t.STEP_TIMEOUT_MS),
      opened().map((s) => s.path));
  }
  const balances = await t.hostHook(cfg, { op: 'taixiu-balances', usernames: [cfg.a.username] });
  rec.step('upgrade: the player is still logged in, its lobby showing what the migrated ledger holds — the sign-up grant',
    (await t.waitFor(a.page, ({ name, grant }) => {
      const s = window.__tx.lobbyState();
      return s.loggedIn && s.name === name && s.gold === grant && !window.__tx.overlayShown();
    }, { name: cfg.a.displayName, grant: t.SIGNUP_GRANT }, t.STEP_TIMEOUT_MS)) && balances.ok === true && balances.balances[cfg.a.username] === t.SIGNUP_GRANT,
    { lobby: await t.lobbyOf(a.page), ledger: balances });
  if (!(await t.openWindow(rec, a))) return;

  // A player of after the upgrade against the one of before it: a whole round on the new server, held to the rules.
  const b = await t.arrive(browser, rec, cfg, cfg.b, 'player B');
  if (!b) return;
  const round = await t.playRound(rec, cfg, { label: 'round 1', bets: [
    { device: a, side: 'tai', chips: [CHIP.k50, CHIP.k10] }, { device: b, side: 'xiu', chips: [CHIP.k50] }] });
  if (!round) return;
  facts.sessions = [round.sid];
  await ledgerAgainstTheRules(rec, cfg, t, [a, b], [round]);
  facts.reachedEnd = true;
}
