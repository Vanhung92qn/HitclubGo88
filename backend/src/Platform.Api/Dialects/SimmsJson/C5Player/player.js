// The C5 tables' video page (docs/cong/THIET-KE-C5-DOI-B.md §2.14): what the generation-B bundles' C5LiveStream loads in its iframe, from
// c5Config's urlLive + urlLivePath. XD is subgames/c5_xocdialivebigwin/scripts/T069/C5XocDiaLiveBigWinBuild.ts, the same class in all eight.
//   - The Dealer's picture is the operator's own player page, framed here: its ticket plays on that page's domain alone. The ticket and
//     the page come from stream-token; the page reads its ticket once, as it loads, so a new ticket is a new frame, swapped in behind.
//   - The bundle hides its own plaque, speaker, scores, coins and dice while a video page is up (XD _applyChrome) and tells the page to
//     draw them (XD _pageNotify): drawn here, with the bundles' own art, on the box they lay their chrome out on.
//   - The player's token is in this page's address (XD getLiveUrl): it is read by nothing, taken off the address, and goes nowhere.
(function () {
  "use strict";

  const TICKET = "/gw/live/c5/stream-token";
  const RETRY_MS = 5000; // no ticket: asked again
  const ASK_MS = 10000; // a request for one is given up
  const SETTLE_MS = 3500; // a loaded page starts its player 1 s later, then connects: shown once its picture is likely there
  const LOAD_MS = 20000; // a page that never loads
  const RENEW_MS = 600000; // a picture whose connection died after its ticket did cannot come back by itself, and says nothing
  const AGAIN_MS = 6000; // the least time between two frames the page itself asks for; doubled for each that stops soon, up to:
  const AGAIN_MOST_MS = 60000; // a picture that played this long starts the count again
  const AWAY_MS = 20000; // hidden this long, a phone has dropped the connection
  const BOX_W = 713, BOX_H = 405; // XD _syncSoundHit
  const PICTURE = 16 / 9;

  // player.png: left, top, width, height (SOURCES.md).
  const ART = {
    session: [0, 0, 175, 73], soundOn: [177, 0, 35, 35], soundOff: [214, 0, 20, 26], r: [236, 0, 109, 109], w: [347, 0, 109, 109],
    ring: [458, 0, 110, 109], sb1: [0, 111, 40, 40], sb2: [42, 111, 40, 40], sb3: [84, 111, 40, 40], sb4: [126, 111, 40, 40],
    sb5: [168, 111, 40, 40], sb6: [210, 111, 40, 40], ga: [252, 111, 41, 41], nai: [295, 111, 41, 41], bau: [338, 111, 41, 41],
    ca: [381, 111, 41, 41], tom: [424, 111, 41, 41], cua: [467, 111, 41, 41], tip1: [0, 154, 86, 60], tip2: [88, 154, 86, 60],
    tip3: [176, 154, 86, 60], tip4: [264, 154, 86, 60], tip5: [352, 154, 86, 60], tip6: [440, 154, 86, 60], tip7: [0, 216, 86, 60],
    tip8: [88, 216, 86, 60], tip9: [176, 216, 86, 60], tip10: [264, 216, 86, 60], tip11: [352, 216, 86, 60], tip12: [440, 216, 86, 60],
  };
  const ART_W = 570, ART_H = 278;

  const query = new URLSearchParams(location.search);
  const groupId = query.get("groupId") || "";
  const streamName = query.get("streamName") || "";
  for (const secret of ["token", "urlWsTip_token", "authLive"]) query.delete(secret);
  history.replaceState(null, "", location.pathname + "?" + query);

  const $ = (id) => document.getElementById(id);
  const stage = $("stage"), wait = $("wait"), box = $("box");

  // ---- drawing -----------------------------------------------------------------------------------------------------------------------

  function dress(element, name, width) {
    const [x, y, w, h] = ART[name], scale = (width || w) / w;
    element.classList.add("sprite");
    element.style.width = w * scale + "px";
    element.style.height = h * scale + "px";
    element.style.backgroundPosition = -x * scale + "px " + -y * scale + "px";
    element.style.backgroundSize = ART_W * scale + "px " + ART_H * scale + "px";
    return element;
  }

  const piece = (name, width) => dress(document.createElement("div"), name, width);

  // "x,y" on the box, from the address (XD _withChromeLayout); the bundles without a layout of their own (Baccarat's two, Rồng Hổ) leave
  // the speaker to its default place (XD SOUND_X_VW, SOUND_Y_VW), the plaque beside it.
  function place(element, at, x, y) {
    const [left, top] = /^-?[\d.]+,-?[\d.]+$/.test(at || "") ? at.split(",").map(Number) : [x, y];
    element.style.left = left + "px";
    element.style.top = top + "px";
  }

  function layOut() {
    const w = innerWidth, h = innerHeight;
    box.style.transform = "scale(" + Math.min(w / BOX_W, h / BOX_H) + ")";
    // The operator's page letterboxes its 16:9 picture: its frame covers ours, so a wider one (Sicbo's, 640 x 309) shows no bars.
    const wide = w > h * PICTURE, fw = wide ? w : h * PICTURE, fh = wide ? w / PICTURE : h;
    for (const { frame } of [shown, coming]) {
      if (!frame) continue;
      Object.assign(frame.style, { width: fw + "px", height: fh + "px", left: (w - fw) / 2 + "px", top: (h - fh) / 2 + "px" });
    }
    drawPoints();
  }

  const plain = (text) => String(text ?? "").replace(/[^\p{L}\p{N} ._#-]/gu, "").trim().slice(0, 32);

  function drawPlaque() {
    $("session").textContent = table.session ? "Phiên: #" + table.session : "";
    $("dealer").textContent = table.dealer ? "Dealer: " + table.dealer : "";
    $("plaque").style.visibility = table.session || table.dealer ? "visible" : "hidden";
  }

  function drawSound() {
    dress($("soundIcon"), sound ? "soundOn" : "soundOff");
    $("sound").classList.toggle("muted", !sound);
  }

  // [{v, x, y, d}]: a score, its centre and its ring's width in percent of the page (XD scorePoint).
  let points = [];
  function drawPoints() {
    $("points").replaceChildren(...points.map((point) => {
      const holder = document.createElement("div"), score = document.createElement("b"), width = point.d * innerWidth / 100;
      holder.className = "point";
      holder.style.left = point.x + "%";
      holder.style.top = point.y + "%";
      score.textContent = plain(point.v);
      score.style.fontSize = width * 0.36 + "px";
      holder.append(piece("ring", width), score);
      return holder;
    }));
  }

  function drawRow(row, names, width, still) {
    row.classList.toggle("still", !!still);
    row.replaceChildren(...names.filter((name) => Object.hasOwn(ART, name)).slice(0, 6).map((name, i) => {
      const one = piece(name, width);
      one.style.animationDelay = i * 0.12 + "s";
      return one;
    }));
  }

  // ---- the operator's page -----------------------------------------------------------------------------------------------------------

  const none = { frame: null, origin: "" };
  let shown = none, coming = none;
  let asking = false, askTimer = 0, renewTimer = 0, comingTimer = 0, againTimer = 0, lastFrameAt = 0, hiddenAt = 0;
  let stops = 0, stopped = false;
  const table = { session: "", dealer: "" };

  // Safari and every browser of iOS play sound only from a touch: there a page starts muted, and the bundle is told so.
  const touchForSound = /iP(hone|ad|od)/.test(navigator.userAgent)
    || (/Safari\//.test(navigator.userAgent) && !/Chrom|Android/.test(navigator.userAgent));
  let sound = query.get("enableSound") === "true" && !touchForSound;

  // The page runs what follows "messagetogame://" (its message listener): its own commands alone, every argument plain text.
  function command(name, argument) {
    if (shown.frame) shown.frame.contentWindow.postMessage("messagetogame://" + name + "(" + JSON.stringify(plain(argument)) + ")", shown.origin);
  }

  function tellTable() {
    command("setCountDown", ""); // the bundles never say it: their own clock is beside the picture
    if (table.dealer) command("setDealerName", table.dealer);
    if (table.session) command("setSessionId", "#" + table.session);
  }

  async function ask() {
    const giveUp = new AbortController(), timer = setTimeout(() => giveUp.abort(), ASK_MS);
    try {
      const answer = await fetch(TICKET, {
        method: "POST", credentials: "omit", cache: "no-store", signal: giveUp.signal, headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ groupId, streamId: streamName, site: location.hostname }),
      });
      const { success, data } = answer.ok ? await answer.json() : {};
      return success === 1 && data && data.token && /^https:\/\//.test(data.url) ? data : null;
    } catch {
      return null;
    } finally {
      clearTimeout(timer);
    }
  }

  async function renew() {
    clearTimeout(askTimer);
    if (asking) return;
    asking = true;
    const ticket = await ask();
    asking = false;
    if (ticket) return mount(ticket);
    if (!shown.frame) $("waitText").textContent = "Video tạm gián đoạn, đang kết nối lại…";
    askTimer = setTimeout(renew, RETRY_MS);
  }

  function mount(ticket) {
    drop(coming);
    clearTimeout(againTimer);
    againTimer = 0;
    stopped = false;
    lastFrameAt = Date.now();
    // Behind a picture already playing, silent until it is shown.
    const page = new URL(ticket.url), muted = sound && !shown.frame ? "0" : "1";
    page.search = new URLSearchParams({
      "stream-name": streamName, jwtoken: ticket.token, groupID: groupId, muted, isMuted: muted, platform: "browser",
    });
    const frame = document.createElement("iframe");
    // No allow-modals: the page alerts what its player could not do. Its own origin stays: its ticket is that domain's.
    frame.setAttribute("sandbox", "allow-scripts allow-same-origin");
    frame.setAttribute("allow", "autoplay; fullscreen; encrypted-media");
    frame.setAttribute("scrolling", "no");
    frame.referrerPolicy = "no-referrer";
    const entry = coming = { frame, origin: page.origin };
    frame.addEventListener("load", () => {
      if (coming !== entry) return;
      clearTimeout(comingTimer);
      comingTimer = setTimeout(show, SETTLE_MS, entry);
    });
    clearTimeout(comingTimer);
    comingTimer = setTimeout(() => { drop(entry); renew(); }, LOAD_MS);
    frame.src = page.href;
    stage.append(frame);
    layOut();
  }

  function drop(entry) {
    if (entry.frame) entry.frame.remove();
    if (coming === entry) coming = none;
  }

  function show(entry) {
    if (coming !== entry) return;
    const old = shown;
    shown = entry;
    coming = none;
    entry.frame.classList.add("on");
    wait.classList.add("off");
    setTimeout(drop, 500, old);
    tellTable();
    if (touchForSound) {
      if (sound) setSound(false); // a new page is silent until the next touch
    } else {
      // A page refuses it before its player plays, then takes its address's word: said until it surely does.
      for (const later of [0, 3000, 8000]) setTimeout(() => { if (shown === entry) command(sound ? "soundOn" : "soundOff"); }, later);
    }
    clearTimeout(renewTimer);
    renewTimer = setTimeout(renewQuietly, RENEW_MS);
  }

  function renewQuietly() {
    // A new frame would be silent until the next touch: the sound the player turned on is worth more.
    if (touchForSound && sound || document.hidden) renewTimer = setTimeout(renewQuietly, RENEW_MS / 10);
    else renew();
  }

  // Baccarat's two pages say their player stopped, and never start it again: a new frame, now or once the last is old enough. A stop heard in
  // the first seconds of a picture counts too (324 has stopped at 2.7 s); a hidden page waits until it is looked at.
  function again() {
    stopped = true;
    if (againTimer || document.hidden) return;
    const played = Date.now() - lastFrameAt;
    stops = played > AGAIN_MOST_MS ? 0 : stops + 1;
    againTimer = setTimeout(() => {
      againTimer = 0;
      if (!document.hidden) renew();
    }, Math.max(0, Math.min(AGAIN_MS * 2 ** Math.max(0, stops - 1), AGAIN_MOST_MS) - played));
  }

  // ---- what the bundle and the operator's page say ------------------------------------------------------------------------------------

  const parse = (json) => { try { const list = JSON.parse(json); return Array.isArray(list) ? list : []; } catch { return []; } };
  let diceTimer = 0;

  function setSound(on) {
    // Not from a touch (the bundle's own soundOn as the app comes back): refused there, and the picture would stop.
    if (on && touchForSound && navigator.userActivation && !navigator.userActivation.isActive) on = false;
    sound = on;
    command(on ? "soundOn" : "soundOff");
    drawSound();
    sayOurSound();
  }

  const sayOurSound = () => parent.postMessage({ type: "c5SoundState", on: sound }, location.origin); // XD _watchReady

  const said = {
    soundOn: () => setSound(true),
    soundOff: () => setSound(false),
    updateDealerInfo(message) {
      // 0: a table with no round behind it (XD _sessionNo). The bundle says it again every second: passed on when it changed.
      const session = plain(message.sessionId).replace(/\D/g, "").replace(/^0+/, ""), dealer = plain(message.dealerName);
      if (session === table.session && dealer === table.dealer) return;
      Object.assign(table, { session, dealer });
      drawPlaque();
      tellTable();
    },
    showScore(message) {
      points = parse(message.points).filter((p) => p && [p.x, p.y, p.d].every(Number.isFinite)).slice(0, 4);
      drawPoints();
    },
    hideScore() { points = []; drawPoints(); },
    showDots: (message) => drawRow($("dots"), [...String(message.dots || "")], 52, false),
    hideDots: () => drawRow($("dots"), []),
    showDice(message) {
      clearTimeout(diceTimer);
      drawRow($("dice"), parse(message.dice), 38, !message.animate);
      diceTimer = setTimeout(said.hideDice, Number(message.hold) || 6000);
    },
    hideDice() { clearTimeout(diceTimer); drawRow($("dice"), []); },
    showTip(message) {
      const gift = "tip" + message.id;
      if (Object.hasOwn(ART, gift)) $("tip").replaceChildren(piece(gift));
    },
  };

  addEventListener("message", (event) => {
    if (event.source === parent && event.origin === location.origin) {
      const type = event.data && event.data.type;
      if (Object.hasOwn(said, type)) said[type](event.data);
    } else if (event.data === "video_paused_signal") {
      // The newest frame's word alone: the one behind it is about to go.
      const newest = coming.frame ? coming : shown;
      if (newest.frame && event.source === newest.frame.contentWindow && event.origin === newest.origin) again();
    }
  });

  addEventListener("resize", layOut);
  addEventListener("online", renew);
  document.addEventListener("visibilitychange", () => {
    if (document.hidden) hiddenAt = Date.now();
    else if (stopped || hiddenAt && Date.now() - hiddenAt > AWAY_MS) renew();
  });

  dress($("plaque"), "session");
  place($("plaque"), query.get("plaque"), 480, 6);
  place($("sound"), query.get("sound"), 662, 18);
  drawSound();
  layOut();
  if (parent !== window) sayOurSound();
  renew();
})();
