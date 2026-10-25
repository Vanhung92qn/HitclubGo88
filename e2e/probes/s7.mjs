// S7 (docs/THIET-KE-P6.md §5.8, §5.9, §5.16, §7, §9): the host that holds the table dies in the middle of a round. What
// does the page show, on which scene, for how long; closed 1012 before [1,true], in what rhythm does the client try
// again; does cmd 100 without lr send it back to the table list; and can the notice that comes as cmd 1 on the next
// LOBBY login be read for 2 s there?
// The stub plays the design's chain: at T0 the seat's socket is cut with no close frame; until the "recovery" is done
// every socket opened on the slot's path is closed 1012 at once (or refused 503, or its LogIn kept waiting — the
// variants); then the slot answers LogIn with cmd 100 WITHOUT lr, and the lobby's path hands the notice over.
// Control: the notice handed over on the SLOT's path, at the table.
// The waits are the client's own: a quick reconnect 0.5-2.5 s after a drop, then its ping loop — 5 s + 5 s.
import { card, frames } from '../stub/tienlen-world.mjs';
import { sceneTrail, sleep, spansWhere, toastReadable } from './lib.mjs';

const H = { uid: 'h1', dn: 'chuban01' };
const NOTICE = 'Ván vừa rồi đã bị huỷ do sự cố máy chủ. Tiền của bạn đã được hoàn lại đầy đủ.';
const TOAST_MS = 2500;

export default {
  id: 'S7',
  title: 'the host dies mid-round: what the page shows, the rhythm of its retries, cmd 100 without lr, and the notice on the next lobby login',
  async run(s) {
    const world = s.world;
    const arrange = (w) => { w.join(H); };
    const midRound = async (page, player) => {
      await s.ready(page);
      await s.deal(page, player, { first: H.uid });
      world.play(H.uid, [card(9, 3)], player.uid);
      await s.waitTable(page, (tt) => tt.onTable.length === 1 && tt.buttons.play);
    };
    // The host dies at T0; `mode` is what the slot's path answers until `recoverAfterMs`; then the table is gone, the notice
    // waits for the player (on the lobby's path, or — the control — it is sent on the slot's path), and the slot serves.
    const outage = async (page, player, { mode, recoverAfterMs, noticeOn = 'lobby', label, tapDuring = false }) => {
      const me = player.uid;
      const seq = await s.seq(page);
      const from = world.front.wire.length;
      const socketsBefore = (await s.sockets(page)).length;
      const t0 = Date.now();
      world.table.seat(me).bound.cut();
      world.setSlot(1, mode);
      await sleep(4000);
      const during = await s.look(page);
      await s.shot(page, `${label}-during`);
      let tapped = null;
      if (tapDuring) {
        // The player plays on, not knowing: the 10 of clubs on the 9 of hearts, then ĐÁNH BÀI.
        await s.tap(page, 'card', card(10, 1));
        await sleep(250);
        const playUp = await s.tap(page, 'play');
        await sleep(700);
        const after = await s.look(page);
        tapped = { playUp, sent: world.front.wire.slice(from).filter((w) => w.direction === 'in' && w.frame?.[0] === 5).length, toast: after.toast?.on ? after.toast.text : null,
          popup: after.popup, hand: after.table?.hand.length ?? null, buttons: after.table?.buttons ?? null };
      }
      await sleep(Math.max(0, t0 + recoverAfterMs - Date.now()));
      world.resetTable();
      if (noticeOn === 'lobby') world.notice(me, NOTICE);
      if (noticeOn === 'slot') {
        world.script.onLogIn = (connection) => {
          if (connection.slot === 0) return false;
          world.script.onLogIn = null;
          connection.send(frames.logInAccepted());
          connection.send(frames.userInfo(connection.player, null));
          connection.send(frames.news());
          connection.send(frames.error(NOTICE));
          return true;
        };
      }
      world.setSlot(1, 'serve');
      const answered = await world.until((w) => w.direction === 'out' && w.path === s.socketPath(1) && w.frame?.[1]?.cmd === 100, 45_000, 'cmd 100 on the slot after the recovery', from);
      await s.waitFor(page, () => window.__p6.look().scene === 'scene_tableView', null, 20_000);
      if (noticeOn !== 'none') await s.waitFor(page, (text) => { const t = window.__p6.toast(); return Boolean(t && t.on && t.text === text); }, NOTICE, 10_000);
      await sleep(900);
      await s.shot(page, `${label}-after`);
      await sleep(TOAST_MS + 600);
      await s.atList(page);
      const endAt = Date.now();
      const wire = world.front.wire.slice(from);
      const samples = await s.samples(page, t0);
      const trail = sceneTrail(samples);
      const list = trail.find((x) => x.scene === 'scene_tableView');
      const pageSockets = (await s.sockets(page)).slice(socketsBefore).filter((x) => x.path === s.socketPath(1));
      // Every opening the client asked of the slot's path since T0: when, and how it ended for the page.
      const attempts = pageSockets.map((x) => ({ askedAfterMs: x.askedAt - t0, opened: x.openedAt !== null, code: x.code, closedAfterMs: x.closedAt ? x.closedAt - t0 : null }));
      const lobbyLogIn = wire.find((w) => w.direction === 'in' && w.frame?.[0] === 1 && w.path === s.socketPath(0));
      const calls = await s.calls(page, seq);
      return {
        during: { scene: during.scene, overlay: during.overlay, state: during.table?.state ?? null, hand: during.table?.hand.length ?? null, toast: during.toast?.on ? during.toast.text : null,
          myClock: during.table?.me.clock ?? null, buttons: during.table?.buttons ?? null },
        tapped,
        attempts, gapsMs: attempts.slice(1).map((a, i) => a.askedAfterMs - attempts[i].askedAfterMs),
        answeredAfterMs: answered.atMs - t0,
        leftTableAfterMs: (calls.find((c) => c.fn === 'TienLenFullScreenGameView.backToTableList')?.at ?? NaN) - t0,
        listAfterMs: list ? list.at - t0 : null,
        lobbyLogInAfterMs: lobbyLogIn ? lobbyLogIn.atMs - t0 : null,
        notice: toastReadable(samples, NOTICE, endAt),
        noticeAfterMs: (toastReadable(samples, NOTICE, endAt).firstOnAt ?? NaN) - t0,
        overlayMs: spansWhere(samples, (x) => x.overlay === true, endAt).map((span) => ({ fromMs: span.from - t0, ms: span.ms, scene: span.scene })),
        scenes: trail.map((x) => x.scene),
        sentToMinigame: world.front.wire.slice(from).filter((w) => w.direction === 'in' && w.path.startsWith('/ws/minigame') && w.frame?.[0] === 1).length,
        blankTableMs: (() => {
          const cleared = calls.find((c) => c.fn === 'TienLenFullScreenGameView.initUI');
          return cleared && list ? list.at - cleared.at : null;
        })(),
      };
    };
    const brief = (got) => ({ during: got.during, ...(got.tapped ? { tapped: got.tapped } : {}), attempts: got.attempts, gapsMs: got.gapsMs, answeredAfterMs: got.answeredAfterMs, leftTableAfterMs: got.leftTableAfterMs,
      listAfterMs: got.listAfterMs, lobbyLogInAfterMs: got.lobbyLogInAfterMs, noticeAfterMs: got.noticeAfterMs, noticeReadableMs: got.notice.readableMs, noticeOnScreenMs: got.notice.onScreenMs,
      noticeReadOn: got.notice.scenes, overlayMs: got.overlayMs, blankTableMs: got.blankTableMs, scenes: got.scenes });

    // ---- 1. the design's chain: 1012 at once, recovery done 8 s after the death ----------------------------------------------
    arrange(world);
    const { page, player } = await s.playerAtTable({ seats: 2 });
    await midRound(page, player);
    let got = await outage(page, player, { mode: 'close-1012', recoverAfterMs: 8000, label: '1-1012', tapDuring: true });
    s.measure('S7.1 closed 1012 at once, recovery after 8 s', brief(got));
    s.check('1: while the slot is down the page stays on the table\'s scene, the round as it was (PLAYING, 13 cards)', got.during.scene === 'tlmn' && got.during.state === 'PLAYING' && got.during.hand === 13, got.during);
    s.check('1: no word and no overlay that stays (it blinks for under 0.2 s at a retry): the table looks alive — my countdown runs, ĐÁNH BÀI is up — and a card played then is dropped in silence (nothing sent, no toast, the card still in hand)',
      !got.during.overlay && got.during.toast === null && got.during.myClock === true && got.during.buttons.play && got.overlayMs.every((o) => o.ms < 200)
        && got.tapped.playUp && got.tapped.sent === 0 && got.tapped.toast === null && got.tapped.hand === 13, { during: got.during, tapped: got.tapped, overlayMs: got.overlayMs });
    s.check('1: ONE quick retry on the slot\'s own path 0.5-2.5 s after the death, read by the page as closed 1012; the next retry 10 s after it',
      got.attempts.length === 2 && got.attempts[0].askedAfterMs >= 450 && got.attempts[0].askedAfterMs <= 2900 && got.attempts[0].code === 1012
        && got.gapsMs[0] >= 9500 && got.gapsMs[0] <= 11000, { attempts: got.attempts, gapsMs: got.gapsMs });
    s.check('1: answered [1,true] and cmd 100 without lr, the client leaves the table for the table list and logs in on the lobby\'s path',
      got.scenes.join() === 'tlmn,scene_tableView' && got.leftTableAfterMs >= got.answeredAfterMs && got.lobbyLogInAfterMs > got.answeredAfterMs, { scenes: got.scenes, answeredAfterMs: got.answeredAfterMs, lobbyLogInAfterMs: got.lobbyLogInAfterMs });
    s.check('1: the notice (cmd 1 after the lobby login\'s 100 and 104) is a toast on the table list, readable for 2 s (between 1900 and 2600 ms)',
      got.notice.readableMs >= 1900 && got.notice.readableMs <= 2600 && got.notice.scenes.join() === 'scene_tableView' && got.notice.onScenes.join() === 'scene_tableView', got.notice);
    s.check('1: the player is back on the table list between 10 and 16 s after the death', got.listAfterMs >= 10_000 && got.listAfterMs <= 16_000, { listAfterMs: got.listAfterMs });

    // ---- 2. the rhythm, over a longer outage: closed 1012 for 26 s ------------------------------------------------------------
    await s.seatAgain(page, player, arrange, { seats: 2 });
    await midRound(page, player);
    got = await outage(page, player, { mode: 'close-1012', recoverAfterMs: 26_000, label: '2-1012-long' });
    s.measure('S7.2 closed 1012 at once for 26 s', brief(got));
    s.check('2: closed 1012 before [1,true] every time, the client retries the same path every 10 s after its one quick retry (gaps between 9500 and 11000 ms)',
      got.attempts.length === 4 && got.attempts.slice(0, 3).every((a) => a.code === 1012) && got.gapsMs.every((g) => g >= 9500 && g <= 11000), { attempts: got.attempts, gapsMs: got.gapsMs });
    s.check('2: the notice is readable on the table list for 2 s again', got.notice.readableMs >= 1900 && got.notice.scenes.join() === 'scene_tableView', got.notice);

    // ---- 3. the variant "503 before the upgrade" ------------------------------------------------------------------------------
    await s.seatAgain(page, player, arrange, { seats: 2 });
    await midRound(page, player);
    got = await outage(page, player, { mode: 'refuse-503', recoverAfterMs: 16_000, label: '3-503' });
    s.measure('S7.3 refused 503 before the upgrade for 16 s', brief(got));
    s.check('3: refused 503, the page reads 1006 and the client keeps the same rhythm (one quick retry, then every 10 s)',
      got.attempts.length === 3 && got.attempts.slice(0, 2).every((a) => a.code === 1006 && !a.opened) && got.gapsMs.every((g) => g >= 9500 && g <= 11000), { attempts: got.attempts, gapsMs: got.gapsMs });

    // ---- 4. the variant "the LogIn kept waiting" -------------------------------------------------------------------------------
    await s.seatAgain(page, player, arrange, { seats: 2 });
    await midRound(page, player);
    got = await outage(page, player, { mode: 'hold-login', recoverAfterMs: 8000, label: '4-hold' });
    s.measure('S7.4 the LogIn kept waiting, recovery after 8 s', brief(got));
    s.check('4: the quick retry\'s socket stays open through the wait (its pings are answered) and is the one answered when the slot serves: one attempt, answered right at the recovery',
      got.attempts.length === 1 && got.attempts[0].opened && got.answeredAfterMs >= 8000 && got.answeredAfterMs <= 8600, { attempts: got.attempts, answeredAfterMs: got.answeredAfterMs });
    s.check('4: the player is back on the table list within 14 s of the death, the notice readable for 2 s', got.listAfterMs <= 14_000 && got.notice.readableMs >= 1900 && got.notice.scenes.join() === 'scene_tableView',
      { listAfterMs: got.listAfterMs, notice: got.notice });

    // ---- 4b. …and kept waiting much longer: does the client give up, or open more sockets? ---------------------------------------
    await s.seatAgain(page, player, arrange, { seats: 2 });
    await midRound(page, player);
    got = await outage(page, player, { mode: 'hold-login', recoverAfterMs: 26_000, label: '4b-hold-long' });
    s.measure('S7.4b the LogIn kept waiting, recovery after 26 s', brief(got));
    s.check('4b: kept waiting for 26 s the client opens no other socket and does not give up: ONE attempt, open all along, answered right at the recovery',
      got.attempts.length === 1 && got.attempts[0].opened && got.answeredAfterMs >= 26_000 && got.answeredAfterMs <= 26_600 && got.notice.readableMs >= 1900,
      { attempts: got.attempts, answeredAfterMs: got.answeredAfterMs, listAfterMs: got.listAfterMs });

    // ---- control: the notice on the SLOT's path, right after cmd 100 without lr -------------------------------------------------
    await s.seatAgain(page, player, arrange, { seats: 2 });
    await midRound(page, player);
    got = await outage(page, player, { mode: 'close-1012', recoverAfterMs: 3500, noticeOn: 'slot', label: 'control-slot' });
    s.measure('S7.control the notice sent on the slot\'s path', brief(got));
    // How long it lives there is how long the client takes to change scene (0.9-3.5 s when recorded): nothing to rely on.
    s.check('control (the notice as cmd 1 on the slot\'s path): it is a toast over the emptied TABLE, gone with the change of scene — never shown on the table list',
      got.notice.onScenes.join() === 'tlmn' && !got.notice.scenes.includes('scene_tableView'), got.notice);

    // ---- the fallback: the notice as the mgs of the player's first cmd 313 --------------------------------------------------------
    world.script.onLobbyCommand = (connection, body) => {
      if (body.cmd !== 313) return false;
      world.script.onLobbyCommand = null;
      connection.send(frames.noRoom(313, NOTICE));
      return true;
    };
    const tappedAt = Date.now();
    await s.tapTile(page, { seats: 2 });
    await s.waitFor(page, (text) => { const t = window.__p6.toast(); return Boolean(t && t.on && t.text === text); }, NOTICE, 10_000);
    await sleep(TOAST_MS + 700);
    const fallback = toastReadable(await s.samples(page, tappedAt), NOTICE, Date.now());
    const look = await s.look(page);
    s.measure('S7.fallback the notice as the mgs of the first cmd 313', { readableMs: fallback.readableMs, onScreenMs: fallback.onScreenMs, readOn: fallback.scenes });
    s.check('the fallback (cmd 313 answered with mgs): a toast on the table list, readable for 2 s, the overlay down, nothing else sent',
      fallback.readableMs >= 1900 && fallback.scenes.join() === 'scene_tableView' && !look.overlay && look.scene === 'scene_tableView', { fallback, overlay: look.overlay });
  },
};
