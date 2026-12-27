// The TV of Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 (docs/cong/go88/HOP-DONG-LIVE.md §6): what both clients load in the table's web view
// from configLivestream.livestreamGames[<gid>].urlHtml (Hitclub T099/TXLiveController.ts:1226-1277, T775/XDLiveController.ts:1538-1588).
//   - The dealer's picture plays in a page of its own (picture.html), framed without an origin: the player it loads from outside and the
//     server its picture comes from can read nothing of this portal, and that server is told no name of it.
//   - The login's tokens the client writes in this page's address are read by nothing, taken off the address, and go nowhere.
(function () {
  "use strict";

  const PICTURES = { 2305: "txhit", 2306: "xdhit" };
  const LOAD_MS = 25000; // no picture by then: a new frame
  const AGAIN_MS = 2000; // the least time to the next frame; doubled for each that shows nothing or stops soon, up to:
  const AGAIN_MOST_MS = 60000; // a picture that played this long starts the count again
  const AWAY_MS = 20000; // hidden this long, a phone has dropped the connection
  const GIFTS = 13;

  const query = new URLSearchParams(location.search);
  const picture = PICTURES[query.get("game")];
  const sound = query.get("enableSound") !== "false";
  history.replaceState(null, "", location.pathname + "?game=" + encodeURIComponent(query.get("game") || ""));

  const $ = (id) => document.getElementById(id);
  let frame = null, loadTimer = 0, againTimer = 0, misses = 0, shownAt = 0, hiddenAt = 0;

  function mount() {
    clearTimeout(againTimer);
    clearTimeout(loadTimer);
    againTimer = 0;
    shownAt = 0;
    if (frame) frame.remove();
    frame = document.createElement("iframe");
    frame.setAttribute("sandbox", "allow-scripts");
    frame.setAttribute("allow", "autoplay *");
    frame.setAttribute("scrolling", "no");
    frame.referrerPolicy = "no-referrer";
    frame.src = "picture.html?" + new URLSearchParams({ picture, sound: sound && touched() ? "1" : "0" });
    $("stage").append(frame);
    loadTimer = setTimeout(again, LOAD_MS);
  }

  // A browser lets a picture start with its sound only on a page the player has touched: asked before, it would stop the picture instead.
  function touched() {
    try {
      return parent.navigator.userActivation ? parent.navigator.userActivation.hasBeenActive : false;
    } catch {
      return false;
    }
  }

  function again() {
    clearTimeout(loadTimer);
    $("wait").classList.remove("off");
    $("waitText").textContent = "Video tạm gián đoạn, đang kết nối lại…";
    if (againTimer) return;
    misses = shownAt && Date.now() - shownAt > AGAIN_MOST_MS ? 0 : misses + 1;
    againTimer = setTimeout(mount, Math.min(AGAIN_MS * 2 ** Math.min(misses, 6), AGAIN_MOST_MS));
  }

  const plain = (text) => String(text ?? "").replace(/[^\p{L}\p{N} ._#-]/gu, "").trim().slice(0, 32);

  // What the client says to its TV (T085/GameLiveUtils.ts sendDataWebview): {type, data, args}.
  const said = {
    showDealerName(name) {
      $("dealer").firstElementChild.textContent = plain(name);
      $("dealer").style.visibility = plain(name) ? "visible" : "hidden";
    },
    addEffectTipBuble(id) {
      // iId, one of the tip tab's thirteen (Platform.Protocol/Live/LiveGenerationBGifts.cs), as the clients draw it: gifts.png, side by side.
      const place = Number(id) - 1;
      if (!Number.isInteger(place) || place < 0 || place >= GIFTS) return;
      const gift = document.createElement("i");
      gift.style.backgroundPositionX = (place / (GIFTS - 1)) * 100 + "%";
      gift.style.setProperty("--to", 40 + Math.random() * 45 + "%");
      gift.addEventListener("animationend", () => gift.remove());
      $("tip").append(gift);
      while ($("tip").childElementCount > 8) $("tip").firstElementChild.remove();
    },
  };

  addEventListener("message", (event) => {
    if (frame && event.source === frame.contentWindow) {
      if (event.data === "playing") {
        clearTimeout(loadTimer);
        shownAt = shownAt || Date.now();
        $("wait").classList.add("off");
      } else if (event.data === "stopped") {
        again();
      }
    } else if (event.source === parent && event.origin === location.origin) {
      const type = event.data && event.data.type;
      if (Object.hasOwn(said, type)) said[type](event.data.data);
    }
  });

  addEventListener("online", () => { if (picture) mount(); });
  document.addEventListener("visibilitychange", () => {
    if (document.hidden) hiddenAt = Date.now();
    else if (picture && hiddenAt && Date.now() - hiddenAt > AWAY_MS) mount();
  });

  if (picture) mount();
  else $("waitText").textContent = "Bàn này không có video.";
})();
